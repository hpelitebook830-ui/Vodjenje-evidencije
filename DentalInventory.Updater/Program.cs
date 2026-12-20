using System.Diagnostics;

namespace DentalInventory.Updater;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            var options = Parse(args);
            if (options.ContainsKey("--help") || options.ContainsKey("-h"))
            {
                Console.WriteLine("DentalInventory.Updater --apply <zip> --target <folder> --sha256 <hash> [--wait-pid <pid>] [--launch-exe <file>]");
                Console.WriteLine("DentalInventory.Updater --confirm --target <folder>");
                Console.WriteLine("DentalInventory.Updater --rollback --target <folder>");
                return 0;
            }

            if (!options.TryGetValue("--target", out var target))
                throw new ArgumentException("Nedostaje --target.");

            if (options.ContainsKey("--confirm"))
            {
                UpdateInstaller.ConfirmUpdate(target);
                return 0;
            }

            if (options.ContainsKey("--rollback"))
            {
                UpdateInstaller.Rollback(target);
                return 0;
            }

            if (!options.TryGetValue("--apply", out var package)
                || !options.TryGetValue("--sha256", out var hash))
                throw new ArgumentException("Nedostaju obavezni argumenti. Pokrenite sa --help.");

            if (RelaunchFromExternalCopyIfNeeded(args, target)) return 0;

            var processId = options.TryGetValue("--wait-pid", out var pidText)
                && int.TryParse(pidText, out var pid) ? pid : 0;

            await new UpdateInstaller().ApplyPackageAsync(package, target, hash, processId);

            if (options.TryGetValue("--launch-exe", out var executable))
                return await LaunchAndConfirmAsync(target, executable, ParseTimeout(options));

            Console.WriteLine("Paket je primenjen. Rezervna kopija ostaje sačuvana do potvrde pokretanja.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Ažuriranje nije primenjeno: {ex.Message}");
            return 1;
        }
    }

    private static bool RelaunchFromExternalCopyIfNeeded(string[] args, string target)
    {
        var currentExecutable = Environment.ProcessPath;
        var installedUpdater = Path.Combine(Path.GetFullPath(target), "DentalInventory.Updater.exe");
        if (string.IsNullOrWhiteSpace(currentExecutable)
            || !Path.GetFullPath(currentExecutable).Equals(installedUpdater, StringComparison.OrdinalIgnoreCase))
            return false;

        var externalDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DentalInventory", "Updater");
        Directory.CreateDirectory(externalDirectory);
        var externalExecutable = Path.Combine(externalDirectory, "DentalInventory.Updater.exe");
        File.Copy(currentExecutable, externalExecutable, overwrite: true);

        var startInfo = new ProcessStartInfo
        {
            FileName = externalExecutable,
            WorkingDirectory = externalDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (var argument in args) startInfo.ArgumentList.Add(argument);
        _ = Process.Start(startInfo) ?? throw new InvalidOperationException("Ne mogu da pokrenem privremenu kopiju programa za ažuriranje.");
        return true;
    }

    private static async Task<int> LaunchAndConfirmAsync(string target, string executable, int timeoutSeconds)
    {
        if (!string.Equals(Path.GetFileName(executable), executable, StringComparison.Ordinal))
            throw new ArgumentException("Putanja programa za pokretanje mora biti samo naziv .exe datoteke.");

        var appPath = Path.Combine(Path.GetFullPath(target), executable);
        if (!File.Exists(appPath))
            throw new FileNotFoundException("Aplikacija za pokretanje nije pronađena.", appPath);

        var confirmation = UpdateInstaller.ConfirmationPath(target);
        if (File.Exists(confirmation)) File.Delete(confirmation);

        Process process;
        try
        {
            process = Process.Start(new ProcessStartInfo(appPath)
            {
                WorkingDirectory = Path.GetFullPath(target),
                UseShellExecute = true
            }) ?? throw new InvalidOperationException("Nova verzija aplikacije nije mogla da se pokrene.");
        }
        catch
        {
            UpdateInstaller.Rollback(target);
            Process.Start(new ProcessStartInfo(appPath)
            {
                WorkingDirectory = Path.GetFullPath(target),
                UseShellExecute = true
            });
            throw;
        }

        using (process)
        {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(confirmation))
            {
                File.Delete(confirmation);
                Console.WriteLine("Nova verzija je uspešno pokrenuta i potvrđena.");
                return 0;
            }

            if (process.HasExited)
                break;

            await Task.Delay(500);
        }

        if (!process.HasExited)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
        }

        UpdateInstaller.Rollback(target);
        Process.Start(new ProcessStartInfo(appPath)
        {
            WorkingDirectory = Path.GetFullPath(target),
            UseShellExecute = true
        });
        Console.Error.WriteLine("Nova verzija nije potvrdila pokretanje. Vraćena je prethodna verzija.");
        return 2;
        }
    }

    private static int ParseTimeout(IReadOnlyDictionary<string, string> options) =>
        options.TryGetValue("--timeout-seconds", out var value) && int.TryParse(value, out var seconds)
            ? Math.Clamp(seconds, 15, 600)
            : 90;

    private static Dictionary<string, string> Parse(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) && args[i] is not "-h")
                throw new ArgumentException($"Neispravan argument: {args[i]}");

            if (args[i] is "--confirm" or "--rollback" or "--help" or "-h")
                result[args[i]] = "true";
            else
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"Nedostaje vrednost za {args[i]}.");
                result[args[i]] = args[++i];
            }
        }
        return result;
    }
}