using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

[assembly: InternalsVisibleTo("DentalInventory.Tests")]

namespace DentalInventory.Updater.Preview;

/// <summary>
/// Prepares an immutable version directory without an active-version pointer,
/// executing code, stopping services, or touching either application's data.
/// Only the test assembly may substitute an isolated filesystem root.
/// </summary>
public sealed class PreviewPackageStager
{
    private const long MaxExpandedBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxEntries = 20000;
    private readonly string _programRoot;
    private readonly string[] _protectedRoots;

    internal PreviewPackageStager(string programRoot, params string[] protectedRoots)
    {
        _programRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(programRoot));
        _protectedRoots = protectedRoots.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).ToArray();
        if (_protectedRoots.Length != 2 || _protectedRoots.Any(p => Overlaps(p, _programRoot)) ||
            string.Equals(_programRoot, Path.GetPathRoot(_programRoot), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Programski i korisnički folderi moraju biti odvojeni.");
    }

    public static PreviewPackageStager ForCurrentUser()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(profile) || !Path.IsPathFullyQualified(profile))
            throw new InvalidOperationException("Lokalni korisnički folder nije dostupan.");
        return new(Path.Combine(profile, "DentalInventory6-Program"),
            Path.Combine(profile, "DentalInventory6-Preview"), Path.Combine(profile, "DentalInventory"));
    }

    public async Task<string> PrepareAsync(string packagePath, byte[] signedManifest, byte[] signature,
        RSA trustedKey, Version installedVersion, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        // Copy the manifest and signature, so the verified bytes are exactly the bytes we retain.
        var manifestBytes = signedManifest.ToArray();
        var signatureBytes = signature.ToArray();
        var release = PreviewReleaseManifest.Verify(manifestBytes, signatureBytes, trustedKey, installedVersion);
        var application = Path.Combine(_programRoot, "Application");
        var final = Path.Combine(application, release.Version.ToString(3));
        CheckDirectoryChain(application);
        if (Path.Exists(final))
            throw new IOException("Ova verzija već postoji; nikada se ne prepisuje.");

        // Only read from the supplied ZIP; write a private copy into a new transaction directory.
        await using var input = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        if (input.Length != release.PackageBytes)
            throw new InvalidDataException("Veličina preuzetog paketa nije ispravna.");

        Directory.CreateDirectory(application);
        CheckDirectoryChain(application);
        var pending = Path.Combine(application, ".pending-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pending);
        CheckDirectoryChain(pending);
        // Never recursively clean directories on an error. A failed transaction remains
        // unpublished and can be inspected; no previously prepared version is removed.
        var retained = Path.Combine(pending, "package.zip");
        await using (var output = new FileStream(retained, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, true))
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[65536];
            long copied = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) != 0)
            {
                copied += read;
                if (copied > release.PackageBytes) throw new InvalidDataException("Veličina paketa je promenjena.");
                hasher.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
            }
            if (copied != release.PackageBytes || Convert.ToHexString(hasher.GetHashAndReset()) != release.Sha256)
                throw new InvalidDataException("SHA-256 provera Preview paketa nije prošla.");
            output.Flush(flushToDisk: true);
            output.Position = 0;
            using var archive = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
            var entries = ValidateArchive(archive);
            await ExtractAsync(entries, Path.Combine(pending, "payload"), ct);
        }
        await WriteNewAsync(Path.Combine(pending, "release-manifest.json"), manifestBytes, ct);
        await WriteNewAsync(Path.Combine(pending, "release-manifest.sig"), signatureBytes, ct);
        ct.ThrowIfCancellationRequested();
        CheckDirectoryChain(application);
        CheckDirectoryChain(pending);
        if (Path.Exists(final)) throw new IOException("Ciljna verzija već postoji.");
        // A single same-volume rename publishes a complete, inactive candidate.
        // Interruption before this point leaves only .pending-*; this is not activation.
        Directory.Move(pending, final);
        return final;
    }

    private static async Task WriteNewAsync(string path, byte[] bytes, CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true);
        await file.WriteAsync(bytes, ct);
        file.Flush(flushToDisk: true);
    }

    private static bool Overlaps(string a, string b) =>
        a.Equals(b, StringComparison.OrdinalIgnoreCase) ||
        a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
        b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private void CheckDirectoryChain(string path)
    {
        if (_protectedRoots.Any(p => Overlaps(p, path)))
            throw new IOException("Korisnički folder nije dozvoljeno koristiti za instalaciju.");
        for (var current = new DirectoryInfo(path); current != null; current = current.Parent)
        {
            // GetAttributes catches reparse points even when a link target is missing.
            try
            {
                var attributes = File.GetAttributes(current.FullName);
                if ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) == 0)
                    throw new IOException("Preusmeren ili neispravan programski folder.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    private sealed record Entry(ZipArchiveEntry Zip, string Relative, bool Directory);
    private static List<Entry> ValidateArchive(ZipArchive archive)
    {
        if (archive.Entries.Count is 0 or > MaxEntries) throw new InvalidDataException("Broj ZIP stavki nije dozvoljen.");
        var result = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nodes = new Dictionary<string, (string Spelling, bool Directory)>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var zip in archive.Entries)
        {
            var directory = zip.FullName.EndsWith('/');
            var path = directory ? zip.FullName[..^1] : zip.FullName;
            var parts = path.Split('/');
            if (parts.Length > 20 || path.Length > 200 || parts.Any(p => !SafeSegment(p)) ||
                !seen.Add(path) || (zip.ExternalAttributes & 0x400) != 0 ||
                ((zip.ExternalAttributes >> 16) & 0xf000) is not (0 or 0x4000 or 0x8000))
                throw new InvalidDataException("Nedozvoljena ili duplirana ZIP putanja.");
            if (parts[0] != "server" &&
                !(parts.Length == 1 && !directory && parts[0] is ("POKRENI-TRAJNU-PROBU.cmd" or "POKRENI-DEMO.cmd")))
                throw new InvalidDataException("Paket sadrži fajl van namenskog programskog rasporeda.");
            if (parts.Length == 1 && parts[0] == "server" && !directory)
                throw new InvalidDataException("Server mora biti direktorijum.");

            for (int i = 0; i < parts.Length; i++)
            {
                var node = string.Join("/", parts.Take(i + 1));
                var isDirectory = i != parts.Length - 1 || directory;
                if (nodes.TryGetValue(node, out var previous) &&
                    (previous.Spelling != node || previous.Directory != isDirectory))
                    throw new InvalidDataException("Sukob imena ili tipa ZIP stavki.");
                nodes[node] = (node, isDirectory);
            }
            if (zip.Length < 0 || zip.Length > MaxExpandedBytes - total || (directory && zip.Length != 0))
                throw new InvalidDataException("Raspakovana veličina nije dozvoljena.");
            total += zip.Length;
            result.Add(new(zip, path, directory));
        }

        foreach (var required in new[] { "server/DentalInventory6.exe", "server/desktop/DentalInventory.WPF.exe", "POKRENI-TRAJNU-PROBU.cmd" })
            if (!nodes.TryGetValue(required, out var entry) || entry.Directory || entry.Spelling != required ||
                !result.Any(e => e.Relative == required && e.Zip.Length > 0))
                throw new InvalidDataException("Nedostaje obavezni programski fajl: " + required);
        return result;
    }

    private static readonly HashSet<string> Forbidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "data", "cluster", "backup", "update-backups", "racuni", "local.key", "key.txt",
        "session.lock", "import.ok", "sidebar-mode.txt", "postgres.log", ".update-backup",
        "DentalInventory6-Preview", "DentalInventory", "PG_VERSION", "postmaster.pid"
    };
    private static bool SafeSegment(string part)
    {
        if (part.Length is 0 or > 120 || part is "." or ".." || part.EndsWith('.') ||
            part.StartsWith(' ') || part.EndsWith(' ') || Forbidden.Contains(part) ||
            !part.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '+' or ' '))
            return false;
        var stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CLOCK" or "CONIN" or "CONOUT") &&
            !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
              stem[3] is >= '0' and <= '9');
    }

    private async Task ExtractAsync(List<Entry> entries, string payload, CancellationToken ct)
    {
        Directory.CreateDirectory(payload);
        foreach (var item in entries)
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(payload, item.Relative.Replace('/', Path.DirectorySeparatorChar));
            if (!Path.GetFullPath(path).StartsWith(payload + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ZIP stavka je van programskog foldera.");
            if (item.Directory)
            {
                CheckDirectoryChain(path);
                Directory.CreateDirectory(path);
                continue;
            }
            var parent = Path.GetDirectoryName(path)!;
            CheckDirectoryChain(parent);
            Directory.CreateDirectory(parent);
            CheckDirectoryChain(parent);
            await using var source = item.Zip.Open();
            await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
            var buffer = new byte[65536];
            long written = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) != 0)
            {
                written += read;
                if (written > item.Zip.Length) throw new InvalidDataException("ZIP veličina je neispravna.");
                await destination.WriteAsync(buffer.AsMemory(0, read), ct);
            }
            if (written != item.Zip.Length) throw new InvalidDataException("ZIP stavka je nepotpuna.");
            destination.Flush(flushToDisk: true);
        }
    }
}
