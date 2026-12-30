using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using DentalInventory.Updater.Preview;
using Xunit;

namespace DentalInventory.Tests;

public sealed class PreviewPackageStagerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("InventoryStageTests-").FullName;
    private static readonly RSA Trusted = RSA.Create(3072);
    private readonly string _program;
    private readonly string _previewData;
    private readonly string _legacyData;
    private readonly string _old;
    private readonly PreviewPackageStager _stager;

    public PreviewPackageStagerTests()
    {
        _program = Path.Combine(_root, "program");
        _previewData = Path.Combine(_root, "preview");
        _legacyData = Path.Combine(_root, "legacy");
        _old = Path.Combine(_program, "Application", "6.0.0");
        Directory.CreateDirectory(_old);
        Directory.CreateDirectory(_previewData);
        Directory.CreateDirectory(_legacyData);
        File.WriteAllText(Path.Combine(_old, "old.exe"), "previous");
        File.WriteAllText(Path.Combine(_previewData, "local.key"), "preview-key");
        File.WriteAllText(Path.Combine(_legacyData, "catalog.json"), "legacy-catalog");
        _stager = new(_program, _previewData, _legacyData);
    }

    [Fact]
    public async Task SignedPackage_PreparesNewVersionWithoutActivationOrDataWrites()
    {
        var zip = Package();
        var (manifest, signature) = Signed(zip);
        var path = await _stager.PrepareAsync(zip, manifest, signature, Trusted, new Version(6, 0, 0));
        Assert.Equal(Path.Combine(_program, "Application", "6.0.1"), path);
        Assert.Equal("launcher", File.ReadAllText(Path.Combine(path, "payload", "server", "DentalInventory6.exe")));
        Assert.Equal(File.ReadAllBytes(zip), File.ReadAllBytes(Path.Combine(path, "package.zip")));
        Assert.Equal(manifest, File.ReadAllBytes(Path.Combine(path, "release-manifest.json")));
        Assert.Equal(signature, File.ReadAllBytes(Path.Combine(path, "release-manifest.sig")));
        Assert.False(File.Exists(Path.Combine(_program, "active.json")));
        AssertProtected();
        // An already prepared version is never overwritten.
        await Assert.ThrowsAsync<IOException>(() => _stager.PrepareAsync(zip, manifest, signature, Trusted, new Version(6, 0, 0)));
        Assert.Equal("launcher", File.ReadAllText(Path.Combine(path, "payload", "server", "DentalInventory6.exe")));
        AssertProtected();
    }

    [Fact]
    public async Task WrongSignatureAndAlteredManifest_AreRejectedBeforePreparation()
    {
        var zip = Package();
        var (manifest, signature) = Signed(zip);
        using var stranger = RSA.Create(3072);
        await Assert.ThrowsAsync<InvalidDataException>(() => _stager.PrepareAsync(zip, manifest, signature, stranger, new Version(6, 0, 0)));
        manifest[0] ^= 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => _stager.PrepareAsync(zip, manifest, signature, Trusted, new Version(6, 0, 0)));
        AssertNotPublished();
        Assert.Empty(Directory.GetDirectories(Path.Combine(_program, "Application"), ".pending-*"));
    }

    [Theory]
    [InlineData("5.3.1", "preview", "win-x64")]
    [InlineData("6.0.0", "preview", "win-x64")]
    [InlineData("6.0.1.0", "preview", "win-x64")]
    [InlineData("6.0.1", "stable", "win-x64")]
    [InlineData("6.0.1", "preview", "win-arm64")]
    public async Task WrongVersionOrChannelRejected(string version, string channel, string architecture)
    {
        var zip = Package();
        var (manifest, signature) = Signed(zip, version, channel, architecture);
        await Assert.ThrowsAsync<InvalidDataException>(() => _stager.PrepareAsync(zip, manifest, signature, Trusted, new Version(6, 0, 0)));
        AssertNotPublished();
    }

    [Fact]
    public async Task CorrectlySignedManifestWithWrongDigest_NeverPublishes()
    {
        var zip = Package();
        var (manifest, signature) = Signed(zip, hash: new string('0', 64));
        await Assert.ThrowsAsync<InvalidDataException>(() => _stager.PrepareAsync(zip, manifest, signature, Trusted, new Version(6, 0, 0)));
        AssertNotPublished();
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("server/../../local.key")]
    [InlineData("server/cluster/PG_VERSION")]
    [InlineData("server/backup/file.txt")]
    [InlineData("server/local.key")]
    [InlineData("server/CON.txt")]
    [InlineData("server/desktop/DENTALINVENTORY.WPF.exe")]
    [InlineData("server/DentalInventory6.exe/child.dll")]
    [InlineData("server/bad.dll:stream")]
    [InlineData("server/evil.dll.")]
    [InlineData("data/catalog.json")]
    public async Task SignedButUnsafeZipNeverPublishes(string unsafePath)
    {
        var zip = Package((unsafePath, "bad"));
        var (manifest, signature) = Signed(zip);
        await Assert.ThrowsAsync<InvalidDataException>(() => _stager.PrepareAsync(zip, manifest, signature, Trusted, new Version(6, 0, 0)));
        AssertNotPublished();
        Assert.False(File.Exists(Path.Combine(_root, "outside.txt")));
    }

    [Fact]
    public async Task MissingRequiredLauncherIsRejected()
    {
        var zip = Path.Combine(_root, "missing.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("server/other.dll").Open()))
            writer.Write("other");
        var (manifest, signature) = Signed(zip);
        await Assert.ThrowsAsync<InvalidDataException>(() => _stager.PrepareAsync(zip, manifest, signature, Trusted, new Version(6, 0, 0)));
        AssertNotPublished();
    }

    [Fact]
    public async Task CancelledPreparationAndOverlappingFoldersAreRejected()
    {
        var zip = Package();
        var (manifest, signature) = Signed(zip);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _stager.PrepareAsync(zip, manifest, signature, Trusted,
            new Version(6, 0, 0), new CancellationToken(true)));
        Assert.Throws<InvalidOperationException>(() => new PreviewPackageStager(_previewData, _previewData, _legacyData));
        Assert.Throws<InvalidOperationException>(() => new PreviewPackageStager(Path.Combine(_legacyData, "app"), _previewData, _legacyData));
        Assert.Throws<InvalidOperationException>(() => new PreviewPackageStager(_root, _previewData, _legacyData));
        AssertNotPublished();
    }

    private string Package(params (string Name, string Content)[] extra)
    {
        var path = Path.Combine(_root, "new.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in new[]
        {
            ("server/DentalInventory6.exe", "launcher"),
            ("server/desktop/DentalInventory.WPF.exe", "desktop"),
            ("POKRENI-TRAJNU-PROBU.cmd", "command")
        }.Concat(extra))
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(content);
        }
        return path;
    }

    private static (byte[] Manifest, byte[] Signature) Signed(string zip, string version = "6.0.1",
        string channel = "preview", string architecture = "win-x64", string? hash = null)
    {
        var bytes = File.ReadAllBytes(zip);
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schema = 1, product = "DentalInventory6", channel, architecture, version,
            packageBytes = bytes.LongLength, sha256 = hash ?? Convert.ToHexString(SHA256.HashData(bytes))
        });
        return (manifest, Trusted.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
    }

    private void AssertNotPublished()
    {
        Assert.False(Directory.Exists(Path.Combine(_program, "Application", "6.0.1")));
        Assert.False(File.Exists(Path.Combine(_program, "active.json")));
        AssertProtected();
    }

    private void AssertProtected()
    {
        Assert.Equal("previous", File.ReadAllText(Path.Combine(_old, "old.exe")));
        Assert.Equal("preview-key", File.ReadAllText(Path.Combine(_previewData, "local.key")));
        Assert.Equal("legacy-catalog", File.ReadAllText(Path.Combine(_legacyData, "catalog.json")));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
