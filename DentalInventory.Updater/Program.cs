namespace DentalInventory.Updater;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 1 && args[0] is "--help" or "-h")
        {
            Console.WriteLine("DentalInventory.Updater --apply <zip> --target <folder> --sha256 <hash> [--wait-pid <pid>]");
            return 0;
        }

        try
        {
            var options = Parse(args);
            if (!options.TryGetValue("--apply", out var package)
                || !options.TryGetValue("--target", out var target)
                || !options.TryGetValue("--sha256", out var hash))
                throw new ArgumentException("Nedostaju obavezni argumenti. Pokrenite sa --help.");

            var processId = options.TryGetValue("--wait-pid", out var pidText)
                && int.TryParse(pidText, out var pid) ? pid : 0;

            await new UpdateInstaller().ApplyPackageAsync(package, target, hash, processId);
            Console.WriteLine("Ažuriranje je uspešno primenjeno.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Ažuriranje nije primenjeno: {ex.Message}");
            return 1;
        }
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
                throw new ArgumentException($"Neispravan argument: {args[i]}");
            result[args[i]] = args[++i];
        }
        return result;
    }
}