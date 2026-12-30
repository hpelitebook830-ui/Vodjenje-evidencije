using DentalInventory.Backup;
using Xunit;

namespace DentalInventory.Tests;

public sealed class VerifiedBackupTests
{
    [Fact]
    public async Task CompleteBackup_ContainsDumpReceiptsAndManifest_WithoutTouchingSource()
    {
        using var sample = new PreviewFixture();
        var backup = await VerifiedBackupStore.CreateAsync(sample.Home, FakeDump, ReadableDump);
        var manifest = await VerifiedBackupStore.VerifyAsync(backup);
        Assert.Equal("dentalinventory", manifest.Database);
        Assert.Equal(5434, manifest.Port);
        Assert.Equal(4, manifest.Files.Length);
        Assert.Equal("Ж", File.ReadAllText(Path.Combine(backup, "preview-files", "backup", "import", "racuni", "račun.txt")));
        Assert.Equal("Ж", File.ReadAllText(sample.Receipt));
        Assert.Equal("original", File.ReadAllText(Path.Combine(sample.Home, "import.ok")));
        Assert.Equal("never copy credential", File.ReadAllText(Path.Combine(sample.Home, "local.key")));
        Assert.False(File.Exists(Path.Combine(backup, "preview-files", "local.key")));
        Assert.False(File.Exists(Path.Combine(backup, "preview-files", "cluster", "PG_VERSION")));
        Assert.Equal("5.3 original", File.ReadAllText(sample.Legacy));
    }

    [Fact]
    public async Task FailedDump_CannotPublishOrOverwriteAnEarlierBackup()
    {
        using var sample = new PreviewFixture();
        var previous = await VerifiedBackupStore.CreateAsync(sample.Home, FakeDump, ReadableDump);
        await Assert.ThrowsAsync<IOException>(() => VerifiedBackupStore.CreateAsync(sample.Home,
            async (path, ct) =>
            {
                await File.WriteAllTextAsync(path, "incomplete", ct);
                throw new IOException("simulated disk failure");
            }, ReadableDump));
        var dirs = Directory.GetDirectories(Path.Combine(sample.Home, VerifiedBackupStore.DirectoryName));
        Assert.Single(dirs.Where(d => !Path.GetFileName(d).StartsWith(".pending-")));
        var pending = Assert.Single(dirs.Where(d => Path.GetFileName(d).StartsWith(".pending-")));
        await Assert.ThrowsAsync<InvalidDataException>(() => VerifiedBackupStore.VerifyAsync(pending));
        await VerifiedBackupStore.VerifyAsync(previous);
        Assert.Equal("Ж", File.ReadAllText(sample.Receipt));
    }

    [Fact]
    public async Task UnreadableDump_IsNotPublished()
    {
        using var sample = new PreviewFixture();
        await Assert.ThrowsAsync<InvalidDataException>(() => VerifiedBackupStore.CreateAsync(sample.Home,
            FakeDump, (_, _) => throw new InvalidDataException("unreadable archive")));
        var dirs = Directory.GetDirectories(Path.Combine(sample.Home, VerifiedBackupStore.DirectoryName));
        Assert.All(dirs, d => Assert.StartsWith(".pending-", Path.GetFileName(d)));
    }

    [Fact]
    public async Task TamperedArchive_IsRejected()
    {
        using var sample = new PreviewFixture();
        var backup = await VerifiedBackupStore.CreateAsync(sample.Home, FakeDump, ReadableDump);
        File.WriteAllText(Path.Combine(backup, VerifiedBackupStore.ArchiveName), "changed");
        await Assert.ThrowsAsync<InvalidDataException>(() => VerifiedBackupStore.VerifyAsync(backup));
    }

    [Fact]
    public async Task MissingSupplementalFile_IsRejected()
    {
        using var sample = new PreviewFixture();
        var backup = await VerifiedBackupStore.CreateAsync(sample.Home, FakeDump, ReadableDump);
        File.Delete(Path.Combine(backup, "preview-files", "backup", "import", "racuni", "račun.txt"));
        await Assert.ThrowsAsync<InvalidDataException>(() => VerifiedBackupStore.VerifyAsync(backup));
    }

    [Fact]
    public async Task UnexpectedFile_IsRejected()
    {
        using var sample = new PreviewFixture();
        var backup = await VerifiedBackupStore.CreateAsync(sample.Home, FakeDump, ReadableDump);
        File.WriteAllText(Path.Combine(backup, "extra.txt"), "unexpected");
        await Assert.ThrowsAsync<InvalidDataException>(() => VerifiedBackupStore.VerifyAsync(backup));
    }

    [Fact]
    public async Task MissingImportMarker_StopsBeforeDump()
    {
        using var sample = new PreviewFixture();
        File.Delete(Path.Combine(sample.Home, "import.ok"));
        var invoked = false;
        await Assert.ThrowsAsync<FileNotFoundException>(() => VerifiedBackupStore.CreateAsync(sample.Home,
            (p, ct) => { invoked = true; return FakeDump(p, ct); }, ReadableDump));
        Assert.False(invoked);
    }

    [Fact]
    public async Task CancelledBackup_DoesNotPublish()
    {
        using var sample = new PreviewFixture();
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => VerifiedBackupStore.CreateAsync(sample.Home,
            async (path, ct) => { await FakeDump(path, ct); cancellation.Cancel(); ct.ThrowIfCancellationRequested(); },
            ReadableDump, cancellation.Token));
        Assert.All(Directory.GetDirectories(Path.Combine(sample.Home, VerifiedBackupStore.DirectoryName)),
            d => Assert.StartsWith(".pending-", Path.GetFileName(d)));
    }

    [Fact]
    public async Task TwoBackups_AreIndependentAndNeverReplaced()
    {
        using var sample = new PreviewFixture();
        var first = await VerifiedBackupStore.CreateAsync(sample.Home, FakeDump, ReadableDump);
        File.WriteAllText(sample.Receipt, "second");
        var second = await VerifiedBackupStore.CreateAsync(sample.Home, FakeDump, ReadableDump);
        Assert.NotEqual(first, second);
        await VerifiedBackupStore.VerifyAsync(first);
        await VerifiedBackupStore.VerifyAsync(second);
        const string relative = "preview-files/backup/import/racuni/račun.txt";
        Assert.Equal("Ж", File.ReadAllText(Path.Combine(first, relative)));
        Assert.Equal("second", File.ReadAllText(Path.Combine(second, relative)));
    }

    private static Task FakeDump(string path, CancellationToken ct) =>
        File.WriteAllTextAsync(path, "fake database archive for unit testing", ct);
    private static async Task ReadableDump(string path, CancellationToken ct) =>
        Assert.Equal("fake database archive for unit testing", await File.ReadAllTextAsync(path, ct));

    private sealed class PreviewFixture : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("InventoryBackupTests-").FullName;
        public string Home { get; }
        public string Receipt { get; }
        public string Legacy { get; }

        public PreviewFixture()
        {
            Home = Directory.CreateDirectory(Path.Combine(_root, "DentalInventory6-Preview")).FullName;
            var cluster = Directory.CreateDirectory(Path.Combine(Home, "cluster")).FullName;
            File.WriteAllText(Path.Combine(cluster, "PG_VERSION"), "18");
            File.WriteAllText(Path.Combine(Home, "import.ok"), "original");
            File.WriteAllText(Path.Combine(Home, "local.key"), "never copy credential");
            File.WriteAllText(Path.Combine(Home, "sidebar-mode.txt"), "mini");
            var receipts = Directory.CreateDirectory(Path.Combine(Home, "backup", "import", "racuni")).FullName;
            Receipt = Path.Combine(receipts, "račun.txt");
            File.WriteAllText(Receipt, "Ж");
            Legacy = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "DentalInventory")).FullName, "data.json");
            File.WriteAllText(Legacy, "5.3 original");
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
