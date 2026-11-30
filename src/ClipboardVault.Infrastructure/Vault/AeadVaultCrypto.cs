using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.Infrastructure.Vault;

/// <summary>
/// Реализация AEAD-шифрования (HKDF-SHA256 + AES-256-GCM) для манифеста, текста и потокового блочного шифрования файлов.
/// </summary>
public sealed class AeadVaultCrypto : IVaultCrypto
{
    private const byte FormatVersion = 1;
    private const byte StreamFormatVersion = 2;
    private const int DefaultChunkSize = 64 * 1024;
    private const int KeySizeBytes = 32;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int HeaderSizeBytes = 1 + NonceSizeBytes + TagSizeBytes;

    private static readonly byte[] ManifestAad = Encoding.UTF8.GetBytes("ClipboardVault.Manifest.v1");
    private static readonly byte[] ManifestHkdfInfo = Encoding.UTF8.GetBytes("ClipboardVault.ManifestKey.v1");
    private static readonly byte[] ContentHashHkdfInfo = Encoding.UTF8.GetBytes("ClipboardVault.ContentHashKey.v1");

    public byte[] EncryptManifest(byte[] vaultKey, byte[] plaintext)
    {
        return EncryptWithDerivedKey(vaultKey, ManifestHkdfInfo, ManifestAad, plaintext);
    }

    public byte[] DecryptManifest(byte[] vaultKey, byte[] encryptedData)
    {
        return DecryptWithDerivedKey(vaultKey, ManifestHkdfInfo, ManifestAad, encryptedData);
    }

    public byte[] EncryptObject(byte[] vaultKey, Guid objectId, byte[] plaintext)
    {
        byte[] info = Encoding.UTF8.GetBytes($"ClipboardVault.ObjectKey.v1.{objectId:N}");
        byte[] aad = Encoding.UTF8.GetBytes($"ClipboardVault.Object.v1.{objectId:N}");
        return EncryptWithDerivedKey(vaultKey, info, aad, plaintext);
    }

    public byte[] DecryptObject(byte[] vaultKey, Guid objectId, byte[] encryptedData)
    {
        byte[] info = Encoding.UTF8.GetBytes($"ClipboardVault.ObjectKey.v1.{objectId:N}");
        byte[] aad = Encoding.UTF8.GetBytes($"ClipboardVault.Object.v1.{objectId:N}");
        return DecryptWithDerivedKey(vaultKey, info, aad, encryptedData);
    }

    public async Task<string> EncryptFileStreamAsync(
        byte[] vaultKey,
        Guid objectId,
        Stream sourceStream,
        Stream destinationStream,
        CancellationToken cancellationToken = default)
    {
        byte[] objectInfo = Encoding.UTF8.GetBytes($"ClipboardVault.ObjectKey.v1.{objectId:N}");
        byte[] subkey = HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey, KeySizeBytes, info: objectInfo);
        byte[] hashKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey, KeySizeBytes, info: ContentHashHkdfInfo);

        byte[] baseNonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[] header = new byte[1 + 4 + NonceSizeBytes];
        header[0] = StreamFormatVersion;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1, 4), DefaultChunkSize);
        Buffer.BlockCopy(baseNonce, 0, header, 5, NonceSizeBytes);
        await destinationStream.WriteAsync(header, cancellationToken).ConfigureAwait(false);

        byte[] plainBuffer = new byte[DefaultChunkSize];
        byte[] nextBuffer = new byte[DefaultChunkSize];
        byte[] cipherBuffer = new byte[DefaultChunkSize];
        byte[] chunkRecordHeader = new byte[4 + TagSizeBytes];
        byte[] chunkNonce = new byte[NonceSizeBytes];
        byte[] aad = new byte[21]; // 16 (Guid) + 4 (chunkIndex) + 1 (isFinal)
        objectId.TryWriteBytes(aad.AsSpan(0, 16));

        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, hashKey);
        using var aesGcm = new AesGcm(subkey, TagSizeBytes);

        try
        {
            int currentCount = await ReadFullChunkAsync(sourceStream, plainBuffer, cancellationToken).ConfigureAwait(false);
            int chunkIndex = 0;

            while (true)
            {
                int nextCount = currentCount > 0
                    ? await ReadFullChunkAsync(sourceStream, nextBuffer, cancellationToken).ConfigureAwait(false)
                    : 0;

                bool isFinal = nextCount == 0;

                if (currentCount > 0)
                {
                    hmac.AppendData(plainBuffer, 0, currentCount);
                }

                BuildChunkNonce(baseNonce, chunkIndex, chunkNonce);
                EncryptChunk(aesGcm, objectId, chunkIndex, isFinal, chunkNonce, plainBuffer, currentCount, cipherBuffer, chunkRecordHeader, aad);

                await destinationStream.WriteAsync(chunkRecordHeader, cancellationToken).ConfigureAwait(false);
                if (currentCount > 0)
                {
                    await destinationStream.WriteAsync(cipherBuffer.AsMemory(0, currentCount), cancellationToken).ConfigureAwait(false);
                }

                if (isFinal)
                {
                    break;
                }

                Buffer.BlockCopy(nextBuffer, 0, plainBuffer, 0, nextCount);
                currentCount = nextCount;
                chunkIndex++;
            }

            byte[] mac = hmac.GetHashAndReset();
            return Convert.ToBase64String(mac);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(subkey);
            CryptographicOperations.ZeroMemory(hashKey);
            CryptographicOperations.ZeroMemory(plainBuffer);
            CryptographicOperations.ZeroMemory(nextBuffer);
            CryptographicOperations.ZeroMemory(chunkNonce);
        }
    }

    public async Task DecryptFileStreamAsync(
        byte[] vaultKey,
        Guid objectId,
        Stream sourceStream,
        Stream destinationStream,
        CancellationToken cancellationToken = default)
    {
        byte[] header = new byte[1 + 4 + NonceSizeBytes];
        await ReadExactlyAsync(sourceStream, header, cancellationToken).ConfigureAwait(false);

        if (header[0] != StreamFormatVersion)
        {
            throw new CryptographicException($"Неподдерживаемая версия потокового формата файла: {header[0]}.");
        }

        int chunkSize = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1, 4));
        if (chunkSize <= 0 || chunkSize > 16 * 1024 * 1024)
        {
            throw new CryptographicException("Некорректный размер блока в заголовке файла.");
        }

        byte[] baseNonce = header.AsSpan(5, NonceSizeBytes).ToArray();
        byte[] objectInfo = Encoding.UTF8.GetBytes($"ClipboardVault.ObjectKey.v1.{objectId:N}");
        byte[] subkey = HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey, KeySizeBytes, info: objectInfo);

        byte[] chunkRecordHeader = new byte[4 + TagSizeBytes];
        byte[] cipherBuffer = new byte[chunkSize];
        byte[] plainBuffer = new byte[chunkSize];
        byte[] chunkNonce = new byte[NonceSizeBytes];
        byte[] aad = new byte[21];
        objectId.TryWriteBytes(aad.AsSpan(0, 16));

        using var aesGcm = new AesGcm(subkey, TagSizeBytes);

        try
        {
            int chunkIndex = 0;
            while (true)
            {
                await ReadExactlyAsync(sourceStream, chunkRecordHeader, cancellationToken).ConfigureAwait(false);
                int length = BinaryPrimitives.ReadInt32LittleEndian(chunkRecordHeader.AsSpan(0, 4));
                if (length < 0 || length > chunkSize)
                {
                    throw new CryptographicException("Некорректная длина блока зашифрованного файла.");
                }

                if (length > 0)
                {
                    await ReadExactlyAsync(sourceStream, cipherBuffer.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
                }

                BuildChunkNonce(baseNonce, chunkIndex, chunkNonce);
                bool isFinal = DecryptChunk(aesGcm, objectId, chunkIndex, chunkNonce, chunkRecordHeader, cipherBuffer, length, plainBuffer, aad);

                if (length > 0)
                {
                    await destinationStream.WriteAsync(plainBuffer.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
                }

                if (isFinal)
                {
                    if (sourceStream.ReadByte() != -1)
                    {
                        throw new CryptographicException("Обнаружены лишние данные после завершения зашифрованного файла.");
                    }

                    break;
                }

                chunkIndex++;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(subkey);
            CryptographicOperations.ZeroMemory(plainBuffer);
            CryptographicOperations.ZeroMemory(chunkNonce);
        }
    }

    private static async Task<int> ReadFullChunkAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        return totalRead;
    }

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.Slice(totalRead), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new CryptographicException("Неожиданный конец зашифрованного файла.");
            }

            totalRead += read;
        }
    }

    private static void EncryptChunk(
        AesGcm aesGcm,
        Guid objectId,
        int chunkIndex,
        bool isFinal,
        byte[] chunkNonce,
        byte[] plainBuffer,
        int length,
        byte[] cipherBuffer,
        byte[] chunkRecordHeader,
        byte[] aad)
    {
        objectId.TryWriteBytes(aad.AsSpan(0, 16));
        BinaryPrimitives.WriteInt32LittleEndian(aad.AsSpan(16, 4), chunkIndex);
        aad[20] = isFinal ? (byte)1 : (byte)0;

        Span<byte> plainSpan = plainBuffer.AsSpan(0, length);
        Span<byte> cipherSpan = cipherBuffer.AsSpan(0, length);
        Span<byte> tagSpan = chunkRecordHeader.AsSpan(4, TagSizeBytes);

        aesGcm.Encrypt(chunkNonce, plainSpan, cipherSpan, tagSpan, aad);
        BinaryPrimitives.WriteInt32LittleEndian(chunkRecordHeader.AsSpan(0, 4), length);
    }

    private static bool DecryptChunk(
        AesGcm aesGcm,
        Guid objectId,
        int chunkIndex,
        byte[] chunkNonce,
        byte[] chunkRecordHeader,
        byte[] cipherBuffer,
        int length,
        byte[] plainBuffer,
        byte[] aad)
    {
        objectId.TryWriteBytes(aad.AsSpan(0, 16));
        BinaryPrimitives.WriteInt32LittleEndian(aad.AsSpan(16, 4), chunkIndex);

        ReadOnlySpan<byte> tagSpan = chunkRecordHeader.AsSpan(4, TagSizeBytes);
        ReadOnlySpan<byte> cipherSpan = cipherBuffer.AsSpan(0, length);
        Span<byte> plainSpan = plainBuffer.AsSpan(0, length);

        try
        {
            aad[20] = 1;
            aesGcm.Decrypt(chunkNonce, cipherSpan, tagSpan, plainSpan, aad);
            return true;
        }
        catch (AuthenticationTagMismatchException)
        {
            aad[20] = 0;
            aesGcm.Decrypt(chunkNonce, cipherSpan, tagSpan, plainSpan, aad);
            return false;
        }
    }

    private static void BuildChunkNonce(byte[] baseNonce, int chunkIndex, byte[] destination)
    {
        Buffer.BlockCopy(baseNonce, 0, destination, 0, NonceSizeBytes);
        uint xorValue = (uint)chunkIndex;
        destination[8] ^= (byte)(xorValue & 0xFF);
        destination[9] ^= (byte)((xorValue >> 8) & 0xFF);
        destination[10] ^= (byte)((xorValue >> 16) & 0xFF);
        destination[11] ^= (byte)((xorValue >> 24) & 0xFF);
    }

    private static byte[] EncryptWithDerivedKey(byte[] vaultKey, byte[] hkdfInfo, byte[] aad, byte[] plaintext)
    {
        byte[] subkey = HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey, KeySizeBytes, info: hkdfInfo);
        try
        {
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
            byte[] tag = new byte[TagSizeBytes];
            byte[] output = new byte[HeaderSizeBytes + plaintext.Length];

            output[0] = FormatVersion;
            Buffer.BlockCopy(nonce, 0, output, 1, NonceSizeBytes);

            Span<byte> ciphertextSpan = output.AsSpan(HeaderSizeBytes, plaintext.Length);
            using var aesGcm = new AesGcm(subkey, TagSizeBytes);
            aesGcm.Encrypt(nonce, plaintext, ciphertextSpan, tag, aad);

            Buffer.BlockCopy(tag, 0, output, 1 + NonceSizeBytes, TagSizeBytes);
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(subkey);
        }
    }

    private static byte[] DecryptWithDerivedKey(byte[] vaultKey, byte[] hkdfInfo, byte[] aad, byte[] encryptedData)
    {
        if (encryptedData.Length < HeaderSizeBytes)
        {
            throw new CryptographicException("Повреждённый заголовок зашифрованного объекта.");
        }

        if (encryptedData[0] != FormatVersion)
        {
            throw new CryptographicException($"Неподдерживаемая версия формата данных: {encryptedData[0]}.");
        }

        byte[] subkey = HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey, KeySizeBytes, info: hkdfInfo);
        try
        {
            ReadOnlySpan<byte> nonce = encryptedData.AsSpan(1, NonceSizeBytes);
            ReadOnlySpan<byte> tag = encryptedData.AsSpan(1 + NonceSizeBytes, TagSizeBytes);
            ReadOnlySpan<byte> ciphertext = encryptedData.AsSpan(HeaderSizeBytes);

            byte[] plaintext = new byte[ciphertext.Length];
            using var aesGcm = new AesGcm(subkey, TagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(subkey);
        }
    }
}
