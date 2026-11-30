namespace ClipboardVault.Core.Settings;

/// <summary>
/// Чтение и сохранение несекретных пользовательских настроек.
/// </summary>
public interface ISettingsStore
{
    AppSettings Load();

    void Save(AppSettings settings);
}
