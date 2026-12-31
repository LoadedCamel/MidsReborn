using System.Security.Cryptography;
using System.Text.Json;

namespace MidsReborn.UpdateCore;

public sealed class ReleaseAsset
{
    public string Component { get; set; } = "";
    public string Version { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public int ProviderSchema { get; set; }
    public string MinimumAppVersion { get; set; } = "0.0";
}

public sealed class ReleaseManifest
{
    public int FormatVersion { get; set; } = 4;
    public List<ReleaseAsset> Updates { get; set; } = [];
}

public sealed class SignedReleaseManifest
{
    public string KeyId { get; set; } = "";
    public string PayloadBase64 { get; set; } = "";
    public string SignatureBase64 { get; set; } = "";
}

public static class ReleaseManifestSigner
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static string CreateKeyId(RSA key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var hash = SHA256.HashData(key.ExportSubjectPublicKeyInfo());
        return "mids-update-rsa-sha256:" + Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string Sign(ReleaseManifest manifest, RSA key, string keyId)
    {
        Validate(manifest);
        var payload = JsonSerializer.SerializeToUtf8Bytes(manifest, Json);
        var signature = key.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return JsonSerializer.Serialize(new SignedReleaseManifest
        {
            KeyId = keyId, PayloadBase64 = Convert.ToBase64String(payload),
            SignatureBase64 = Convert.ToBase64String(signature)
        }, Json);
    }

    public static ReleaseManifest Verify(string envelopeJson, Func<string, string?> resolveKey)
    {
        var envelope = JsonSerializer.Deserialize<SignedReleaseManifest>(envelopeJson, Json)
            ?? throw new InvalidDataException("Empty release manifest.");
        var publicKey = resolveKey(envelope.KeyId);
        if (string.IsNullOrWhiteSpace(publicKey)) throw new CryptographicException("Unknown update signing key.");
        var payload = Convert.FromBase64String(envelope.PayloadBase64);
        if (payload.Length > 1024 * 1024) throw new InvalidDataException("Release manifest is too large.");
        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicKey);
        if (!rsa.VerifyData(payload, Convert.FromBase64String(envelope.SignatureBase64),
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new CryptographicException("Release manifest signature is invalid.");
        var manifest = JsonSerializer.Deserialize<ReleaseManifest>(payload, Json)
            ?? throw new InvalidDataException("Empty release payload.");
        Validate(manifest);
        return manifest;
    }

    public static void Validate(ReleaseManifest manifest)
    {
        if (manifest.FormatVersion != 4 || manifest.Updates.Count is 0 or > 32)
            throw new InvalidDataException("Unsupported release manifest.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest.Updates)
        {
            InstallLayout.ValidateSegment(entry.Component);
            InstallLayout.ValidateSegment(entry.Version);
            if (!new[] { "application", "Homecoming", "Rebirth", "ThunderSpy" }
                    .Contains(entry.Component, StringComparer.OrdinalIgnoreCase) ||
                !Version.TryParse(entry.Version, out _) || entry.ProviderSchema <= 0 ||
                !Version.TryParse(entry.MinimumAppVersion, out _) ||
                !seen.Add(entry.Component) || entry.Size <= 0 || entry.Sha256.Length != 64 ||
                !entry.Sha256.All(Uri.IsHexDigit) ||
                !Uri.TryCreate(entry.DownloadUrl, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com" ||
                !uri.AbsolutePath.Contains("/releases/download/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Invalid release entry for {entry.Component}.");
        }
    }
}
