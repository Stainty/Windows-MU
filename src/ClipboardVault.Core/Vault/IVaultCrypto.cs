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

    Task<string> EncryptFileStreamAsync(
        byte[] vaultKey,
        Guid objectId,
        Stream sourceStream,
        Stream destinationStream,
        CancellationToken cancellationToken = default);

    Task DecryptFileStreamAsync(
        byte[] vaultKey,
        Guid objectId,
        Stream sourceStream,
        Stream destinationStream,
        CancellationToken cancellationToken = default);
}
