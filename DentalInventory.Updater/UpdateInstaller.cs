using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace DentalInventory.Updater;

/// <summary>
/// Pouzdan mehanizam za primenu već preuzetog ZIP ažuriranja.
/// Preuzima se samo verifikovan paket; korisnički podaci se nikada ne menjaju.
/// </summary>
public sealed class UpdateInstaller
{
    private static readonly HashSet<string> PreservedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "data", "backup", "racuni", "logs", "update-backup"
    };

    public async Task ApplyPackageAsync(
        string packagePath,
        string installDirectory,
        string expectedSha256,
        int processId = 0,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(packagePath) || !File.Exists(packagePath))
            throw new FileNotFoundException("Paket ažuriranja nije pronađen.", packagePath);
        if (string.IsNullOrWhiteSpace(expectedSha256) || expectedSha256.Length != 64
            || !expectedSha256.All(Uri.IsHexDigit))
            throw new ArgumentException("Očekivani SHA-256 nije ispravan.", nameof(expectedSha256));

        var target = Path.GetFullPath(installDirectory);
        if (!Directory.Exists(target))
            throw new DirectoryNotFoundException($"Instalacioni folder ne postoji: {target}");

        await VerifyHashAsync(packagePath, expectedSha256, cancellationToken);
        if (processId > 0)
            await WaitForProcessExitAsync(processId, cancellationToken);

        var workRoot = Path.Combine(Path.GetTempPath(), "DentalInventory.Update", Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(workRoot, "stage");
        var backup = Path.Combine(workRoot, "backup");
        Directory.CreateDirectory(stage);
        Directory.CreateDirectory(backup);

        try
        {
            ExtractSafely(packagePath, stage);
            if (!File.Exists(Directory.GetFiles(stage, "DentalInventory.WPF.exe", SearchOption.AllDirectories).FirstOrDefault() ?? string.Empty))
                throw new InvalidDataException("Paket ne sadrži DentalInventory.WPF.exe.");

            CopyInstallFiles(target, backup, preserve: true);
            try
            {
                ClearInstallFiles(target);
                CopyInstallFiles(stage, target, preserve: false);
            }
            catch
            {
                ClearInstallFiles(target);
                CopyInstallFiles(backup, target, preserve: false);
                throw;
            }
        }
        finally
        {
            try { if (Directory.Exists(workRoot)) Directory.Delete(workRoot, recursive: true); }
            catch (IOException) { /* Privremeni folder može ostati za ručno čišćenje. */ }
        }
    }

    private static async Task VerifyHashAsync(string path, string expected, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 provera nije prošla. Ažuriranje je odbijeno.");
    }

    private static async Task WaitForProcessExitAsync(int processId, CancellationToken ct)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            await process.WaitForExitAsync(ct);
        }
        catch (ArgumentException) { /* Proces je već ugašen. */ }
    }

    private static void ExtractSafely(string zipPath, string destination)
    {
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var normalized = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(normalized))
                throw new InvalidDataException("ZIP sadrži apsolutnu putanju.");

            var output = Path.GetFullPath(Path.Combine(destination, normalized));
            if (!output.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ZIP sadrži nedozvoljenu putanju van instalacionog foldera.");

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(output);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            entry.ExtractToFile(output, overwrite: true);
        }
    }

    private static void CopyInstallFiles(string source, string destination, bool preserve)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
        {
            if (Path.GetFileName(file).Equals("DentalInventory.Updater.exe", StringComparison.OrdinalIgnoreCase))
                continue;
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var directory in Directory.GetDirectories(source))
        {
            var name = Path.GetFileName(directory);
            if (preserve && PreservedDirectories.Contains(name)) continue;
            CopyDirectory(directory, Path.Combine(destination, name));
        }
    }

    private static void ClearInstallFiles(string directory)
    {
        foreach (var file in Directory.GetFiles(directory))
        {
            if (Path.GetFileName(file).Equals("DentalInventory.Updater.exe", StringComparison.OrdinalIgnoreCase))
                continue;
            File.Delete(file);
        }
        foreach (var subdirectory in Directory.GetDirectories(directory))
        {
            if (PreservedDirectories.Contains(Path.GetFileName(subdirectory))) continue;
            Directory.Delete(subdirectory, recursive: true);
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        foreach (var directory in Directory.GetDirectories(source))
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }
}