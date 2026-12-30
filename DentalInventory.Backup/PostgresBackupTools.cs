using System.Diagnostics;

namespace DentalInventory.Backup;

/// <summary>Logical backup of the dedicated 6.0 PostgreSQL database, never port 5433.</summary>
public sealed class PostgresBackupTools(string postgresBin, string password)
{
    public Task DumpAsync(string archivePath, CancellationToken ct) =>
        RunAsync("pg_dump", [
            "--host=127.0.0.1", $"--port={VerifiedBackupStore.Port}",
            "--username=dentalinventory_user", $"--dbname={VerifiedBackupStore.Database}",
            "--no-password", "--format=custom", "--file", archivePath
        ], password, ct);

    // Decode the whole archive, not only the table of contents. No SQL is executed.
    public Task ValidateAsync(string archivePath, CancellationToken ct) =>
        RunAsync("pg_restore", ["--exit-on-error", "--file=-", archivePath], null, ct);

    private async Task RunAsync(string name, string[] arguments, string? dbPassword, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        var start = new ProcessStartInfo(Path.Combine(postgresBin, name + (OperatingSystem.IsWindows() ? ".exe" : "")))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        // Do not inherit PGHOST, PGPORT, service files, or other PostgreSQL overrides.
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("PG", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        if (dbPassword != null) start.Environment["PGPASSWORD"] = dbPassword;
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException(name + " nije pokrenut.");
        // Discard decoded SQL; it can contain sensitive inventory content.
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            await Task.WhenAll(stdout, stderr);
        }
        catch
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
            }
            throw;
        }
        if (process.ExitCode != 0)
            throw new IOException($"{name} nije uspeo (izlazni kod {process.ExitCode}). Podaci nisu menjani.");
    }
}
