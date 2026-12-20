using System.IO.Compression;
using System.Security.Cryptography;
using DentalInventory.Updater;
using Xunit;

namespace DentalInventory.Tests;

public sealed class UpdaterTests
{
    [Fact]
    public async Task ValidPackage_UpdatesApplicationAndPreservesUserData()
    {
        using var temp = new TemporaryDirectory();
        var install = Directory.CreateDirectory(Path.Combine(temp.Path, "app")).FullName;
        Directory.CreateDirectory(Path.Combine(install, "data"));
        await File.WriteAllTextAsync(Path.Combine(install, "DentalInventory.WPF.exe"), "old");
        await File.WriteAllTextAsync(Path.Combine(install, "data", "katalog.json"), "user-data");
        await File.WriteAllTextAsync(Path.Combine(install, "izvestaj_20261220.xlsx"), "user-report");

        var package = CreatePackage(temp.Path, ("DentalInventory.WPF.exe", "new"), ("DentalInventory.dll", "new-library"), ("data/katalog.json", "package-data"));
        var hash = await ComputeSha256Async(package);

        await new UpdateInstaller().ApplyPackageAsync(package, install, hash);

        Assert.Equal("new", await File.ReadAllTextAsync(Path.Combine(install, "DentalInventory.WPF.exe")));
        Assert.Equal("new-library", await File.ReadAllTextAsync(Path.Combine(install, "DentalInventory.dll")));
        Assert.Equal("user-data", await File.ReadAllTextAsync(Path.Combine(install, "data", "katalog.json")));
        Assert.Equal("user-report", await File.ReadAllTextAsync(Path.Combine(install, "izvestaj_20261220.xlsx")));
        Assert.True(Directory.Exists(Path.Combine(install, ".update-backup")));
    }

    [Fact]
    public async Task Rollback_RestoresPreviousApplicationVersion()
    {
        using var temp = new TemporaryDirectory();
        var install = Directory.CreateDirectory(Path.Combine(temp.Path, "app")).FullName;
        var appFile = Path.Combine(install, "DentalInventory.WPF.exe");
        await File.WriteAllTextAsync(appFile, "old");
        var updaterFile = Path.Combine(install, "DentalInventory.Updater.exe");
        await File.WriteAllTextAsync(updaterFile, "old-updater");
        var package = CreatePackage(temp.Path, ("DentalInventory.WPF.exe", "new"), ("DentalInventory.Updater.exe", "new-updater"));
        var hash = await ComputeSha256Async(package);

        await new UpdateInstaller().ApplyPackageAsync(package, install, hash);
        UpdateInstaller.Rollback(install);

        Assert.Equal("old", await File.ReadAllTextAsync(appFile));
        Assert.Equal("old-updater", await File.ReadAllTextAsync(updaterFile));
        Assert.False(Directory.Exists(Path.Combine(install, ".update-backup")));
    }

    [Fact]
    public async Task Confirmation_RemovesRollbackBackupOnlyAfterSuccess()
    {
        using var temp = new TemporaryDirectory();
        var install = Directory.CreateDirectory(Path.Combine(temp.Path, "app")).FullName;
        await File.WriteAllTextAsync(Path.Combine(install, "DentalInventory.WPF.exe"), "old");
        var package = CreatePackage(temp.Path, ("DentalInventory.WPF.exe", "new"));
        var hash = await ComputeSha256Async(package);

        await new UpdateInstaller().ApplyPackageAsync(package, install, hash);
        UpdateInstaller.ConfirmUpdate(install);

        Assert.False(Directory.Exists(Path.Combine(install, ".update-backup")));
        Assert.True(File.Exists(UpdateInstaller.ConfirmationPath(install)));
    }

    [Fact]
    public async Task InvalidHash_RejectsPackageWithoutChangingInstallation()
    {
        using var temp = new TemporaryDirectory();
        var install = Directory.CreateDirectory(Path.Combine(temp.Path, "app")).FullName;
        var appFile = Path.Combine(install, "DentalInventory.WPF.exe");
        await File.WriteAllTextAsync(appFile, "old");
        var package = CreatePackage(temp.Path, ("DentalInventory.WPF.exe", "new"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateInstaller().ApplyPackageAsync(package, install, new string('0', 64)));

        Assert.Equal("old", await File.ReadAllTextAsync(appFile));
    }

    [Fact]
    public async Task ZipTraversal_IsRejectedWithoutChangingInstallation()
    {
        using var temp = new TemporaryDirectory();
        var install = Directory.CreateDirectory(Path.Combine(temp.Path, "app")).FullName;
        var appFile = Path.Combine(install, "DentalInventory.WPF.exe");
        await File.WriteAllTextAsync(appFile, "old");
        var package = Path.Combine(temp.Path, "malicious.zip");
        using (var archive = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../outside.txt");
            await using var writer = new StreamWriter(entry.Open());
            await writer.WriteAsync("bad");
        }
        var hash = await ComputeSha256Async(package);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateInstaller().ApplyPackageAsync(package, install, hash));

        Assert.Equal("old", await File.ReadAllTextAsync(appFile));
        Assert.False(File.Exists(Path.Combine(temp.Path, "outside.txt")));
    }

    private static async Task<string> ComputeSha256Async(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    private static string CreatePackage(string root, params (string Name, string Content)[] files)
    {
        var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in files)
        {
            var entry = archive.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }
        return path;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }
}