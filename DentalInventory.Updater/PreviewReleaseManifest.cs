using System.Security.Cryptography;
using System.Text.Json;

namespace DentalInventory.Updater.Preview;

/// <summary>
/// Signed contract for the 6.0 preview channel only. The trusted public key is
/// supplied by the updater's future trust configuration, never by a download.
/// This component does not fetch releases, install or execute programs.
/// </summary>
public sealed record PreviewReleaseManifest(Version Version, long PackageBytes, string Sha256)
{
    internal const long MaxPackageBytes = 512L * 1024 * 1024;
    internal const int MaxManifestBytes = 4096;

    internal static PreviewReleaseManifest Verify(byte[] manifest, byte[] signature, RSA trustedKey, Version installedVersion)
    {
        if (manifest.Length is 0 or > MaxManifestBytes || trustedKey.KeySize < 3072 ||
            signature.Length != trustedKey.KeySize / 8 ||
            !trustedKey.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException("Potpis manifesta Preview paketa nije ispravan.");

        using var document = JsonDocument.Parse(manifest, new JsonDocumentOptions { MaxDepth = 3 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Neispravan manifest.");
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
            if (!fields.Add(property.Name)) throw new InvalidDataException("Duplirano polje manifesta.");
        if (!fields.SetEquals(["schema", "product", "channel", "architecture", "version", "packageBytes", "sha256"]) ||
            root.GetProperty("schema").GetInt32() != 1 ||
            root.GetProperty("product").GetString() != "DentalInventory6" ||
            root.GetProperty("channel").GetString() != "preview" ||
            root.GetProperty("architecture").GetString() != "win-x64")
            throw new InvalidDataException("Paket ne pripada DentalInventory 6.0 Preview kanalu.");

        var versionText = root.GetProperty("version").GetString();
        if (!System.Version.TryParse(versionText, out var version) || version.Major != 6 || version.Build < 0 ||
            version.Revision != -1 || version.ToString(3) != versionText ||
            installedVersion.Major != 6 || installedVersion.Build < 0 || installedVersion.Revision != -1 ||
            version <= installedVersion)
            throw new InvalidDataException("Dozvoljena je samo novija verzija 6.x.y.");

        var bytes = root.GetProperty("packageBytes").GetInt64();
        var hash = root.GetProperty("sha256").GetString();
        if (bytes <= 0 || bytes > MaxPackageBytes || hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("Veličina ili SHA-256 paketa nije ispravna.");
        return new(version, bytes, hash.ToUpperInvariant());
    }
}
