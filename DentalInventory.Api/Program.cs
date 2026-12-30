using DentalInventory.Domain;
using DentalInventory.Backup;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;

#if INVENTORY6
// The dedicated Windows entry point must never fall through to the generic API.
if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("DentalInventory 6.0 zahteva Windows.");
if (args.Length == 0) args = ["--preview"];
if (args is not ["--preview"] and not ["--preview-check"] and not ["--demo-check"] and not ["--demo"] and not ["--backup-preview"])
    throw new ArgumentException("Nepoznat režim pokretanja DentalInventory 6.0.");
#endif

if (OperatingSystem.IsWindows() && args is ["--backup-preview"])
{
    await Demo.Run(false, LocalStore.Home, backupOnly: true);
    return;
}

if (OperatingSystem.IsWindows() && args is ["--preview"] or ["--preview-check"])
{
    if (args[0] == "--preview-check") await LocalStore.Check();
    else await Demo.Run(false, LocalStore.Home, LocalStore.Source);
    return;
}
if (args is ["--demo"] or ["--demo-check"])
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    await Demo.Run(args[0] == "--demo-check");
    return;
}
var connection = Environment.GetEnvironmentVariable("INVENTORY_DB") ?? throw new InvalidOperationException("Set INVENTORY_DB to a dedicated PostgreSQL database.");
var target = new Npgsql.NpgsqlConnectionStringBuilder(connection);
if (target.Port == 5433 || target.Host is not ("localhost" or "127.0.0.1") || target.Database != (args is ["--self-test"] ? "inventory_test" : "dentalinventory"))
    throw new InvalidOperationException("Potreban je zaseban lokalni DentalInventory server.");
var builder = WebApplication.CreateBuilder(args: Array.Empty<string>());
builder.Services.AddDbContext<Inventory>(o => o.UseNpgsql(connection));
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Inventory>();
    if (args is ["--self-test"])
    {
        if (db.Database.GetDbConnection().Database != "inventory_test") throw new InvalidOperationException();
        await db.Database.EnsureCreatedAsync();
        await Warehouse.Upgrade(db);
        await Checks.Run(db);
        return;
    }
    if (args is ["--import", var directory])
    {
        await db.Database.EnsureCreatedAsync();
        await Warehouse.Upgrade(db);
        await Operations.Import(db, directory);
        Console.WriteLine("Verified import complete. Source unchanged.");
        return;
    }
    if (args.Length != 0 || !await db.Archive.AnyAsync()) throw new InvalidOperationException("Import a closed 5.3 snapshot first.");
}
var token = Environment.GetEnvironmentVariable("INVENTORY_TOKEN");
if (string.IsNullOrWhiteSpace(token) || token.Length < 32) throw new InvalidOperationException("Set INVENTORY_TOKEN (32+ random characters).");
using (var scope = app.Services.CreateScope()) { var store = scope.ServiceProvider.GetRequiredService<Inventory>(); await Warehouse.Upgrade(store); await Catalog.Initialize(store); }
Routes.Configure(app, token);
Catalog.Map(app);
app.Run("http://127.0.0.1:5179");

static class Routes
{
public static void Configure(WebApplication app, string token)
{
app.Use(async (context, next) =>
{
    if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString()), Encoding.UTF8.GetBytes("Bearer " + token)))
    {
        context.Response.StatusCode = 401;
        return;
    }
    await next();
});
app.MapGet("/orders", (Inventory db) => db.Lines.AsNoTracking().OrderBy(l => l.Number).ThenBy(l => l.OrderId).ThenBy(l => l.Position).ThenBy(l => l.Id).ToListAsync());
app.MapGet("/movements", (Inventory db) => db.Movements.AsNoTracking().ToListAsync());
app.MapPost("/receipts/all", async (Receipt[] items, Inventory db) =>
{
    var result = await Operations.ReceiveAll(db, items);
    return Results.Json(new { result }, statusCode: result switch { "invalid" => 400, "conflict" => 409, _ => 200 });
});
app.MapPost("/receipts", async (Receipt input, Inventory db) =>
{
    var result = await Operations.Receive(db, input);
    return Results.Json(new { result }, statusCode: result switch { "invalid" => 400, "conflict" => 409, _ => 200 });
});
}
}

record Receipt(Guid RequestId, Guid OrderId, Guid LineId, decimal Quantity, decimal ExpectedReceived);
class Inventory(DbContextOptions<Inventory> options) : DbContext(options)
{
    public DbSet<SourceFile> Archive => Set<SourceFile>();
    public DbSet<OrderRow> Lines => Set<OrderRow>();
    public DbSet<Movement> Movements => Set<Movement>();
    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("inventory_v6");
        builder.Entity<OrderRow>().ToTable("Lines", t => t.HasCheckConstraint("valid_qty", "\"Received\" >= 0 AND \"Received\" <= \"Ordered\""));
        builder.Entity<Movement>().HasOne<OrderRow>().WithMany().HasForeignKey(x => x.LineId);
    }
}
class SourceFile
{
    public required string Id { get; set; }
    public required byte[] Content { get; set; }
}
class OrderRow
{
    public int Position { get; set; }
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid MaterialId { get; set; }
    public required string Number { get; set; }
    public required string Supplier { get; set; }
    public required string Material { get; set; }
    public required string Shade { get; set; }
    public required string Unit { get; set; }
    public decimal Ordered { get; set; }
    public decimal Received { get; set; }
    public decimal Price { get; set; }
    public decimal Remaining => Ordered - Received;
}
class Movement
{
    public string? Details { get; set; }
    public Guid Id { get; set; }
    public Guid? LineId { get; set; }
    public decimal? ExpectedReceived { get; set; }
    public required string Material { get; set; }
    public required string Shade { get; set; }
    public required string Unit { get; set; }
    public decimal Delta { get; set; }
    public decimal Value { get; set; }
    public required string Date { get; set; }
}
static class Operations
{
    public static async Task<string> Receive(Inventory db, Receipt r)
    {
        if (r.Quantity <= 0 || r.ExpectedReceived < 0 || r.RequestId == Guid.Empty) return "invalid";
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE inventory_v6.\"Movements\" IN SHARE ROW EXCLUSIVE MODE");
        var result = await PostLine(db, r);
        if (result == "posted") await tx.CommitAsync();
        return result;
    }

    public static async Task<string> ReceiveAll(Inventory db, Receipt[] items)
    {
        if (items.Length == 0 || items.Any(r => r == null || r.Quantity <= 0 || r.RequestId == Guid.Empty) ||
            items.Select(r => r.OrderId).Distinct().Count() != 1 || items.Select(r => r.LineId).Distinct().Count() != items.Length ||
            items.Select(r => r.RequestId).Distinct().Count() != items.Length) return "invalid";
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE inventory_v6.\"Movements\" IN SHARE ROW EXCLUSIVE MODE");
        var id = items[0].OrderId;
        var open = await db.Lines.AsNoTracking().Where(l => l.OrderId == id && l.Received < l.Ordered).ToDictionaryAsync(l => l.Id);
        if (open.Count != items.Length || items.Any(r => !open.TryGetValue(r.LineId, out var line) ||
            line.Received != r.ExpectedReceived || line.Remaining != r.Quantity)) return "conflict";
        foreach (var item in items)
            if (await PostLine(db, item) != "posted") return "conflict";
        await tx.CommitAsync();
        return "posted";
    }

    private static async Task<string> PostLine(Inventory db, Receipt r)
    {
        var line = await db.Lines.AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.LineId && x.OrderId == r.OrderId);
        if (line == null) return "invalid";
        var prior = await db.Movements.AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.RequestId);
        if (prior != null) return prior.LineId == line.Id && prior.Delta == r.Quantity && prior.ExpectedReceived == r.ExpectedReceived ? "duplicate" : "conflict";
        if (line.Received != r.ExpectedReceived || r.Quantity > line.Remaining) return "conflict";
        var changed = await db.Lines.Where(x => x.Id == line.Id && x.Received == r.ExpectedReceived)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Received, x => x.Received + r.Quantity));
        if (changed != 1) return "conflict";
        db.Movements.Add(new Movement { Id = r.RequestId, LineId = line.Id, ExpectedReceived = line.Received,
            Material = line.Material, Shade = line.Shade, Unit = line.Unit, Delta = r.Quantity,
            Value = line.Price * r.Quantity, Date = DateTimeOffset.UtcNow.ToString("O") });
        await db.SaveChangesAsync();
        return "posted";
    }
    public const string StockFile = "stomatoloske_nabavke.json";
    public const string OrdersFile = "narudzbine.json";

    public static async Task Import(Inventory db, string directory, string[]? confirmedAbsent = null)
    {
        var files = new[] { StockFile, OrdersFile, "katalog.json", "kategorije.json", "nijanse.json", "dobavljaci.json", "cene_matrica.json" };
        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.Archive.AnyAsync() || await db.Lines.AnyAsync() || await db.Movements.AnyAsync()) throw new InvalidOperationException("Destination is not empty.");
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var archive = new Dictionary<string,byte[]>();
        var orders = new HashSet<Guid>();
        foreach (var file in files)
        {
            var path = Path.Combine(directory, file);
            byte[] bytes;
            try { bytes = await File.ReadAllBytesAsync(path); }
            catch (FileNotFoundException) when ((file != StockFile && file != OrdersFile) || confirmedAbsent?.Contains(file) == true)
            {
                continue;
            }
            archive.Add(file, bytes);
            db.Archive.Add(new SourceFile { Id = file, Content = bytes });
            using var json = JsonDocument.Parse(new MemoryStream(bytes, bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()) ? 3 : 0, bytes.Length - (bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()) ? 3 : 0)));
            var root = json.RootElement;
            if (root.ValueKind != (file == files[6] ? JsonValueKind.Object : JsonValueKind.Array)) throw new InvalidDataException(file);
            if (file == files[0]) foreach (var item in root.EnumerateArray())
            {
                var x = item.Deserialize<StockTransaction>(options)!;
                if (item.GetProperty("id").GetGuid() == Guid.Empty || !Enum.IsDefined(x.Tip) || !item.TryGetProperty("tip", out _) || !item.TryGetProperty("kolicina", out _)) throw new InvalidDataException(file);
                db.Movements.Add(new Movement { Details = JsonSerializer.Serialize(x), Id = x.Id, Material = x.Materijal, Shade = x.Nijansa, Unit = x.Jedinica, Delta = x.EfekatNaStanje, Value = x.Cena, Date = x.Datum });
            }
            if (file == files[1]) foreach (var item in root.EnumerateArray())
            {
                var order = item.Deserialize<PurchaseOrder>(options)!;
                if (!orders.Add(item.GetProperty("id").GetGuid()) || order.Id == Guid.Empty) throw new InvalidDataException(file);
                var i = 0;
                foreach (var line in order.Lines)
                {
                    var raw = item.GetProperty("lines")[i++];
                    if (raw.GetProperty("id").GetGuid() == Guid.Empty || raw.GetProperty("orderedQty").GetDecimal() != line.OrderedQty || raw.GetProperty("receivedQty").GetDecimal() != line.ReceivedQty) throw new InvalidDataException(file);
                    db.Lines.Add(new OrderRow { Position = i, Id = line.Id, OrderId = order.Id, MaterialId = line.MaterialId, Number = order.OrderNumber, Supplier = order.SupplierName, Material = line.MaterialName, Shade = line.Shade, Unit = line.Unit, Ordered = line.OrderedQty, Received = line.ReceivedQty, Price = line.UnitPrice });
                }
            }
        }
        await db.SaveChangesAsync();
        if (archive.Count == 0) throw new InvalidDataException("Nema prepoznatih podataka verzije 5.3.");
        var expectedLines = db.Lines.Local.OrderBy(x => x.Id).ToArray();
        var expectedMoves = db.Movements.Local.OrderBy(x => x.Id).ToArray();
        db.ChangeTracker.Clear();
        var readLines = (await db.Lines.AsNoTracking().ToListAsync()).OrderBy(x => x.Id).ToArray();
        var readMoves = (await db.Movements.AsNoTracking().ToListAsync()).OrderBy(x => x.Id).ToArray();
        if (archive.Count != await db.Archive.CountAsync() ||
            !expectedLines.Select(x => (x.Id,x.Material,x.Shade,x.Ordered,x.Received,x.Price,x.Position)).SequenceEqual(readLines.Select(x => (x.Id,x.Material,x.Shade,x.Ordered,x.Received,x.Price,x.Position))) ||
            !expectedMoves.Select(x => (x.Id,x.Material,x.Shade,x.Delta,x.Value)).SequenceEqual(readMoves.Select(x => (x.Id,x.Material,x.Shade,x.Delta,x.Value)))) throw new InvalidDataException("Neuspešna provera prenosa.");
        foreach (var copy in await db.Archive.AsNoTracking().ToListAsync())
            {
            var source = await File.ReadAllBytesAsync(Path.Combine(directory, copy.Id));
            if (!archive[copy.Id].SequenceEqual(copy.Content) || !copy.Content.SequenceEqual(source)) throw new InvalidDataException(copy.Id);
        }
        await tx.CommitAsync();
    }
}
static class Checks
{
    public static async Task Run(Inventory db)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var line = new PurchaseOrderLine { MaterialName = "Test", OrderedQty = 10, UnitPrice = 12.5m };
            var order = new PurchaseOrder { Lines = { line } };
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            File.WriteAllText(Path.Combine(dir.FullName, "narudzbine.json"), JsonSerializer.Serialize(new[] { order }, options), Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir.FullName, "stomatoloske_nabavke.json"), JsonSerializer.Serialize(new[] { new StockTransaction { Tip = TransactionType.Ulaz, Materijal = "Test", Kolicina = 2 } }, options));
            var seedGroup = new MaterialGroup { Name = "Тест" };
            var seedItem = new MaterialItem { Name = "Проба", GroupId = seedGroup.Id, IsActive = false, CoverageDays = 22 };
            var seedSupplier = new SupplierColumn { Name = "Đorđe", Address = "Žuta 4", BankAccount = "001", RegistrationNumber = "0002", Website = "example.org", ContactPerson = "Ана" };
            File.WriteAllText(Path.Combine(dir.FullName, "kategorije.json"), JsonSerializer.Serialize(new[] { seedGroup }, options), Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir.FullName, "katalog.json"), JsonSerializer.Serialize(new[] { seedItem }, options), Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir.FullName, "dobavljaci.json"), JsonSerializer.Serialize(new[] { seedSupplier }, options), Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir.FullName, "nijanse.json"), JsonSerializer.Serialize(new[] { new Shade { Name = "A3" } }, options), Encoding.UTF8);
            await Operations.Import(db, dir.FullName);
            await Catalog.Initialize(db);
            var migrated = await Catalog.Read(db);
            if (migrated.Groups.Single().Id != seedGroup.Id || migrated.Materials.Single().Id != seedItem.Id ||
                migrated.Materials.Single() is not { IsActive: false, CoverageDays: 22, Name: "Проба" } ||
                migrated.Suppliers.Single() is not { Address: "Žuta 4", BankAccount: "001", RegistrationNumber: "0002", Website: "example.org", ContactPerson: "Ана" } ||
                migrated.Shades.Single().Name != "A3") throw new Exception("Catalog migration mismatch");
            Console.WriteLine("Nonempty 5.3 catalog archive migration passed.");
            var r = new Receipt(Guid.NewGuid(), order.Id, line.Id, 6, 0);
            if (await Operations.Receive(db, r) != "posted" || await Operations.Receive(db, r) != "duplicate" ||
                await Operations.Receive(db, r with { RequestId = Guid.NewGuid() }) != "conflict" ||
                await Operations.Receive(db, r with { RequestId = Guid.NewGuid(), ExpectedReceived = 6, Quantity = 5 }) != "conflict") throw new Exception("Receipt validation");
            var rest = r with { RequestId = Guid.NewGuid(), ExpectedReceived = 6, Quantity = 4 };
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE inventory_v6.\"Movements\" ADD CONSTRAINT simulated_failure CHECK (\"Delta\" <> 4)");
            try { await Operations.Receive(db, rest); throw new Exception("Failure expected"); }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { ConstraintName: "simulated_failure" }) { db.ChangeTracker.Clear(); }
            if ((await db.Lines.AsNoTracking().SingleAsync()).Remaining != 4 || await db.Movements.SumAsync(x => x.Delta) != 8) throw new Exception("Rollback");
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE inventory_v6.\"Movements\" DROP CONSTRAINT simulated_failure");
            if (await Operations.Receive(db, rest) != "posted" || await db.Movements.SumAsync(x => x.Delta) != 12 || (await db.Lines.AsNoTracking().SingleAsync()).Remaining != 0) throw new Exception("Balance");
            Console.WriteLine("Import, retry, stale state, overdelivery, rollback and completion passed.");
        }
        finally { dir.Delete(true); }
    }
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static class Demo
{
    public static async Task Run(bool checkOnly, string? home = null, string? source = null, int pass = 0, bool backupOnly = false)
    {
        var bin = new[] { "18", "17", "16" }.Select(v => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PostgreSQL", v, "bin"))
            .Append(@"D:\PostgreSQL\bin")
            .FirstOrDefault(p => new[] { "initdb.exe", "pg_ctl.exe", "postgres.exe" }
                .All(tool => File.Exists(Path.Combine(p, tool))))
            ?? throw new InvalidOperationException(@"Nedostaju PostgreSQL alati (initdb.exe, pg_ctl.exe, postgres.exe). Proverite Program Files\PostgreSQL ili D:\PostgreSQL\bin.");
        var persistent = home != null;
        var root = home ?? Directory.CreateTempSubdirectory("DentalInventory-Demo-").FullName;
        if (backupOnly && (!persistent || !Directory.Exists(root)
            || !File.Exists(Path.Combine(root, "import.ok"))
            || !File.Exists(Path.Combine(root, "cluster", "PG_VERSION"))
            || !Directory.Exists(Path.Combine(root, "backup"))))
            throw new InvalidOperationException("Nema kompletne postojeće DentalInventory 6.0 baze za kopiranje.");
        Directory.CreateDirectory(root);
        if (backupOnly && (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Preusmereni folder probne baze nije dozvoljen.");
        using var lease = persistent ? File.Open(Path.Combine(root, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None) : null;
        var cluster = Path.Combine(root, "cluster");
        var key = Path.Combine(root, "key.txt");
        var existing = Directory.Exists(cluster);
        if (backupOnly && (!existing || (File.GetAttributes(cluster) & FileAttributes.ReparsePoint) != 0
            || !File.Exists(Path.Combine(root, "local.key"))))
            throw new InvalidOperationException("Kopiranje zahteva postojeći klaster i njegov originalni ključ.");
        if (backupOnly && new[] { "pg_dump.exe", "pg_restore.exe" }.Any(tool => !File.Exists(Path.Combine(bin, tool))))
            throw new InvalidOperationException("Nedostaju PostgreSQL alati za proverenu kopiju (pg_dump i pg_restore).");
        var password = persistent ? LocalStore.Password(root, existing) : Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = persistent ? 5434 : ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        if (port == 5433) throw new InvalidOperationException("Port 5433 je rezervisan za DentalEMR. Ponovo pokrenite DEMO.");
        async Task RunTool(string name, params string[] parameters)
        {
            var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(bin, name + ".exe")) { UseShellExecute = false, WorkingDirectory = root };
            foreach (var p in parameters) start.ArgumentList.Add(p);
            using var process = System.Diagnostics.Process.Start(start)!;
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException(name + " nije uspeo.");
        }
        var running = false;
        try
        {
            var user = persistent ? "dentalinventory_user" : "demo_user";
            if (!existing)
            {
            await File.WriteAllTextAsync(key, password);
            await RunTool("initdb", "-D", cluster, "-U", user, "-A", "scram-sha-256", "--pwfile", key, "--encoding=UTF8", "--locale=C");
            File.Delete(key);
            }
            await RunTool("pg_ctl", "-D", cluster, "-l", Path.Combine(root, "postgres.log"), "-o", $"-p {port} -h 127.0.0.1", "-w", "start");
            running = true;
            if (backupOnly)
            {
                await PreviewBackupRunner.RunAsync(root, cluster, bin, user, password, verifyRestore: pass == 4);
                return;
            }
            var order = new PurchaseOrder { OrderNumber = "DEMO-01", SupplierName = "Probni dobavljač", Lines = {
                new PurchaseOrderLine { MaterialName = "Rukavice M", OrderedQty = 10, Unit = "kutija", UnitPrice = 600 },
                new PurchaseOrderLine { MaterialName = "Kompozit", Shade = "A2", OrderedQty = 5, UnitPrice = 2500 } } };
            if (!persistent)
            {
            await File.WriteAllTextAsync(Path.Combine(root, "narudzbine.json"), JsonSerializer.Serialize(new[] { order }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            await File.WriteAllTextAsync(Path.Combine(root, "stomatoloske_nabavke.json"), "[]");
            }
            var cs = $"Host=127.0.0.1;Port={port};Database=postgres;Username={user};Password={password};Pooling=false";
            if (persistent)
            {
                await using var admin = new Npgsql.NpgsqlConnection(cs);
                await admin.OpenAsync();
                await using var probe = new Npgsql.NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname='dentalinventory'", admin);
                if (await probe.ExecuteScalarAsync() == null)
                {
                    if (File.Exists(Path.Combine(root, "import.ok"))) throw new InvalidDataException("Nedostaje baza.");
                    await using var create = new Npgsql.NpgsqlCommand("CREATE DATABASE dentalinventory", admin);
                    await create.ExecuteNonQueryAsync();
                }
                cs = new Npgsql.NpgsqlConnectionStringBuilder(cs) { Database = "dentalinventory" }.ConnectionString;
            }
            await using (var db = new Inventory(new DbContextOptionsBuilder<Inventory>().UseNpgsql(cs).Options))
            {
                await db.Database.EnsureCreatedAsync();
        await Warehouse.Upgrade(db);
                if (!persistent) await Operations.Import(db, root);
                else
                {
                    var marker = Path.Combine(root, "import.ok");
                    if (!await db.Archive.AnyAsync())
                    {
                        if (File.Exists(marker)) throw new InvalidDataException("Prazna baza nakon prenosa.");
                        var snapshot = LocalStore.Snapshot(source!, root);
                        var present = Directory.GetFiles(snapshot).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        var absent = new[] { Operations.StockFile, Operations.OrdersFile }.Where(f => !present.Contains(f)).ToArray();
                        if (absent.Length > 0 && pass == 0)
                        {
                            Console.WriteLine("U kopiji 5.3 nedostaju sledece evidencije:");
                            foreach (var file in absent)
                                Console.WriteLine((file == Operations.StockFile ? "- Prijem i trosenje: " : "- Narudzbine: ") + file);
                            Console.WriteLine("Ako ocekujete ove podatke, pritisnite Enter za prekid i proverite izvor.");
                            Console.WriteLine("Nedostajuce evidencije ostace prazne. Kasnije izmene u 5.3 se ne prenose automatski.");
                            Console.Write("Za probu sa praznim evidencijama upisite DA i pritisnite Enter: ");
                            if (!string.Equals(Console.ReadLine()?.Trim(), "DA", StringComparison.OrdinalIgnoreCase))
                            {
                                Console.WriteLine("Prenos je otkazan. Mozete pokusati ponovo.");
                                return;
                            }
                        }
                        await Operations.Import(db, snapshot, absent);
                    }
                    if (!File.Exists(marker) && !await db.Archive.AnyAsync(x => x.Id == Operations.StockFile)) Console.WriteLine("Upozorenje: istorija prometa iz 5.3 nije bila u kopiji.");
                    if (!File.Exists(marker) && !await db.Archive.AnyAsync(x => x.Id == Operations.OrdersFile)) Console.WriteLine("Kopija 5.3 ne sadrzi fajl narudzbina.");
                    if (pass == 3 && (await db.Archive.CountAsync() != 5 || await db.Movements.AnyAsync())) throw new Exception("Unexpected preview archive");
                    if (!File.Exists(marker)) File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));
                    await Catalog.Initialize(db);
                    Console.WriteLine($"Stavke: {await db.Lines.CountAsync()}, promene: {await db.Movements.CountAsync()}, JSON: {await db.Archive.CountAsync()}");
                }
            }
            var server = WebApplication.CreateBuilder(Array.Empty<string>());
            server.Services.AddDbContext<Inventory>(o => o.UseNpgsql(cs));
            await using var host = server.Build();
            Routes.Configure(host, token);
            if (persistent) Catalog.Map(host);
            host.Urls.Add("http://127.0.0.1:5179");
            await host.StartAsync();
            try
            {
                using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5179/") };
                if ((await http.GetAsync("orders")).StatusCode != System.Net.HttpStatusCode.Unauthorized) throw new Exception("Authorization");
                http.DefaultRequestHeaders.Authorization = new("Bearer", token);
                var lines = await http.GetFromJsonAsync<OrderRow[]>("orders");
                if (pass > 0) { await Catalog.Check(http, pass); await Purchasing.Check(http, pass); }
                if (pass == 2)
                {
                    var check = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "desktop", "DentalInventory.WPF.exe"), "--catalog-check")
                    {
                        UseShellExecute = false, RedirectStandardError = true
                    };
                    check.Environment["INVENTORY_TOKEN"] = token;
                    using var process = System.Diagnostics.Process.Start(check)!;
                    var stderr = process.StandardError.ReadToEndAsync();
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                    try { await process.WaitForExitAsync(timeout.Token); }
                    catch (OperationCanceledException) { process.Kill(true); throw; }
                    if (process.ExitCode != 0) throw new Exception("WPF catalog startup failed: " + await stderr);
                    Console.WriteLine("Original WPF catalog loaded PostgreSQL records after restart.");
                }
                if (pass == 3)
                {
                    if (lines?.Length != 0) throw new Exception("Unexpected orders");
                    Console.WriteLine("Five-file preview without stock or orders passed.");
                    return;
                }
                if (pass > 0)
                {
                    if (lines?.Length != 2 || lines[0].Material != "Рукавице" || lines[1].Material != "Četkice" || lines[0].Supplier != "Đorđe" || lines[0].Received != (pass == 1 ? 0 : 6)) throw new Exception("Restart mismatch");
                    if (pass == 1) (await http.PostAsJsonAsync("receipts", new Receipt(Guid.NewGuid(), lines[0].OrderId, lines[0].Id, 6, 0))).EnsureSuccessStatusCode();
                    else if ((await http.GetFromJsonAsync<Movement[]>("movements"))?.Single(m => m.LineId == lines[0].Id).Delta != 6) throw new Exception("Lost receipt");
                    return;
                }
                if (!persistent && lines?.Length != 2) throw new Exception("Demo import");
                if (checkOnly)
                {
                    var request = new Receipt(Guid.NewGuid(), order.Id, order.Lines[0].Id, 6, 0);
                    (await http.PostAsJsonAsync("receipts", request)).EnsureSuccessStatusCode();
                    (await http.PostAsJsonAsync("receipts", request)).EnsureSuccessStatusCode();
                    if ((await http.GetFromJsonAsync<Movement[]>("movements"))?.Single().Delta != 6) throw new Exception("Duplicate receipt");
                    Console.WriteLine("Demo HTTP check passed.");
                    return;
                }
                var ui = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "desktop", "DentalInventory.WPF.exe"), "--server-receipts") { UseShellExecute = false };
                ui.Environment["INVENTORY_CATALOG"] = persistent ? "1" : "0";
                ui.Environment["INVENTORY_TOKEN"] = token;
                using var window = System.Diagnostics.Process.Start(ui)!;
                await window.WaitForExitAsync();
            }
            finally { await host.StopAsync(); }
        }
        finally
        {
            if (!backupOnly && File.Exists(key)) File.Delete(key);
            if (running) await RunTool("pg_ctl", "-D", cluster, "-m", "fast", "-w", "stop");
            if (!persistent && !File.Exists(Path.Combine(cluster, "postmaster.pid"))) Directory.Delete(root, true);
        }
    }
}
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static class LocalStore
{
    public static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string Home => Path.Combine(Profile, "DentalInventory6-Preview");
    public static string Source => Path.Combine(Profile, "DentalInventory");

    public static string Password(string root, bool existing)
    {
        var file = Path.Combine(root, "local.key");
        const string name = "DentalInventory6-Preview-v1";
        if (existing && (!CngKey.Exists(name) || !File.Exists(file)))
            throw new InvalidOperationException("Nedostaje ključ postojeće baze. Otvorite originalni Windows nalog.");
        using var key = CngKey.Exists(name) ? CngKey.Open(name) : CngKey.Create(CngAlgorithm.Rsa, name);
        using var rsa = new RSACng(key);
        if (File.Exists(file)) return Convert.ToHexString(rsa.Decrypt(File.ReadAllBytes(file), RSAEncryptionPadding.OaepSHA256));
        var bytes = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(file, rsa.Encrypt(bytes, RSAEncryptionPadding.OaepSHA256));
        return Convert.ToHexString(bytes);
    }

    public static string Snapshot(string source, string home)
    {
        var data = Path.Combine(source, "data");
        if (!Directory.Exists(data) || !Directory.EnumerateFiles(data, "*.json").Any())
            throw new InvalidDataException("Nema podataka 5.3 u " + data);
        var destination = Path.Combine(home, "backup", Guid.NewGuid().ToString("N"));
        string[] ListFiles() => new[] { data, Path.Combine(source, "racuni") }
            .Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            .Order(StringComparer.Ordinal).ToArray();
        var files = ListFiles();
        var hashes = new Dictionary<string,string>();
        static string Hash(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        foreach (var file in files)
        {
            if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) throw new IOException("Proverite privremeni fajl " + file);
            var relative = Path.GetRelativePath(source, file);
            var copy = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
            hashes.Add(relative, Hash(copy));
        }
        if (!files.SequenceEqual(ListFiles()) || hashes.Any(x => Hash(Path.Combine(source, x.Key)) != x.Value))
            throw new IOException("Podaci su promenjeni tokom kopiranja. Zatvorite 5.3 i pokušajte ponovo.");
        File.WriteAllText(Path.Combine(destination, "manifest.json"), JsonSerializer.Serialize(hashes));
        Console.WriteLine($"Proverena kopija ({files.Length} fajlova): {destination}");
        return Path.Combine(destination, "data");
    }

    public static async Task Check()
    {
        var test = Directory.CreateTempSubdirectory("InventoryRestart-").FullName;
        var source = Path.Combine(test, "source");
        var home = Path.Combine(test, "target");
        var data = Directory.CreateDirectory(Path.Combine(source, "data")).FullName;
        Directory.CreateDirectory(Path.Combine(source, "racuni"));
        File.WriteAllText(Path.Combine(source, "racuni", "račun.txt"), "Ж");
        var order = new PurchaseOrder { OrderNumber = "Проба", SupplierName = "Đorđe", Lines = {
            new PurchaseOrderLine { MaterialName = "Рукавице", OrderedQty = 10 },
            new PurchaseOrderLine { MaterialName = "Četkice", OrderedQty = 4 } } };
        File.WriteAllText(Path.Combine(data, "narudzbine.json"), JsonSerializer.Serialize(new[] { order }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        File.WriteAllText(Path.Combine(data, "stomatoloske_nabavke.json"), "[]");
        foreach (var file in new[] { "katalog", "kategorije", "dobavljaci", "nijanse" }) File.WriteAllText(Path.Combine(data, file + ".json"), "[]");
        File.WriteAllText(Path.Combine(data, "cene_matrica.json"), "{}", Encoding.UTF8); // Legacy 5.3 file with UTF-8 BOM
        var minimal = Path.Combine(test, "minimal");
        var minimalData = Directory.CreateDirectory(Path.Combine(minimal, "data")).FullName;
        foreach (var file in Directory.GetFiles(data))
        {
            var name = Path.GetFileName(file);
            if (name != Operations.StockFile && name != Operations.OrdersFile) File.Copy(file, Path.Combine(minimalData, name));
        }
        await Demo.Run(false, Path.Combine(test, "five"), minimal, 3);
        File.Copy(Path.Combine(data, Operations.OrdersFile), Path.Combine(minimalData, Operations.OrdersFile));
        await Demo.Run(false, Path.Combine(test, "six"), minimal, 1);
        await Demo.Run(false, Path.Combine(test, "six"), minimal, 2);
        if (File.Exists(Path.Combine(minimalData, Operations.StockFile))) throw new Exception("Source changed");
        Console.WriteLine("Missing stock file with existing orders and restart passed.");
        await Demo.Run(false, home, source, 1);
        await Demo.Run(false, home, source, 2);
        var backup = Directory.GetDirectories(Path.Combine(home, "backup")).Single();
        if (File.ReadAllText(Path.Combine(backup, "racuni", "račun.txt")) != "Ж" || File.ReadAllText(Path.Combine(data, "stomatoloske_nabavke.json")) != "[]") throw new Exception("Backup");
        Console.WriteLine("Persistent restart and original import backup verified.");
        await Demo.Run(false, home, source, pass: 4, backupOnly: true);
        var completed = Directory.GetDirectories(Path.Combine(home, VerifiedBackupStore.DirectoryName)).Single();
        var manifest = await VerifiedBackupStore.VerifyAsync(completed);
        if (!manifest.Files.Any(x => x.RelativePath.EndsWith("/racuni/račun.txt", StringComparison.Ordinal)))
            throw new Exception("Receipt missing from verified backup");
        if (File.ReadAllText(Path.Combine(backup, "racuni", "račun.txt")) != "Ж"
            || File.ReadAllText(Path.Combine(data, "stomatoloske_nabavke.json")) != "[]")
            throw new Exception("Backup modified the original");
        Console.WriteLine("Verified backup, test restore and original data preservation passed.");
        Directory.Delete(test, true);
    }
}

// The imported archive is immutable. A revision protects the four linked lists
// from stale writes while the preview uses one local editor at a time.
sealed record Catalog(Guid Revision, List<MaterialGroup> Groups, List<MaterialItem> Materials,
    List<SupplierColumn> Suppliers, List<Shade> Shades)
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static bool Valid<T>(List<T>? rows, Func<T, Guid> id, Func<T, string> name) =>
        rows != null && rows.All(x => x != null && id(x) != Guid.Empty && !string.IsNullOrWhiteSpace(name(x)))
        && rows.Select(id).Distinct().Count() == rows.Count;

    bool ValidRows() => Valid(Groups, x => x.Id, x => x.Name) && Valid(Materials, x => x.Id, x => x.Name)
        && Valid(Suppliers, x => x.Id, x => x.Name) && Valid(Shades, x => x.Id, x => x.Name);

    public static async Task Initialize(Inventory db)
    {
        await Purchasing.Initialize(db);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS inventory_v6.catalog (
                singleton boolean PRIMARY KEY CHECK (singleton),
                revision uuid NOT NULL, payload jsonb NOT NULL)
            """);
        if (!await db.Database.SqlQueryRaw<bool>("SELECT EXISTS (SELECT 1 FROM inventory_v6.catalog) AS \"Value\"").SingleAsync())
        {
            string[] files = ["kategorije.json", "katalog.json", "dobavljaci.json", "nijanse.json"];
            var source = await db.Archive.AsNoTracking().Where(x => files.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
            List<T> Load<T>(string file)
            {
                if (!source.TryGetValue(file, out var row)) return [];
                using var reader = new StreamReader(new MemoryStream(row.Content), new UTF8Encoding(false,true));
                using var document = JsonDocument.Parse(reader.ReadToEnd());
                foreach (var item in document.RootElement.EnumerateArray())
                    if (!item.TryGetProperty("id", out var key) || !key.TryGetGuid(out var id) || id == Guid.Empty)
                        throw new InvalidDataException(file + " — nedostaje ID");
                return document.RootElement.Deserialize<List<T>>(Json) ?? throw new InvalidDataException(file);
            }
            var seed = new Catalog(Guid.NewGuid(), Load<MaterialGroup>(files[0]), Load<MaterialItem>(files[1]),
                Load<SupplierColumn>(files[2]), Load<Shade>(files[3]));
            if (!seed.ValidRows()) throw new InvalidDataException("Proverite duplikate ID i prazne nazive u katalogu.");
            var payload = JsonSerializer.Serialize(seed, Json);
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO inventory_v6.catalog VALUES (true,{seed.Revision},CAST({payload} AS jsonb)) ON CONFLICT DO NOTHING");
        }
        await tx.CommitAsync();
    }

    internal static async Task<Catalog> Read(Inventory db)
    {
        var json = await db.Database.SqlQueryRaw<string>("SELECT payload::text AS \"Value\" FROM inventory_v6.catalog").SingleAsync();
        return JsonSerializer.Deserialize<Catalog>(json, Json) ?? throw new InvalidDataException();
    }

    public static void Map(WebApplication host)
    {
        host.MapGet("/matrix", Purchasing.Load);
        host.MapGet("/matrix/original", Purchasing.Original);
        host.MapPut("/matrix", Purchasing.Save);
        host.MapPost("/orders", Purchasing.Place);
        host.MapPost("/warehouse", Warehouse.Post);
        host.MapGet("/catalog", (Inventory db) => Read(db));
        host.MapPut("/catalog", Save);
    }

    static async Task<IResult> Save(Catalog next, Inventory db)
    {
        var old = await Read(db);
        if (old.Revision != next.Revision) return Results.Conflict();
        if (!next.ValidRows()) return Results.BadRequest();
        var groups = next.Groups.Select(x => x.Id).ToHashSet();
        var prior = old.Materials.ToDictionary(x => x.Id);
        if (prior.Keys.Except(next.Materials.Select(x => x.Id)).Any()) return Results.BadRequest();
        foreach (var item in next.Materials)
        {
            if (!groups.Contains(item.GroupId) && (!prior.TryGetValue(item.Id, out var previous) || previous.GroupId != item.GroupId || old.Groups.Any(x => x.Id == item.GroupId)))
                return Results.BadRequest();
        }
        var saved = next with { Revision = Guid.NewGuid() };
        var payload = JsonSerializer.Serialize(saved, Json);
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE inventory_v6.catalog SET revision={saved.Revision}, payload=CAST({payload} AS jsonb) WHERE revision={next.Revision}");
        return changed == 1 ? Results.Ok(saved) : Results.Conflict();
    }

    public static async Task Check(HttpClient http, int pass)
    {
        var state = (await http.GetFromJsonAsync<Catalog>("catalog"))!;
        if (pass == 1)
        {
            var group = new MaterialGroup { Name = "Група" };
            state.Groups.Add(group);
            state.Materials.Add(new MaterialItem { Name = "Četkice", GroupId = group.Id, MinStockLevel = 4 });
            state.Suppliers.Add(new SupplierColumn { Name = "Ђорђе", TaxNumber = "012345678", Notes = "Žuta" });
            state.Shades.Add(new Shade { Name = "A2" });
            using var response = await http.PutAsJsonAsync("catalog", state);
            response.EnsureSuccessStatusCode();
            if ((await http.PutAsJsonAsync("catalog", state)).StatusCode != System.Net.HttpStatusCode.Conflict) throw new Exception("Stale write");
            var updated = (await response.Content.ReadFromJsonAsync<Catalog>())!;
            var entry = new StockTransaction { Tip = TransactionType.Ulaz, Materijal = "Četkice", Kolicina = 10, Dobavljac = "Ђорђе" };
            (await http.PostAsJsonAsync("warehouse", entry)).EnsureSuccessStatusCode();
            (await http.PostAsJsonAsync("warehouse", entry)).EnsureSuccessStatusCode();
            var use = new StockTransaction { Tip = TransactionType.Izlaz, Materijal = "Četkice", Kolicina = 6, Napomena = "Проба" };
            var second = new StockTransaction { Tip = TransactionType.Izlaz, Materijal = "Četkice", Kolicina = 6, Napomena = "Проба" };
            var results = await Task.WhenAll(http.PostAsJsonAsync("warehouse", use), http.PostAsJsonAsync("warehouse", second));
            if (results.Count(x => x.IsSuccessStatusCode) != 1 || results.Count(x => x.StatusCode == System.Net.HttpStatusCode.Conflict) != 1) throw new Exception("Overdraw");
            updated.Materials.Single().IsActive = false;
            updated.Suppliers.Single().Phone = "011";
            (await http.PutAsJsonAsync("catalog", updated)).EnsureSuccessStatusCode();
        }
        if (pass == 2)
        {
            if (state.Materials.Single() is not { Name: "Četkice", IsActive: false, MinStockLevel: 4 } ||
                state.Groups.Single().Id != state.Materials.Single().GroupId || state.Shades.Single().Name != "A2" ||
                state.Suppliers.Single() is not { Name: "Ђорђе", TaxNumber: "012345678", Phone: "011", Notes: "Žuta" }) throw new Exception("Catalog restart");
            var ledger = (await http.GetFromJsonAsync<Movement[]>("movements"))!.Where(x => x.Material == "Četkice" && x.Details != null).ToArray();
            if (ledger.Length != 2 || ledger.Sum(x => x.Delta) != 4 || JsonSerializer.Deserialize<StockTransaction>(ledger.Single(x => x.Delta < 0).Details!)!.Napomena != "Проба") throw new Exception("Warehouse restart");
            state.Groups.Clear();
            if ((await http.PutAsJsonAsync("catalog", state)).StatusCode != System.Net.HttpStatusCode.BadRequest) throw new Exception("Group protection");
            Console.WriteLine("Catalog restart, Cyrillic, supplier details, deactivation and group protection passed.");
        }
    }
}

static class Warehouse
{
    internal static Task Upgrade(Inventory db) => db.Database.ExecuteSqlRawAsync(
        "ALTER TABLE inventory_v6.\"Movements\" ADD COLUMN IF NOT EXISTS \"Details\" text");

    internal static async Task<IResult> Post(StockTransaction input, Inventory db)
    {
        if (input.Id == Guid.Empty || input.Kolicina <= 0 || input.Cena < 0 ||
            input.Tip is not (TransactionType.Ulaz or TransactionType.Izlaz)) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE inventory_v6.\"Movements\" IN SHARE ROW EXCLUSIVE MODE");
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE inventory_v6.catalog IN SHARE MODE");
        var details = JsonSerializer.Serialize(input);
        var prior = await db.Movements.AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.Id);
        if (prior != null) return prior.Details == details ? Results.Ok(prior) : Results.Conflict();
        var catalog = await Catalog.Read(db);
        if (catalog.Materials.Count(m => m.IsActive && m.Name == input.Materijal && (m.Shade ?? "") == input.Nijansa && m.Unit == input.Jedinica) != 1)
            return Results.BadRequest();
        if (input.Tip == TransactionType.Izlaz)
        {
            var available = await db.Movements.Where(m => m.Material == input.Materijal && m.Shade == input.Nijansa && m.Unit == input.Jedinica).SumAsync(m => m.Delta);
            if (input.Kolicina > available) return Results.Conflict();
        }
        else if (!catalog.Suppliers.Any(s => s.Name == input.Dobavljac)) return Results.BadRequest();
        var row = new Movement { Id = input.Id, Material = input.Materijal, Shade = input.Nijansa, Unit = input.Jedinica,
            Date = input.Datum, Delta = input.EfekatNaStanje, Value = input.Cena, Details = details };
        db.Movements.Add(row);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Results.Ok(row);
    }
}

sealed record MatrixState(Guid Revision, List<PriceMatrixRow> Rows, List<SupplierColumn> Suppliers);
static class Purchasing
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static async Task Initialize(Inventory db)
    {
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS inventory_v6.matrix (singleton boolean PRIMARY KEY CHECK(singleton), revision uuid NOT NULL, payload jsonb NOT NULL)");
        if (await db.Database.SqlQueryRaw<bool>("SELECT EXISTS(SELECT 1 FROM inventory_v6.matrix) AS \"Value\"").SingleAsync()) return;
        var seed = await ReadArchive(db);
        var state = new MatrixState(Guid.NewGuid(), seed?.Rows ?? [], seed?.Suppliers ?? []);
        var payload = JsonSerializer.Serialize(state, Json);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO inventory_v6.matrix VALUES(true,{state.Revision},CAST({payload} AS jsonb)) ON CONFLICT DO NOTHING");
    }
    private static async Task<MatrixState?> ReadArchive(Inventory db)
    {
        var file = await db.Archive.AsNoTracking().SingleOrDefaultAsync(x => x.Id == "cene_matrica.json");
        // Skip only the optional UTF-8 signature, preserving the archived bytes.
        var offset = file != null && file.Content.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        var seed = file == null ? null : JsonSerializer.Deserialize<Dictionary<string, MatrixState>>(file.Content.AsSpan(offset), Json)?.GetValueOrDefault("11111111-1111-1111-1111-111111111111");
        return seed;
    }

    public static async Task<IResult> Original(Inventory db)
    {
        var original = await ReadArchive(db);
        return Results.Ok(original?.Rows ?? new List<PriceMatrixRow>());
    }

    public static async Task<MatrixState> Load(Inventory db) => JsonSerializer.Deserialize<MatrixState>(
        await db.Database.SqlQueryRaw<string>("SELECT payload::text AS \"Value\" FROM inventory_v6.matrix").SingleAsync(), Json)!;
    public static async Task<IResult> Save(MatrixState input, Inventory db)
    {
        if (input.Rows == null || input.Suppliers == null || input.Rows.Any(r => r.Offers == null || r.Offers.Any(c => c.Key != c.Value.SupplierId))) return Results.BadRequest();
        var state = input with { Revision = Guid.NewGuid() };
        var json = JsonSerializer.Serialize(state, Json);
        var count = await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE inventory_v6.matrix SET revision={state.Revision}, payload=CAST({json} AS jsonb) WHERE revision={input.Revision}");
        return count == 1 ? Results.Ok(state.Revision) : Results.Conflict();
    }
    public static async Task<IResult> Place(PurchaseOrder[] orders, Inventory db)
    {
        if (orders.Length == 0 || orders.Any(o => o.Id == Guid.Empty || string.IsNullOrWhiteSpace(o.OrderNumber) || o.Lines == null || o.Lines.Count == 0)
            || orders.Select(o => o.Id).Distinct().Count() != orders.Length || orders.Select(o => o.OrderNumber).Distinct().Count() != orders.Length) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE inventory_v6.\"Lines\" IN SHARE ROW EXCLUSIVE MODE");
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE inventory_v6.catalog IN SHARE MODE");
        var catalog = await Catalog.Read(db);
        var ids = new HashSet<Guid>();
        foreach (var order in orders)
        {
            if (!catalog.Suppliers.Any(s => s.Name == order.SupplierName)) return Results.BadRequest();
            if (await db.Lines.AnyAsync(x => x.OrderId == order.Id || x.Number == order.OrderNumber)) return Results.Conflict();
            int position = 0;
            foreach (var line in order.Lines)
            {
                var item = catalog.Materials.SingleOrDefault(m => m.Id == line.MaterialId && m.IsActive);
                if (item == null || item.Name != line.MaterialName || item.Unit != line.Unit || line.Id == Guid.Empty || !ids.Add(line.Id) ||
                    line.OrderedQty <= 0 || line.ReceivedQty != 0 || line.UnitPrice < 0 || (!string.IsNullOrEmpty(item.Shade) && item.Shade != line.Shade)) return Results.BadRequest();
                if (await db.Lines.AnyAsync(x => x.Id == line.Id)) return Results.Conflict();
                db.Lines.Add(new OrderRow { Id = line.Id, OrderId = order.Id, Number = order.OrderNumber, Position = position++, Supplier = order.SupplierName,
                    MaterialId = item.Id, Material = item.Name, Shade = line.Shade ?? "", Unit = line.Unit, Ordered = line.OrderedQty, Price = line.UnitPrice });
            }
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Results.Ok();
    }
    public static async Task Check(HttpClient http, int pass)
    {
        var matrix = (await http.GetFromJsonAsync<MatrixState>("matrix"))!;
        if ((await http.GetFromJsonAsync<PriceMatrixRow[]>("matrix/original"))?.Length != 0)
            throw new Exception("Expected empty 5.3 price archive in test fixture");
        if (pass == 2)
        {
            if (matrix.Rows.Single().Offers.Values.Single() is not { Price: 35.5m, IsSelected: true }) throw new Exception("Matrix restart");
            return;
        }
        var supplier = new SupplierColumn { Name = "Test A" };
        var row = new PriceMatrixRow();
        row.Offers[supplier.Id] = new SupplierOfferCell { SupplierId = supplier.Id, RowId = row.Id, Price = 35.5m, IsSelected = true };
        matrix.Rows.Add(row);
        matrix.Suppliers.Add(supplier);
        (await http.PutAsJsonAsync("matrix", matrix)).EnsureSuccessStatusCode();
        if ((await http.PutAsJsonAsync("matrix", matrix)).StatusCode != System.Net.HttpStatusCode.Conflict) throw new Exception("Matrix stale write");
        if (pass != 3) return;
        var catalog = (await http.GetFromJsonAsync<Catalog>("catalog"))!;
        var group = new MaterialGroup { Name = "Test" };
        var item = new MaterialItem { Name = "Test", GroupId = group.Id };
        catalog.Groups.Add(group); catalog.Materials.Add(item);
        catalog.Suppliers.Add(supplier); catalog.Suppliers.Add(new SupplierColumn { Name = "Test B" });
        (await http.PutAsJsonAsync("catalog", catalog)).EnsureSuccessStatusCode();
        PurchaseOrder Order(string name) => new() { SupplierName = name, OrderNumber = name, Lines = [new PurchaseOrderLine { MaterialName = item.Name, MaterialId = item.Id, OrderedQty = 10, UnitPrice = 35.5m }] };
        var batch = new[] { Order("Test A"), Order("Test B") };
        batch[1].Lines[0].OrderedQty = 0;
        if ((await http.PostAsJsonAsync("orders", batch)).IsSuccessStatusCode || (await http.GetFromJsonAsync<OrderRow[]>("orders"))!.Length != 0) throw new Exception("Partial batch");
        batch[1].Lines[0].OrderedQty = 10;
        (await http.PostAsJsonAsync("orders", batch)).EnsureSuccessStatusCode();
        if ((await http.PostAsJsonAsync("orders", batch)).StatusCode != System.Net.HttpStatusCode.Conflict) throw new Exception("Duplicate order");
        foreach (var received in new[] { 0, 5 })
        {
            (await http.PostAsJsonAsync("receipts", new Receipt(Guid.NewGuid(), batch[0].Id, batch[0].Lines[0].Id, 5, received))).EnsureSuccessStatusCode();
            var orders = (await http.GetFromJsonAsync<OrderRow[]>("orders"))!;
            if (orders.Length != 2 || orders.Single(o => o.OrderId == batch[0].Id).Remaining != 5 - received || orders.Sum(o => o.Remaining) != 15 - received) throw new Exception("Outstanding quantity");
        }
        var multi = Order("Test B");
        multi.OrderNumber = "Multi";
        multi.Lines.Add(Order("Test B").Lines[0]);
        (await http.PostAsJsonAsync("orders", new[] { multi })).EnsureSuccessStatusCode();
        (await http.PostAsJsonAsync("receipts", new Receipt(Guid.NewGuid(), multi.Id, multi.Lines[0].Id, 6, 0))).EnsureSuccessStatusCode();
        var rest = new[] { new Receipt(Guid.NewGuid(), multi.Id, multi.Lines[0].Id, 4, 6), new Receipt(Guid.NewGuid(), multi.Id, multi.Lines[1].Id, 10, 0) };
        if ((await http.PostAsJsonAsync("receipts/all", rest.Take(1))).IsSuccessStatusCode) throw new Exception("Incomplete receipt accepted");
        (await http.PostAsJsonAsync("receipts/all", rest)).EnsureSuccessStatusCode();
        if ((await http.PostAsJsonAsync("receipts/all", rest)).IsSuccessStatusCode ||
            (await http.GetFromJsonAsync<OrderRow[]>("orders"))!.Where(l => l.OrderId == multi.Id).Sum(l => l.Received) != 20) throw new Exception("Receive all");
        Console.WriteLine("Atomic receipt of remaining 4 and 10 passed.");
        Console.WriteLine("Matrix revision, atomic orders, duplicate order and split receipt passed.");
    }
}
