namespace ClipboardVault.Core.Vault;

/// <summary>
/// Аутентифицированное шифрование и расшифровка объектов и манифеста хранилища.
/// </summary>
public interface IVaultCrypto
{
    byte[] EncryptManifest(byte[] vaultKey, byte[] plaintext);

    byte[] DecryptManifest(byte[] vaultKey, byte[] encryptedData);

    byte[] EncryptObject(byte[] vaultKey, Guid objectId, byte[] plaintext);

    byte[] DecryptObject(byte[] vaultKey, Guid objectId, byte[] encryptedData);
}
