using System.Security.Cryptography;
using System.Text;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.Infrastructure.Vault;

/// <summary>
/// Реализация AEAD-шифрования (HKDF-SHA256 + AES-256-GCM) для манифеста и объектов.
/// </summary>
public sealed class AeadVaultCrypto : IVaultCrypto
{
    private const byte FormatVersion = 1;
    private const int KeySizeBytes = 32;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int HeaderSizeBytes = 1 + NonceSizeBytes + TagSizeBytes;

    private static readonly byte[] ManifestAad = Encoding.UTF8.GetBytes("ClipboardVault.Manifest.v1");
    private static readonly byte[] ManifestHkdfInfo = Encoding.UTF8.GetBytes("ClipboardVault.ManifestKey.v1");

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
