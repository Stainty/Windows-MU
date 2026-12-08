using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ClipboardVault.Infrastructure.Vault;

/// <summary>
/// Пути локального хранилища и настройка прав доступа (ACL) текущего пользователя.
/// </summary>
public static class VaultStoragePaths
{
    public static string AppDataRoot =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ClipboardVault");

    public static string VaultDirectory => Path.Combine(AppDataRoot, "Vault");

    public static string ObjectsDirectory => Path.Combine(VaultDirectory, "objects");

    public static string TempDirectory => Path.Combine(AppDataRoot, "Temp");

    public static string KeyEnvelopePath => Path.Combine(VaultDirectory, "key-envelope.bin");

    public static string ManifestPath => Path.Combine(VaultDirectory, "manifest.enc");

    public static void EnsureTempRootCreated()
    {
        Directory.CreateDirectory(AppDataRoot);
        if (!Directory.Exists(TempDirectory))
        {
            DirectoryInfo tempInfo = Directory.CreateDirectory(TempDirectory);
            ApplyCurrentUserOnlyAcl(tempInfo);
        }
    }

    public static void EnsureVaultDirectoriesCreated()
    {
        Directory.CreateDirectory(AppDataRoot);

        if (!Directory.Exists(VaultDirectory))
        {
            DirectoryInfo vaultInfo = Directory.CreateDirectory(VaultDirectory);
            ApplyCurrentUserOnlyAcl(vaultInfo);
            if (!vaultInfo.Attributes.HasFlag(FileAttributes.Hidden))
            {
                vaultInfo.Attributes |= FileAttributes.Hidden;
            }
        }

        if (!Directory.Exists(ObjectsDirectory))
        {
            DirectoryInfo objectsInfo = Directory.CreateDirectory(ObjectsDirectory);
            ApplyCurrentUserOnlyAcl(objectsInfo);
        }
    }

    private static void ApplyCurrentUserOnlyAcl(DirectoryInfo directory)
    {
        SecurityIdentifier? currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is null)
        {
            return;
        }

        DirectorySecurity security = directory.GetAccessControl();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        foreach (FileSystemAccessRule existingRule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            security.RemoveAccessRule(existingRule);
        }

        security.AddAccessRule(new FileSystemAccessRule(
            currentUser,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));

        directory.SetAccessControl(security);
    }
}
