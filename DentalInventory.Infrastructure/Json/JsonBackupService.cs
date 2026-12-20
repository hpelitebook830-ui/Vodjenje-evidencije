using System.Text;
using DentalInventory.Application.Abstractions;

namespace DentalInventory.Infrastructure.Json;

public sealed class JsonBackupService : IBackupService
{
    private const int MaxBackups = 30;
    private readonly AppPaths _paths;

    public JsonBackupService(AppPaths paths) => _paths = paths;
    public string BackupFolder => _paths.BackupDir;

    public Task<string?> CreateBackupAsync(CancellationToken ct = default) => CreateBackupAsync(_paths.BackupDir, ct);

    public Task<string?> CreateBackupAsync(string destinationRoot, CancellationToken ct = default)
    {
        try
        {
            var files = new[]
            {
                _paths.TransactionsFile, _paths.GroupsFile, _paths.CatalogFile,
                _paths.ShadesFile, _paths.SuppliersFile, _paths.PriceMatrixFile,
                _paths.OrdersFile
            }.Where(File.Exists).ToArray();

            if (files.Length == 0) return Task.FromResult<string?>(null);

            var backupRoot = Path.GetFullPath(destinationRoot);
            Directory.CreateDirectory(backupRoot);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var folder = Path.Combine(backupRoot, stamp);
            Directory.CreateDirectory(folder);

            foreach (var f in files)
                File.Copy(f, Path.Combine(folder, Path.GetFileName(f)), overwrite: true);

            // Računi su deo poslovne evidencije i moraju biti uključeni u kompletnu rezervnu kopiju.
            if (Directory.Exists(_paths.RacuniDir))
            {
                var receiptBackupDir = Path.Combine(folder, "racuni");
                Directory.CreateDirectory(receiptBackupDir);
                foreach (var receipt in Directory.GetFiles(_paths.RacuniDir))
                    File.Copy(receipt, Path.Combine(receiptBackupDir, Path.GetFileName(receipt)), overwrite: true);

                var racuni = Directory.GetFiles(_paths.RacuniDir)
                    .Select(Path.GetFileName)
                    .OrderBy(x => x)
                    .ToList();
                var txt = new StringBuilder();
                txt.AppendLine($"Spisak arhiviranih računa ({racuni.Count} fajlova):");
                txt.AppendLine($"Datum backup-a: {DateTime.Now:yyyy-MM-dd HH:mm}");
                txt.AppendLine(new string('=', 60));
                foreach (var r in racuni) txt.AppendLine(r);
                File.WriteAllText(Path.Combine(folder, "SPISAK_RACUNA.txt"), txt.ToString(), Encoding.UTF8);
            }

            // rotacija — obriši sve preko 30
            var svi = Directory.GetDirectories(backupRoot)
                .Select(Path.GetFileName)
                .Where(x => x != null && x.Length == 15 && x[8] == '_' && DateTime.TryParseExact(x, "yyyyMMdd_HHmmss", null, System.Globalization.DateTimeStyles.None, out _))
                .OrderBy(x => x)
                .ToList();
            foreach (var stari in svi.Take(Math.Max(0, svi.Count - MaxBackups)))
            {
                try { Directory.Delete(Path.Combine(backupRoot, stari!), true); }
                catch (IOException) { }
            }

            return Task.FromResult<string?>(folder);
        }
        catch (Exception)
        {
            return Task.FromResult<string?>(null);
        }
    }

    public Task<string?> GetLastBackupTimestampAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_paths.BackupDir)) return Task.FromResult<string?>(null);
        var last = Directory.GetDirectories(_paths.BackupDir)
            .Select(Path.GetFileName)
            .OrderBy(x => x)
            .LastOrDefault();
        return Task.FromResult(last);
    }
}
