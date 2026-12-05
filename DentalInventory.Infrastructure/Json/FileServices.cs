using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using DentalInventory.Application.Abstractions;
using DentalInventory.Domain;

namespace DentalInventory.Infrastructure.Json;

// ─────────── Backup ───────────

public sealed class JsonBackupService : IBackupService
{
    private const int MaxBackups = 30;
    private readonly AppPaths _paths;

    public JsonBackupService(AppPaths paths) => _paths = paths;
    public string BackupFolder => _paths.BackupDir;

    public Task<string?> CreateBackupAsync(CancellationToken ct = default)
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

            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var folder = Path.Combine(_paths.BackupDir, stamp);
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
            var svi = Directory.GetDirectories(_paths.BackupDir)
                .Select(Path.GetFileName)
                .Where(x => x != null)
                .OrderBy(x => x)
                .ToList();
            foreach (var stari in svi.Take(Math.Max(0, svi.Count - MaxBackups)))
            {
                try { Directory.Delete(Path.Combine(_paths.BackupDir, stari!), true); }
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

// ─────────── Arhiva računa ───────────

public sealed class FileSystemReceiptArchiveService : IReceiptArchiveService
{
    private readonly AppPaths _paths;

    public FileSystemReceiptArchiveService(AppPaths paths) => _paths = paths;
    public string RacuniFolder => _paths.RacuniDir;

    public Task<string> ArchiveAsync(string originalPath, string supplier, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(originalPath).ToLowerInvariant();
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
        var dob = SafeName(string.IsNullOrWhiteSpace(supplier) ? "nepoznat" : supplier);
        var name = $"{stamp}_{dob}{ext}";
        var dest = Path.Combine(_paths.RacuniDir, name);
        int i = 1;
        while (File.Exists(dest))
        {
            name = $"{stamp}_{dob}_{i}{ext}";
            dest = Path.Combine(_paths.RacuniDir, name);
            i++;
        }
        File.Copy(originalPath, dest);
        return Task.FromResult(Path.GetRelativePath(_paths.BaseDir, dest));
    }

    /// <summary>Ekvivalent Python <c>sigurno_ime</c> — zameni sve ne-slova/cifre sa _.</summary>
    private static string SafeName(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') sb.Append(ch);
            else sb.Append('_');
        }
        var result = sb.ToString().Trim('_');
        return result.Length > 50 ? result[..50] : result;
    }
}

// ─────────── Excel / CSV izveštaji ───────────

public sealed class ClosedXmlReportExportService : IReportExportService
{
    private readonly AppPaths _paths;
    private readonly IMaterialCatalogService _catalog;
    private readonly IInventoryService _inventory;

    public ClosedXmlReportExportService(AppPaths paths, IMaterialCatalogService catalog, IInventoryService inventory)
    {
        _paths = paths; _catalog = catalog; _inventory = inventory;
    }

    public async Task<string> ExportStockAndTransactionsExcelAsync(CancellationToken ct = default)
    {
        var groups = await _catalog.GetGroupsAsync(ct);
        var materials = await _catalog.GetMaterialsAsync(ct);
        var tx = await _inventory.GetTransactionsAsync(ct);

        var path = Path.Combine(_paths.BaseDir, $"izvestaj_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
        using var wb = new XLWorkbook();

        // List 1: Stanje
        var ws1 = wb.Worksheets.Add("Stanje zaliha");
        var headers1 = new[] { "Kategorija", "Materijal", "Nijansa", "Stanje", "Jedinica", "Min. zaliha", "Status" };
        for (int c = 0; c < headers1.Length; c++)
        {
            ws1.Cell(1, c + 1).Value = headers1[c];
            ws1.Cell(1, c + 1).Style.Font.Bold = true;
            ws1.Cell(1, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#1F3A60");
            ws1.Cell(1, c + 1).Style.Font.FontColor = XLColor.White;
        }

        int row = 2;
        foreach (var m in materials)
        {
            var group = groups.FirstOrDefault(g => g.Id == m.GroupId);
            var kat = group?.Name ?? "—";
            var st = await _inventory.GetStockOnHandAsync(m.Name, m.Shade ?? "", ct);
            var status = st <= 0 ? "NEMA" : (m.MinStockLevel > 0 && st <= m.MinStockLevel ? "NISKO" : "OK");
            ws1.Cell(row, 1).Value = kat;
            ws1.Cell(row, 2).Value = m.Name;
            ws1.Cell(row, 3).Value = m.Shade ?? "—";
            ws1.Cell(row, 4).Value = (double)st;
            ws1.Cell(row, 5).Value = m.Unit;
            ws1.Cell(row, 6).Value = (double)m.MinStockLevel;
            ws1.Cell(row, 7).Value = status;
            row++;
        }

        // List 2: Transakcije
        var ws2 = wb.Worksheets.Add("Transakcije");
        var headers2 = new[] { "Datum", "Tip", "Dobavljač", "Kategorija", "Materijal", "Nijansa",
                               "Količina", "Jedinica", "Ukupna cena", "Cena/jed", "Rok", "Račun", "Napomena" };
        for (int c = 0; c < headers2.Length; c++)
        {
            ws2.Cell(1, c + 1).Value = headers2[c];
            ws2.Cell(1, c + 1).Style.Font.Bold = true;
            ws2.Cell(1, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#1F3A60");
            ws2.Cell(1, c + 1).Style.Font.FontColor = XLColor.White;
        }
        row = 2;
        foreach (var t in tx)
        {
            ws2.Cell(row, 1).Value = t.Datum;
            ws2.Cell(row, 2).Value = t.Tip == TransactionType.Ulaz ? "ulaz" : "izlaz";
            ws2.Cell(row, 3).Value = t.Dobavljac;
            ws2.Cell(row, 4).Value = t.Kategorija;
            ws2.Cell(row, 5).Value = t.Materijal;
            ws2.Cell(row, 6).Value = t.Nijansa;
            ws2.Cell(row, 7).Value = (double)t.Kolicina;
            ws2.Cell(row, 8).Value = t.Jedinica;
            ws2.Cell(row, 9).Value = (double)t.Cena;
            ws2.Cell(row, 10).Value = (double)t.CenaPoJedinici;
            ws2.Cell(row, 11).Value = t.RokTrajanja;
            ws2.Cell(row, 12).Value = t.RacunFajl;
            ws2.Cell(row, 13).Value = t.Napomena;
            row++;
        }

        foreach (var ws in wb.Worksheets)
            ws.Columns().AdjustToContents();

        wb.SaveAs(path);
        return path;
    }

    public async Task<string> ExportTransactionsCsvAsync(CancellationToken ct = default)
    {
        var tx = await _inventory.GetTransactionsAsync(ct);
        var path = Path.Combine(_paths.BaseDir, $"transakcije_{DateTime.Now:yyyyMMdd_HHmm}.csv");
        var sb = new StringBuilder();
        sb.AppendLine("Datum;Tip;Dobavljač;Kategorija;Materijal;Nijansa;Količina;Jedinica;Ukupna cena;Cena/jed;Rok;Račun;Napomena");
        foreach (var t in tx)
        {
            sb.AppendLine(string.Join(";",
                Escape(t.Datum), t.Tip == TransactionType.Ulaz ? "ulaz" : "izlaz",
                Escape(t.Dobavljac), Escape(t.Kategorija), Escape(t.Materijal), Escape(t.Nijansa),
                t.Kolicina.ToString("0.##", CultureInfo.InvariantCulture),
                Escape(t.Jedinica),
                t.Cena.ToString("0.##", CultureInfo.InvariantCulture),
                t.CenaPoJedinici.ToString("0.##", CultureInfo.InvariantCulture),
                Escape(t.RokTrajanja), Escape(t.RacunFajl), Escape(t.Napomena)));
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true)); // BOM kao Python utf-8-sig
        return path;
    }

    public async Task<string> ExportMonthlyReportExcelAsync(int year, int month, CancellationToken ct = default)
    {
        var tx = await _inventory.GetTransactionsAsync(ct);
        var prefix = $"{year:D4}-{month:D2}";
        var ulazi = tx.Where(t => t.Tip == TransactionType.Ulaz && t.Datum.StartsWith(prefix)).ToList();
        var izlazi = tx.Where(t => t.Tip == TransactionType.Izlaz && t.Datum.StartsWith(prefix)).ToList();

        var path = Path.Combine(_paths.BaseDir,
            $"mesecni_izvestaj_{year}_{month:D2}.xlsx");
        using var wb = new XLWorkbook();

        AddTxSheet(wb, "Ulazi", ulazi);
        AddTxSheet(wb, "Izlazi", izlazi);

        // Sumarno
        var wsS = wb.Worksheets.Add("Sumarno po materijalu");
        var hs = new[] { "Materijal", "Nijansa", "Ulaz", "Izlaz", "Ostatak", "Potrošeno (din)" };
        for (int c = 0; c < hs.Length; c++)
        {
            wsS.Cell(1, c + 1).Value = hs[c];
            wsS.Cell(1, c + 1).Style.Font.Bold = true;
            wsS.Cell(1, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#1F3A60");
            wsS.Cell(1, c + 1).Style.Font.FontColor = XLColor.White;
        }
        var keys = ulazi.Select(t => (t.Materijal, t.Nijansa))
            .Concat(izlazi.Select(t => (t.Materijal, t.Nijansa)))
            .Distinct();
        int r = 2;
        foreach (var (mat, nij) in keys.OrderBy(k => k.Materijal))
        {
            var inQty = ulazi.Where(t => t.Materijal == mat && t.Nijansa == nij).Sum(t => t.Kolicina);
            var outQty = izlazi.Where(t => t.Materijal == mat && t.Nijansa == nij).Sum(t => t.Kolicina);
            var spent = izlazi.Where(t => t.Materijal == mat && t.Nijansa == nij).Sum(t => t.Cena);
            wsS.Cell(r, 1).Value = mat;
            wsS.Cell(r, 2).Value = nij;
            wsS.Cell(r, 3).Value = (double)inQty;
            wsS.Cell(r, 4).Value = (double)outQty;
            wsS.Cell(r, 5).Value = (double)(inQty - outQty);
            wsS.Cell(r, 6).Value = (double)spent;
            r++;
        }

        foreach (var ws in wb.Worksheets) ws.Columns().AdjustToContents();
        wb.SaveAs(path);
        return path;
    }

    private static void AddTxSheet(XLWorkbook wb, string name, List<StockTransaction> tx)
    {
        var ws = wb.Worksheets.Add(name);
        var headers = new[] { "Datum", "Dobavljač", "Kategorija", "Materijal", "Nijansa",
                              "Količina", "Jedinica", "Ukupna cena", "Cena/jed", "Rok", "Napomena" };
        for (int c = 0; c < headers.Length; c++)
        {
            ws.Cell(1, c + 1).Value = headers[c];
            ws.Cell(1, c + 1).Style.Font.Bold = true;
            ws.Cell(1, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#1F3A60");
            ws.Cell(1, c + 1).Style.Font.FontColor = XLColor.White;
        }
        int r = 2;
        foreach (var t in tx.OrderBy(x => x.Datum))
        {
            ws.Cell(r, 1).Value = t.Datum;
            ws.Cell(r, 2).Value = t.Dobavljac;
            ws.Cell(r, 3).Value = t.Kategorija;
            ws.Cell(r, 4).Value = t.Materijal;
            ws.Cell(r, 5).Value = t.Nijansa;
            ws.Cell(r, 6).Value = (double)t.Kolicina;
            ws.Cell(r, 7).Value = t.Jedinica;
            ws.Cell(r, 8).Value = (double)t.Cena;
            ws.Cell(r, 9).Value = (double)t.CenaPoJedinici;
            ws.Cell(r, 10).Value = t.RokTrajanja;
            ws.Cell(r, 11).Value = t.Napomena;
            r++;
        }
    }

    private static string Escape(string? s) =>
        (s ?? "").Replace(";", ",").Replace("\n", " ").Replace("\r", " ");
}