using System.Text.Json.Serialization;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.Infrastructure.Vault;

internal sealed class KeyEnvelope
{
    public int Version { get; set; } = 1;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public VaultProtectionMode ProtectionMode { get; set; }

    public Argon2Params? Kdf { get; set; }

    public string? SaltBase64 { get; set; }

    public string? NonceBase64 { get; set; }

    public string? TagBase64 { get; set; }

    public string WrappedKeyBase64 { get; set; } = string.Empty;
}

internal sealed class Argon2Params
{
    public int MemorySizeKb { get; set; } = 65536;
    public int Iterations { get; set; } = 3;
    public int DegreeOfParallelism { get; set; } = 2;
}
