using System.Security.Cryptography;
using System.Text.Json;

namespace DentalInventory.Backup;

public sealed record BackupFile(string RelativePath, long Size, string Sha256);
public sealed record BackupManifest(int Format, DateTimeOffset CreatedUtc, string Database,
    int Port, string PostgreSqlMajor, BackupFile[] Files);

/// <summary>
/// A completed backup is published only after the database archive is readable and
/// every copied file passes a size and SHA-256 verification. No retention or restore
/// operation is performed here. The caller must hold the preview session lease.
/// </summary>
public static class VerifiedBackupStore
{
    public const string ArchiveName = "dentalinventory.dump";
    public const string ManifestName = "manifest.json";
    public const string DirectoryName = "update-backups";
    public const string Database = "dentalinventory";
    public const int Port = 5434;

    public static async Task<string> CreateAsync(
        string previewHome,
        Func<string, CancellationToken, Task> dump,
        Func<string, CancellationToken, Task> validateDump,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dump);
        ArgumentNullException.ThrowIfNull(validateDump);
        var home = Path.GetFullPath(previewHome);
        EnsureOrdinary(home);
        var imported = Path.Combine(home, "import.ok");
        var cluster = Path.Combine(home, "cluster");
        EnsureOrdinary(cluster);
        var versionFile = Path.Combine(cluster, "PG_VERSION");
        EnsureOrdinary(versionFile);
        EnsureOrdinary(imported);
        var postgresMajor = (await File.ReadAllTextAsync(versionFile, ct)).Trim();
        if (postgresMajor is not ("16" or "17" or "18"))
            throw new InvalidDataException("Nepodržana verzija PostgreSQL klastera.");

        // The original 5.3 files are never read here. The already imported preview
        // snapshot, including archived receipts and unlinked records, is retained.
        var sources = SupplementalFiles(home);
        var backupRoot = Path.Combine(home, DirectoryName);
        Directory.CreateDirectory(backupRoot);
        EnsureOrdinary(backupRoot);
        var id = DateTimeOffset.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + "-" + Guid.NewGuid().ToString("N");
        var pending = Path.Combine(backupRoot, ".pending-" + id);
        var completed = Path.Combine(backupRoot, id);
        Directory.CreateDirectory(pending);

        // Leave an interrupted/failed directory visibly pending. Never remove or
        // overwrite an earlier completed backup, even if disk space is exhausted.
        var archive = Path.Combine(pending, ArchiveName);
        await dump(archive, ct);
        EnsureOrdinary(archive);
        if (new FileInfo(archive).Length == 0)
            throw new InvalidDataException("PostgreSQL kopija je prazna.");
        FlushFile(archive);
        await validateDump(archive, ct);
        var entries = new List<BackupFile> { await DescribeAsync(pending, archive, ct) };

        foreach (var source in sources)
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(home, source);
            var destination = Path.Combine(pending, "preview-files", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await input.CopyToAsync(output, ct);
                output.Flush(flushToDisk: true);
            }
            var copied = await DescribeAsync(pending, destination, ct);
            var original = await DescribeAsync(home, source, ct);
            if (original.Size != copied.Size || original.Sha256 != copied.Sha256)
                throw new IOException("Dodatni podaci su promenjeni tokom kopiranja.");
            entries.Add(copied);
        }

        if (!sources.SequenceEqual(SupplementalFiles(home), StringComparer.Ordinal))
            throw new IOException("Spisak dodatnih podataka je promenjen tokom kopiranja.");
        foreach (var entry in entries.Skip(1))
        {
            var relative = entry.RelativePath["preview-files/".Length..];
            var original = await DescribeAsync(home, Path.Combine(home, relative), ct);
            if (entry.Size != original.Size || entry.Sha256 != original.Sha256)
                throw new IOException("Dodatni podaci su promenjeni tokom provere.");
        }

        var manifest = new BackupManifest(1, DateTimeOffset.UtcNow, Database, Port, postgresMajor, entries.ToArray());
        var manifestPath = Path.Combine(pending, ManifestName);
        await using (var stream = new FileStream(manifestPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(stream, manifest, cancellationToken: ct);
            stream.Flush(flushToDisk: true);
        }
        await VerifyCoreAsync(pending, ct);
        ct.ThrowIfCancellationRequested();
        Directory.Move(pending, completed);
        return completed;
    }

    public static Task<BackupManifest> VerifyAsync(string backupDirectory, CancellationToken ct = default)
    {
        var fullPath = Path.GetFullPath(backupDirectory);
        if (Path.GetFileName(fullPath).StartsWith(".pending-", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Kopija nije završena.");
        return VerifyCoreAsync(fullPath, ct);
    }

    private static async Task<BackupManifest> VerifyCoreAsync(string root, CancellationToken ct)
    {
        EnsureOrdinary(root);
        var manifestPath = Path.Combine(root, ManifestName);
        EnsureOrdinary(manifestPath);
        BackupManifest manifest;
        await using (var stream = File.OpenRead(manifestPath))
            manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(stream, cancellationToken: ct)
                ?? throw new InvalidDataException("Nedostaje manifest kopije.");
        if (manifest.Format != 1 || manifest.Database != Database || manifest.Port != Port
            || manifest.PostgreSqlMajor is not ("16" or "17" or "18") || manifest.Files is null)
            throw new InvalidDataException("Nepoznat format rezervne kopije.");

        // Compare actual paths rather than opening paths supplied by a manifest.
        // This avoids traversal, duplicate paths and unexpected files.
        var actual = ListTree(root).Where(p => p != manifestPath)
            .Select(p => (Path: p, Relative: Relative(root, p)))
            .ToDictionary(p => p.Relative, p => p.Path, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in manifest.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (entry is null || entry.RelativePath is null || !seen.Add(entry.RelativePath)
                || !actual.TryGetValue(entry.RelativePath, out var path))
                throw new InvalidDataException("Nepotpuna ili neispravna lista datoteka.");
            var observed = await DescribeAsync(root, path, ct);
            if (observed != entry)
                throw new InvalidDataException("Rezervna kopija nije prošla SHA-256 proveru.");
        }
        if (!seen.Contains(ArchiveName) || !seen.Contains("preview-files/import.ok")
            || manifest.Files.Single(x => x.RelativePath == ArchiveName).Size <= 0 || seen.Count != actual.Count)
            throw new InvalidDataException("Rezervna kopija nije potpuna.");
        return manifest;
    }

    private static string[] SupplementalFiles(string home)
    {
        var files = new List<string> { Path.Combine(home, "import.ok") };
        var backups = Path.Combine(home, "backup");
        files.AddRange(ListTree(backups));
        var sidebar = Path.Combine(home, "sidebar-mode.txt");
        if (File.Exists(sidebar)) files.Add(sidebar);
        foreach (var file in files) EnsureOrdinary(file);
        return files.Order(StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<string> ListTree(string directory)
    {
        EnsureOrdinary(directory);
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            var attributes = EnsureOrdinary(path);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                foreach (var child in ListTree(path)) yield return child;
            }
            else yield return path;
        }
    }

    private static FileAttributes EnsureOrdinary(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Simboličke veze i preusmereni folderi nisu dozvoljeni u rezervnoj kopiji.");
        return attributes;
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static async Task<BackupFile> DescribeAsync(string root, string path, CancellationToken ct)
    {
        EnsureOrdinary(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
        return new BackupFile(Relative(root, path), stream.Length, hash);
    }

    private static void FlushFile(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
        file.Flush(flushToDisk: true);
    }
}
