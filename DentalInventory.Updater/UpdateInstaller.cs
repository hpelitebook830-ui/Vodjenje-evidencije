using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace DentalInventory.Updater;

/// <summary>
/// Primenjuje provereni ZIP paket. Čuva prethodnu verziju do eksplicitne
/// potvrde uspešnog pokretanja aplikacije, tako da je moguć naknadni rollback.
/// </summary>
public sealed class UpdateInstaller
{
    private const string BackupFolderName = ".update-backup";
    private const string ConfirmationFileName = ".update-confirmed";
    private static readonly HashSet<string> PreservedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "data", "backup", "racuni", "logs", BackupFolderName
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

        var backup = GetBackupPath(target);
        if (Directory.Exists(backup))
            throw new InvalidOperationException("Prethodno ažuriranje još nije potvrđeno. Pokrenite aplikaciju ili vratite prethodnu verziju.");

        var workRoot = Path.Combine(Path.GetTempPath(), "DentalInventory.Update", Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(workRoot, "stage");
        Directory.CreateDirectory(stage);
        Directory.CreateDirectory(backup);
        var backupCompleted = false;

        try
        {
            ExtractSafely(packagePath, stage);
            if (!File.Exists(Path.Combine(stage, "DentalInventory.WPF.exe")))
                throw new InvalidDataException("Paket ne sadrži DentalInventory.WPF.exe.");

            CopyInstallFiles(target, backup);
            backupCompleted = true;
            try
            {
                ClearInstallFiles(target);
                CopyInstallFiles(stage, target);
            }
            catch
            {
                RestoreBackup(target, backup);
                Directory.Delete(backup, recursive: true);
                throw;
            }
        }
        catch
        {
            if (!backupCompleted && Directory.Exists(backup))
                Directory.Delete(backup, recursive: true);
            throw;
        }
        finally
        {
            try { if (Directory.Exists(workRoot)) Directory.Delete(workRoot, recursive: true); }
            catch (IOException) { /* Privremeni folder može ostati za ručno čišćenje. */ }
        }
    }

    /// <summary>Poziva se tek kada se glavni prozor nove verzije uspešno prikaže.</summary>
    public static void ConfirmUpdate(string installDirectory)
    {
        var target = Path.GetFullPath(installDirectory);
        var backup = GetBackupPath(target);
        if (!Directory.Exists(backup)) return;
        Directory.Delete(backup, recursive: true);
        File.WriteAllText(Path.Combine(target, ConfirmationFileName), DateTime.UtcNow.ToString("O"));
    }

    public static void Rollback(string installDirectory)
    {
        var target = Path.GetFullPath(installDirectory);
        var backup = GetBackupPath(target);
        if (!Directory.Exists(backup))
            throw new DirectoryNotFoundException("Rezervna kopija prethodne verzije nije pronađena.");
        RestoreBackup(target, backup);
        File.Delete(Path.Combine(target, ConfirmationFileName));
        Directory.Delete(backup, recursive: true);
    }

    public static string ConfirmationPath(string installDirectory) =>
        Path.Combine(Path.GetFullPath(installDirectory), ConfirmationFileName);

    private static string GetBackupPath(string target) => Path.Combine(target, BackupFolderName);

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

    private static void CopyInstallFiles(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var directory in Directory.GetDirectories(source))
        {
            var name = Path.GetFileName(directory);
            if (PreservedDirectories.Contains(name)) continue;
            CopyDirectory(directory, Path.Combine(destination, name));
        }
    }

    private static void ClearInstallFiles(string directory)
    {
        foreach (var file in Directory.GetFiles(directory))
        {
            if (IsApplicationOwnedFile(file))
                File.Delete(file);
        }
        foreach (var subdirectory in Directory.GetDirectories(directory))
        {
            if (PreservedDirectories.Contains(Path.GetFileName(subdirectory))) continue;
            if (Path.GetFileName(subdirectory).StartsWith("DentalInventory.", StringComparison.OrdinalIgnoreCase))
                Directory.Delete(subdirectory, recursive: true);
        }
    }

    private static bool IsApplicationOwnedFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.StartsWith("DentalInventory.", StringComparison.OrdinalIgnoreCase)
            && (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase));
    }

    private static void RestoreBackup(string target, string backup)
    {
        ClearInstallFiles(target);
        CopyInstallFiles(backup, target);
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