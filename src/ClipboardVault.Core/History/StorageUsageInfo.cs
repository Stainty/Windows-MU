namespace ClipboardVault.Core.History;

/// <summary>
/// Сводка использования объёма хранилища.
/// </summary>
public sealed record StorageUsageInfo(
    long UsedBytes,
    long PinnedBytes,
    long LimitBytes)
{
    public long FreeBytes => Math.Max(0, LimitBytes - UsedBytes);

    public bool IsPinnedOverLimit => PinnedBytes > LimitBytes;

    public bool IsOverLimit => UsedBytes > LimitBytes;
}
