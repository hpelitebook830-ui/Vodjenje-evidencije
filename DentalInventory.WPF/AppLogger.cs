using System.IO;
using System.Text;

namespace DentalInventory.WPF;

/// <summary>
/// Minimalno lokalno logovanje neočekivanih grešaka, bez slanja podataka van računara.
/// </summary>
internal static class AppLogger
{
    private static readonly object Sync = new();

    public static string LogDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DentalInventory", "logs");

    public static void Log(string source, Exception exception)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(LogDirectory);
                var path = Path.Combine(LogDirectory, $"dentalinventory-{DateTime.Now:yyyyMMdd}.log");
                var entry = new StringBuilder()
                    .AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {source}")
                    .AppendLine(exception.ToString())
                    .AppendLine(new string('-', 80))
                    .ToString();
                File.AppendAllText(path, entry, Encoding.UTF8);
            }
        }
        catch
        {
            // Logovanje nikada ne sme da izazove dodatni pad aplikacije.
        }
    }
}
