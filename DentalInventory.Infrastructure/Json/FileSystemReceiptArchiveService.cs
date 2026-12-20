using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using DentalInventory.Application.Abstractions;
using DentalInventory.Domain;

namespace DentalInventory.Infrastructure.Json;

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
