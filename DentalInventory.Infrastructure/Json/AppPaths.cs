namespace DentalInventory.Infrastructure.Json;

/// <summary>
/// Centralizovane putanje aplikacije. Sve JSON evidencije i arhive definišu se na jednom mestu.
/// </summary>
public sealed class AppPaths
{
    public string BaseDir { get; }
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

    public AppPaths(string? baseDir = null)
    {
        BaseDir = baseDir ?? AppContext.BaseDirectory;
        DataDir = Path.Combine(BaseDir, "data");
        TransactionsFile = Path.Combine(DataDir, "stomatoloske_nabavke.json");
        GroupsFile = Path.Combine(DataDir, "kategorije.json");
        CatalogFile = Path.Combine(DataDir, "katalog.json");
        ShadesFile = Path.Combine(DataDir, "nijanse.json");
        SuppliersFile = Path.Combine(DataDir, "dobavljaci.json");
        PriceMatrixFile = Path.Combine(DataDir, "cene_matrica.json");
        OrdersFile = Path.Combine(DataDir, "narudzbine.json");
        BackupDir = Path.Combine(BaseDir, "backup");
        RacuniDir = Path.Combine(BaseDir, "racuni");

        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(BackupDir);
        Directory.CreateDirectory(RacuniDir);
    }
}