using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClipboardVault.Core.Vault;
using Konscious.Security.Cryptography;

namespace ClipboardVault.Infrastructure.Vault;

/// <summary>
/// Управляет генерацией, обёртыванием (DPAPI / Argon2id + AES-256-GCM), разблокировкой и сбросом Vault Key.
/// </summary>
public sealed class VaultKeyManager : IVaultKeyManager
{
    private const int VaultKeySizeBytes = 32;
    private const int SaltSizeBytes = 16;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int CurrentEnvelopeVersion = 1;

    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("ClipboardVault.DPAPI.v1");
    private static readonly byte[] KeyWrapAad = Encoding.UTF8.GetBytes("ClipboardVault.KeyEnvelope.v1");
    private static readonly byte[] ManifestAad = Encoding.UTF8.GetBytes("ClipboardVault.Manifest.v1");
    private static readonly byte[] ManifestHkdfInfo = Encoding.UTF8.GetBytes("ClipboardVault.ManifestKey.v1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private byte[]? _vaultKey;
    private bool _disposed;

    public bool IsVaultInitialized => File.Exists(VaultStoragePaths.KeyEnvelopePath);

    public bool IsUnlocked => _vaultKey is not null;

    public VaultProtectionMode? ProtectionMode
    {
        get
        {
            KeyEnvelope? envelope = TryReadEnvelope();
            return envelope?.ProtectionMode;
        }
    }

    public void InitializeWithDpapi()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        VaultStoragePaths.EnsureVaultDirectoriesCreated();

        byte[] newKey = RandomNumberGenerator.GetBytes(VaultKeySizeBytes);
        try
        {
            byte[] protectedKey = ProtectedData.Protect(newKey, DpapiEntropy, DataProtectionScope.CurrentUser);
            var envelope = new KeyEnvelope
            {
                Version = CurrentEnvelopeVersion,
                ProtectionMode = VaultProtectionMode.DpapiCurrentUser,
                WrappedKeyBase64 = Convert.ToBase64String(protectedKey)
            };

            WriteEnvelopeAtomically(envelope);
            WriteEmptyManifestAtomically(newKey);
            SetActiveVaultKey(newKey);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(newKey);
            throw;
        }
    }

    public void InitializeWithPassword(string password)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("Пароль не может быть пустым.", nameof(password));
        }

        VaultStoragePaths.EnsureVaultDirectoriesCreated();

        byte[] newKey = RandomNumberGenerator.GetBytes(VaultKeySizeBytes);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[] tag = new byte[TagSizeBytes];
        byte[] ciphertext = new byte[VaultKeySizeBytes];

        var kdfParams = new Argon2Params
        {
            MemorySizeKb = 65536,
            Iterations = 3,
            DegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4)
        };

        byte[]? wrappingKey = null;
        try
        {
            wrappingKey = DeriveWrappingKey(password, salt, kdfParams);
            using var aesGcm = new AesGcm(wrappingKey, TagSizeBytes);
            aesGcm.Encrypt(nonce, newKey, ciphertext, tag, KeyWrapAad);

            var envelope = new KeyEnvelope
            {
                Version = CurrentEnvelopeVersion,
                ProtectionMode = VaultProtectionMode.Password,
                Kdf = kdfParams,
                SaltBase64 = Convert.ToBase64String(salt),
                NonceBase64 = Convert.ToBase64String(nonce),
                TagBase64 = Convert.ToBase64String(tag),
                WrappedKeyBase64 = Convert.ToBase64String(ciphertext)
            };

            WriteEnvelopeAtomically(envelope);
            WriteEmptyManifestAtomically(newKey);
            SetActiveVaultKey(newKey);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(newKey);
            throw;
        }
        finally
        {
            if (wrappingKey is not null)
            {
                CryptographicOperations.ZeroMemory(wrappingKey);
            }
        }
    }

    public VaultUnlockResult TryUnlockWithDpapi()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsVaultInitialized)
        {
            return new VaultUnlockResult(VaultUnlockStatus.NotInitialized, "Хранилище ещё не создано.");
        }

        KeyEnvelope? envelope = TryReadEnvelope();
        if (envelope is null || envelope.Version != CurrentEnvelopeVersion ||
            envelope.ProtectionMode != VaultProtectionMode.DpapiCurrentUser)
        {
            return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Файл конфигурации хранилища повреждён или имеет неверный формат.");
        }

        try
        {
            byte[] protectedKey = Convert.FromBase64String(envelope.WrappedKeyBase64);
            byte[] unwrappedKey = ProtectedData.Unprotect(protectedKey, DpapiEntropy, DataProtectionScope.CurrentUser);
            if (unwrappedKey.Length != VaultKeySizeBytes)
            {
                CryptographicOperations.ZeroMemory(unwrappedKey);
                return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Некорректный размер ключа хранилища.");
            }

            SetActiveVaultKey(unwrappedKey);
            return new VaultUnlockResult(VaultUnlockStatus.Success);
        }
        catch (CryptographicException)
        {
            return new VaultUnlockResult(
                VaultUnlockStatus.CorruptedVault,
                "Не удалось расшифровать ключ через Windows DPAPI. Возможно, хранилище перенесено из другой учётной записи или повреждено.");
        }
        catch (FormatException)
        {
            return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Повреждён формат ключа хранилища.");
        }
    }

    public VaultUnlockResult TryUnlockWithPassword(string password)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsVaultInitialized)
        {
            return new VaultUnlockResult(VaultUnlockStatus.NotInitialized, "Хранилище ещё не создано.");
        }

        if (string.IsNullOrEmpty(password))
        {
            return new VaultUnlockResult(VaultUnlockStatus.InvalidPassword, "Введите пароль.");
        }

        KeyEnvelope? envelope = TryReadEnvelope();
        if (envelope is null ||
            envelope.Version != CurrentEnvelopeVersion ||
            envelope.ProtectionMode != VaultProtectionMode.Password ||
            envelope.Kdf is null ||
            string.IsNullOrEmpty(envelope.SaltBase64) ||
            string.IsNullOrEmpty(envelope.NonceBase64) ||
            string.IsNullOrEmpty(envelope.TagBase64))
        {
            return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Файл конфигурации хранилища повреждён.");
        }

        byte[]? wrappingKey = null;
        byte[]? unwrappedKey = null;

        try
        {
            byte[] salt = Convert.FromBase64String(envelope.SaltBase64);
            byte[] nonce = Convert.FromBase64String(envelope.NonceBase64);
            byte[] tag = Convert.FromBase64String(envelope.TagBase64);
            byte[] ciphertext = Convert.FromBase64String(envelope.WrappedKeyBase64);

            wrappingKey = DeriveWrappingKey(password, salt, envelope.Kdf);
            unwrappedKey = new byte[ciphertext.Length];

            using var aesGcm = new AesGcm(wrappingKey, TagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, unwrappedKey, KeyWrapAad);

            if (unwrappedKey.Length != VaultKeySizeBytes)
            {
                CryptographicOperations.ZeroMemory(unwrappedKey);
                return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Некорректный размер ключа хранилища.");
            }

            SetActiveVaultKey(unwrappedKey);
            return new VaultUnlockResult(VaultUnlockStatus.Success);
        }
        catch (AuthenticationTagMismatchException)
        {
            if (unwrappedKey is not null)
            {
                CryptographicOperations.ZeroMemory(unwrappedKey);
            }

            return new VaultUnlockResult(VaultUnlockStatus.InvalidPassword, "Неверный пароль. Попробуйте ещё раз.");
        }
        catch (FormatException)
        {
            return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Повреждён формат файла ключа.");
        }
        catch (CryptographicException)
        {
            if (unwrappedKey is not null)
            {
                CryptographicOperations.ZeroMemory(unwrappedKey);
            }

            return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Ошибка проверки целостности ключа хранилища.");
        }
        finally
        {
            if (wrappingKey is not null)
            {
                CryptographicOperations.ZeroMemory(wrappingKey);
            }
        }
    }

    public VaultUnlockResult ChangePassword(string oldPassword, string newPassword)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 4)
        {
            return new VaultUnlockResult(VaultUnlockStatus.InvalidPassword, "Новый пароль должен содержать не менее 4 символов.");
        }

        VaultUnlockResult verifyResult = TryUnlockWithPassword(oldPassword);
        if (verifyResult.Status != VaultUnlockStatus.Success)
        {
            return verifyResult;
        }

        return WrapActiveVaultKeyWithPassword(newPassword);
    }

    public VaultUnlockResult EnablePasswordProtection(string newPassword)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsUnlocked)
        {
            return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Хранилище заблокировано.");
        }

        if (ProtectionMode != VaultProtectionMode.DpapiCurrentUser)
        {
            return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Парольная защита уже включена.");
        }

        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 4)
        {
            return new VaultUnlockResult(VaultUnlockStatus.InvalidPassword, "Пароль должен содержать не менее 4 символов.");
        }

        return WrapActiveVaultKeyWithPassword(newPassword);
    }

    private VaultUnlockResult WrapActiveVaultKeyWithPassword(string password)
    {
        byte[] vaultKey = GetVaultKeyCopy();
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[] tag = new byte[TagSizeBytes];
        byte[] ciphertext = new byte[VaultKeySizeBytes];

        var kdfParams = new Argon2Params
        {
            MemorySizeKb = 65536,
            Iterations = 3,
            DegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4)
        };

        byte[]? wrappingKey = null;
        try
        {
            wrappingKey = DeriveWrappingKey(password, salt, kdfParams);
            using var aesGcm = new AesGcm(wrappingKey, TagSizeBytes);
            aesGcm.Encrypt(nonce, vaultKey, ciphertext, tag, KeyWrapAad);

            var envelope = new KeyEnvelope
            {
                Version = CurrentEnvelopeVersion,
                ProtectionMode = VaultProtectionMode.Password,
                Kdf = kdfParams,
                SaltBase64 = Convert.ToBase64String(salt),
                NonceBase64 = Convert.ToBase64String(nonce),
                TagBase64 = Convert.ToBase64String(tag),
                WrappedKeyBase64 = Convert.ToBase64String(ciphertext)
            };

            WriteEnvelopeAtomically(envelope);
            return new VaultUnlockResult(VaultUnlockStatus.Success);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vaultKey);
            if (wrappingKey is not null)
            {
                CryptographicOperations.ZeroMemory(wrappingKey);
            }
        }
    }

    public void Lock()
    {
        if (_vaultKey is not null)
        {
            CryptographicOperations.ZeroMemory(_vaultKey);
            _vaultKey = null;
        }
    }

    public void ResetVault()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        Lock();

        if (Directory.Exists(VaultStoragePaths.VaultDirectory))
        {
            Directory.Delete(VaultStoragePaths.VaultDirectory, recursive: true);
        }
    }

    public byte[] GetVaultKeyCopy()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_vaultKey is null)
        {
            throw new InvalidOperationException("Хранилище заблокировано.");
        }

        byte[] copy = new byte[_vaultKey.Length];
        Buffer.BlockCopy(_vaultKey, 0, copy, 0, _vaultKey.Length);
        return copy;
    }

    private void SetActiveVaultKey(byte[] key)
    {
        Lock();
        _vaultKey = key;
    }

    private static byte[] DeriveWrappingKey(string password, byte[] salt, Argon2Params kdfParams)
    {
        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            using var argon2 = new Argon2id(passwordBytes)
            {
                Salt = salt,
                MemorySize = kdfParams.MemorySizeKb,
                Iterations = kdfParams.Iterations,
                DegreeOfParallelism = kdfParams.DegreeOfParallelism
            };

            return argon2.GetBytes(VaultKeySizeBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private static KeyEnvelope? TryReadEnvelope()
    {
        if (!File.Exists(VaultStoragePaths.KeyEnvelopePath))
        {
            return null;
        }

        try
        {
            byte[] jsonBytes = File.ReadAllBytes(VaultStoragePaths.KeyEnvelopePath);
            return JsonSerializer.Deserialize<KeyEnvelope>(jsonBytes, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static void WriteEnvelopeAtomically(KeyEnvelope envelope)
    {
        string tempPath = VaultStoragePaths.KeyEnvelopePath + ".tmp";
        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);

        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(jsonBytes, 0, jsonBytes.Length);
            fs.Flush(flushToDisk: true);
        }

        File.Move(tempPath, VaultStoragePaths.KeyEnvelopePath, overwrite: true);
    }

    private static void WriteEmptyManifestAtomically(byte[] vaultKey)
    {
        byte[] manifestKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            vaultKey,
            VaultKeySizeBytes,
            info: ManifestHkdfInfo);

        try
        {
            byte[] plaintext = Encoding.UTF8.GetBytes("{\"version\":1,\"entries\":[]}");
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[TagSizeBytes];

            using var aesGcm = new AesGcm(manifestKey, TagSizeBytes);
            aesGcm.Encrypt(nonce, plaintext, ciphertext, tag, ManifestAad);

            string tempPath = VaultStoragePaths.ManifestPath + ".tmp";
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.WriteByte(1); // Версия формата манифеста
                fs.Write(nonce, 0, nonce.Length);
                fs.Write(tag, 0, tag.Length);
                fs.Write(ciphertext, 0, ciphertext.Length);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, VaultStoragePaths.ManifestPath, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(manifestKey);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Lock();
    }
}
