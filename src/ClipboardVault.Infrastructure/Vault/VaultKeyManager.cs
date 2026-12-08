using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClipboardVault.Core.Vault;
using ClipboardVault.Infrastructure.IO;
using ClipboardVault.Infrastructure.Services;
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

    private const int MinKdfMemoryKb = 8192;
    private const int MaxKdfMemoryKb = 1048576;
    private const int MinKdfIterations = 1;
    private const int MaxKdfIterations = 32;
    private const int MinKdfParallelism = 1;
    private const int MaxKdfParallelism = 64;

    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("ClipboardVault.DPAPI.v1");
    private static readonly byte[] KeyWrapAad = Encoding.UTF8.GetBytes("ClipboardVault.KeyEnvelope.v1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly IVaultCrypto _crypto;
    private readonly object _keyLock = new();
    private byte[]? _vaultKey;
    private bool _disposed;

    public VaultKeyManager(IVaultCrypto? crypto = null)
    {
        _crypto = crypto ?? new AeadVaultCrypto();
    }

    public bool IsVaultInitialized => File.Exists(VaultStoragePaths.KeyEnvelopePath);

    public bool IsUnlocked
    {
        get
        {
            lock (_keyLock)
            {
                return _vaultKey is not null;
            }
        }
    }

    public VaultProtectionMode? ProtectionMode => TryReadEnvelope(out _)?.ProtectionMode;

    public bool TryGetProtectionMode(out VaultProtectionMode? mode, out bool isIoError)
    {
        KeyEnvelope? envelope = TryReadEnvelope(out isIoError);
        mode = envelope?.ProtectionMode;
        return envelope is not null;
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

            byte[] envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
            AtomicFileHelper.WriteAllBytesAtomically(VaultStoragePaths.KeyEnvelopePath, envelopeBytes);
            try
            {
                WriteEmptyManifestAtomically(newKey);
            }
            catch
            {
                AtomicFileHelper.TryDeleteFile(VaultStoragePaths.KeyEnvelopePath);
                throw;
            }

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

            byte[] envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
            AtomicFileHelper.WriteAllBytesAtomically(VaultStoragePaths.KeyEnvelopePath, envelopeBytes);
            try
            {
                WriteEmptyManifestAtomically(newKey);
            }
            catch
            {
                AtomicFileHelper.TryDeleteFile(VaultStoragePaths.KeyEnvelopePath);
                throw;
            }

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

        KeyEnvelope? envelope = TryReadEnvelope(out bool isIoError);
        if (isIoError)
        {
            return new VaultUnlockResult(
                VaultUnlockStatus.IoError,
                "Файл конфигурации хранилища временно занят другим процессом. Закройте блокирующую программу и повторите попытку.");
        }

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
        catch (CryptographicException ex)
        {
            SafeDiagnosticLogger.LogError("dpapi-unprotect", ex);
            return new VaultUnlockResult(
                VaultUnlockStatus.CorruptedVault,
                "Не удалось расшифровать ключ через Windows DPAPI. Возможно, хранилище перенесено из другой учётной записи или повреждено.");
        }
        catch (FormatException ex)
        {
            SafeDiagnosticLogger.LogError("dpapi-format", ex);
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

        KeyEnvelope? envelope = TryReadEnvelope(out bool isIoError);
        if (isIoError)
        {
            return new VaultUnlockResult(
                VaultUnlockStatus.IoError,
                "Файл конфигурации хранилища временно занят другим процессом. Закройте блокирующую программу и повторите попытку.");
        }

        if (envelope is null ||
            envelope.Version != CurrentEnvelopeVersion ||
            envelope.ProtectionMode != VaultProtectionMode.Password ||
            envelope.Kdf is null ||
            !IsValidKdfParams(envelope.Kdf) ||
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

            if (salt.Length < 8 || nonce.Length != NonceSizeBytes || tag.Length != TagSizeBytes || ciphertext.Length != VaultKeySizeBytes)
            {
                return new VaultUnlockResult(VaultUnlockStatus.CorruptedVault, "Повреждены параметры шифрования ключа хранилища.");
            }

            wrappingKey = DeriveWrappingKey(password, salt, envelope.Kdf);
            unwrappedKey = new byte[ciphertext.Length];

            using var aesGcm = new AesGcm(wrappingKey, TagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, unwrappedKey, KeyWrapAad);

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
        catch (Exception ex) when (ex is FormatException or ArgumentException or CryptographicException)
        {
            if (unwrappedKey is not null)
            {
                CryptographicOperations.ZeroMemory(unwrappedKey);
            }

            SafeDiagnosticLogger.LogError("password-unlock", ex);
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

            byte[] envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
            AtomicFileHelper.WriteAllBytesAtomically(VaultStoragePaths.KeyEnvelopePath, envelopeBytes);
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
        lock (_keyLock)
        {
            if (_vaultKey is not null)
            {
                CryptographicOperations.ZeroMemory(_vaultKey);
                _vaultKey = null;
            }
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

        lock (_keyLock)
        {
            if (_vaultKey is null)
            {
                throw new InvalidOperationException("Хранилище заблокировано.");
            }

            byte[] copy = new byte[_vaultKey.Length];
            Buffer.BlockCopy(_vaultKey, 0, copy, 0, _vaultKey.Length);
            return copy;
        }
    }

    private void SetActiveVaultKey(byte[] key)
    {
        lock (_keyLock)
        {
            if (_vaultKey is not null)
            {
                CryptographicOperations.ZeroMemory(_vaultKey);
            }

            _vaultKey = key;
        }
    }

    private static bool IsValidKdfParams(Argon2Params kdf)
    {
        return kdf.MemorySizeKb is >= MinKdfMemoryKb and <= MaxKdfMemoryKb &&
               kdf.Iterations is >= MinKdfIterations and <= MaxKdfIterations &&
               kdf.DegreeOfParallelism is >= MinKdfParallelism and <= MaxKdfParallelism;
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

    private static KeyEnvelope? TryReadEnvelope(out bool isIoError)
    {
        isIoError = false;
        if (!File.Exists(VaultStoragePaths.KeyEnvelopePath))
        {
            return null;
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                byte[] jsonBytes = File.ReadAllBytes(VaultStoragePaths.KeyEnvelopePath);
                isIoError = false;
                return JsonSerializer.Deserialize<KeyEnvelope>(jsonBytes, JsonOptions);
            }
            catch (IOException ex) when (attempt < 2)
            {
                isIoError = true;
                SafeDiagnosticLogger.LogError("read-key-envelope-io-retry", ex);
                Thread.Sleep(60);
            }
            catch (IOException ex)
            {
                isIoError = true;
                SafeDiagnosticLogger.LogError("read-key-envelope-io", ex);
                return null;
            }
            catch (UnauthorizedAccessException ex)
            {
                isIoError = true;
                SafeDiagnosticLogger.LogError("read-key-envelope-access", ex);
                return null;
            }
            catch (Exception ex)
            {
                isIoError = false;
                SafeDiagnosticLogger.LogError("read-key-envelope-parse", ex);
                return null;
            }
        }

        return null;
    }

    private void WriteEmptyManifestAtomically(byte[] vaultKey)
    {
        byte[] plaintext = Encoding.UTF8.GetBytes("{\"version\":1,\"entries\":[]}");
        try
        {
            byte[] encrypted = _crypto.EncryptManifest(vaultKey, plaintext);
            AtomicFileHelper.WriteAllBytesAtomically(VaultStoragePaths.ManifestPath, encrypted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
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
