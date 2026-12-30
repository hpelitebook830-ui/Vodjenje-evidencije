using DentalInventory.Backup;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class PreviewBackupRunner
{
    internal static async Task RunAsync(string root, string cluster, string bin,
        string user, string password, bool verifyRestore)
    {
        // Dedicated backup mode: no database creation, import, schema upgrade or UI.
        var backupConnection = new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = VerifiedBackupStore.Port,
            Database = VerifiedBackupStore.Database, Username = user, Password = password, Pooling = false
        };
        await using (var connection = new Npgsql.NpgsqlConnection(backupConnection.ConnectionString))
        {
            await connection.OpenAsync();
            await using var identity = new Npgsql.NpgsqlCommand("SHOW data_directory", connection);
            var actual = (string?)await identity.ExecuteScalarAsync();
            if (actual == null || !Path.GetFullPath(actual).Equals(Path.GetFullPath(cluster), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("PostgreSQL server nije iz očekivanog probnog klastera.");
        }
        var tools = new PostgresBackupTools(bin, password);
        var folder = await VerifiedBackupStore.CreateAsync(root, tools.DumpAsync, tools.ValidateAsync);
        if (verifyRestore) await PreviewRestoreCheck.RunAsync(root, bin, backupConnection, folder);
        Console.WriteLine("Proverena PostgreSQL kopija: " + folder);
    }
}
