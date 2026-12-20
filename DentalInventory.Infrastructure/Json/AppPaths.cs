namespace DentalInventory.Infrastructure.Json;

/// <summary>
/// Putanje podataka aplikacije. Podaci se čuvaju u korisničkom profilu,
/// tako da ostaju dostupni i kada se nova verzija raspakuje u drugi folder.
/// </summary>
public sealed class AppPaths
{
    public string BaseDir { get; }
    public string StorageDir { get; }
    public string DataDir { get; }
    public string TransactionsFile { get; }
    public string GroupsFile { get; }
    public string CatalogFile { get; }
    public string ShadesFile { get; }
    public string SuppliersFile { get; }
    public string PriceMatrixFile { get; }
    public string OrdersFile { get; }
    public string BackupDir { get; }
    public string RacuniDir { get; }

    public AppPaths(string? baseDir = null, string? storageDir = null)
    {
        BaseDir = baseDir ?? AppContext.BaseDirectory;
        StorageDir = storageDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DentalInventory");
        DataDir = Path.Combine(StorageDir, "data");

        // Jednokratna migracija iz starog rasporeda (data folder pored EXE fajla).
        // Postojeći podaci se nikada ne prepisuju podacima iz starog foldera.
        var legacyDataDir = Path.Combine(BaseDir, "data");
        if (!string.Equals(
                Path.GetFullPath(legacyDataDir),
                Path.GetFullPath(DataDir),
                StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(legacyDataDir))
        {
            Directory.CreateDirectory(DataDir);
            foreach (var sourceFile in Directory.GetFiles(legacyDataDir, "*.json"))
            {
                var destinationFile = Path.Combine(DataDir, Path.GetFileName(sourceFile));
                if (!File.Exists(destinationFile))
                    File.Copy(sourceFile, destinationFile);
            }
        }

        TransactionsFile = Path.Combine(DataDir, "stomatoloske_nabavke.json");
        GroupsFile = Path.Combine(DataDir, "kategorije.json");
        CatalogFile = Path.Combine(DataDir, "katalog.json");
        ShadesFile = Path.Combine(DataDir, "nijanse.json");
        SuppliersFile = Path.Combine(DataDir, "dobavljaci.json");
        PriceMatrixFile = Path.Combine(DataDir, "cene_matrica.json");
        OrdersFile = Path.Combine(DataDir, "narudzbine.json");
        BackupDir = Path.Combine(StorageDir, "backup");
        RacuniDir = Path.Combine(StorageDir, "racuni");

        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(BackupDir);
        Directory.CreateDirectory(RacuniDir);
    }
}
