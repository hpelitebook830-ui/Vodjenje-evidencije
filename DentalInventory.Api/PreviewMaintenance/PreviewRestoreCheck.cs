using DentalInventory.Backup;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class PreviewRestoreCheck
{
    internal static async Task RunAsync(string home, string bin,
        Npgsql.NpgsqlConnectionStringBuilder live, string backup)
    {
        // Only the launcher-generated test fixture is eligible. Never restore into
        // dentalinventory or its real profile cluster.
        var testParent = Path.GetDirectoryName(Path.GetFullPath(home))!;
        if (!Path.GetFileName(testParent).StartsWith("InventoryRestart-", StringComparison.Ordinal)
            || !string.Equals(Path.GetDirectoryName(testParent), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFileName(home), "target", StringComparison.Ordinal)
            || live.Database != VerifiedBackupStore.Database || live.Port != VerifiedBackupStore.Port)
            throw new InvalidOperationException("Restore proba je dozvoljena samo u izolovanom test klasteru.");

        const string restoreName = "inventory_backup_check";
        var restored = new Npgsql.NpgsqlConnectionStringBuilder(live.ConnectionString) { Database = restoreName };
        var admin = new Npgsql.NpgsqlConnectionStringBuilder(live.ConnectionString) { Database = "postgres" };
        await using (var connection = new Npgsql.NpgsqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync();
            await using var identity = new Npgsql.NpgsqlCommand("SHOW data_directory", connection);
            var actual = (string?)await identity.ExecuteScalarAsync();
            if (actual == null || !Path.GetFullPath(actual).Equals(Path.Combine(Path.GetFullPath(home), "cluster"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Restore proba nije povezana sa izolovanim test klasterom.");
            await using var create = new Npgsql.NpgsqlCommand("CREATE DATABASE inventory_backup_check", connection);
            await create.ExecuteNonQueryAsync();
        }

        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(bin, "pg_restore.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("PG", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        start.Environment["PGPASSWORD"] = live.Password;
        foreach (var argument in new[] { "--host=127.0.0.1", "--port=5434", "--username=dentalinventory_user",
            "--dbname=" + restoreName, "--no-password", "--exit-on-error", "--single-transaction",
            "--no-owner", "--no-privileges", Path.Combine(backup, VerifiedBackupStore.ArchiveName) })
            start.ArgumentList.Add(argument);
        using (var process = System.Diagnostics.Process.Start(start) ?? throw new IOException("Restore test failed to start"))
        {
            var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(true); await process.WaitForExitAsync(); throw; }
            await Task.WhenAll(stdout, stderr);
            if (process.ExitCode != 0) throw new IOException("Isolated pg_restore failed: " + process.ExitCode);
        }

        await using var original = new Npgsql.NpgsqlConnection(live.ConnectionString);
        await using var copy = new Npgsql.NpgsqlConnection(restored.ConnectionString);
        await original.OpenAsync();
        await copy.OpenAsync();
        // Compare every row and column of all known business tables; retain
        // ordering independently of storage layout.
        foreach (var table in new[] { "\"Archive\"", "\"Lines\"", "\"Movements\"", "catalog", "matrix" })
        {
            var sql = $"SELECT COALESCE(jsonb_agg(to_jsonb(t) ORDER BY to_jsonb(t)::text), '[]'::jsonb)::text FROM inventory_v6.{table} t";
            await using var originalRows = new Npgsql.NpgsqlCommand(sql, original);
            await using var restoredRows = new Npgsql.NpgsqlCommand(sql, copy);
            if (!Equals(await originalRows.ExecuteScalarAsync(), await restoredRows.ExecuteScalarAsync()))
                throw new InvalidDataException("Restore mismatch: " + table);
        }
        // Both databases are in the disposable fixture; its whole cluster is
        // stopped and removed by the existing LocalStore.Check lifecycle.
    }

}
