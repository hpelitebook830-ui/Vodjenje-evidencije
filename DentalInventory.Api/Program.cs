using DentalInventory.Domain;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;

if (args is ["--demo"] or ["--demo-check"])
{
    await Demo.Run(args[0] == "--demo-check");
    return;
}
var connection = Environment.GetEnvironmentVariable("INVENTORY_DB") ?? throw new InvalidOperationException("Set INVENTORY_DB to a dedicated PostgreSQL database.");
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
        await Checks.Run(db);
        return;
    }
    if (args is ["--import", var directory])
    {
        await db.Database.EnsureCreatedAsync();
        await Operations.Import(db, directory);
        Console.WriteLine("Verified import complete. Source unchanged.");
        return;
    }
    if (args.Length != 0 || !await db.Archive.AnyAsync()) throw new InvalidOperationException("Import a closed 5.3 snapshot first.");
}
var token = Environment.GetEnvironmentVariable("INVENTORY_TOKEN");
if (string.IsNullOrWhiteSpace(token) || token.Length < 32) throw new InvalidOperationException("Set INVENTORY_TOKEN (32+ random characters).");
Routes.Configure(app, token);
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
app.MapGet("/orders", (Inventory db) => db.Lines.AsNoTracking().OrderBy(l => l.Number).ToListAsync());
app.MapGet("/movements", (Inventory db) => db.Movements.AsNoTracking().ToListAsync());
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
        await tx.CommitAsync();
        return "posted";
    }
    public static async Task Import(Inventory db, string directory)
    {
        var files = new[] { "stomatoloske_nabavke.json", "narudzbine.json", "katalog.json", "kategorije.json", "nijanse.json", "dobavljaci.json", "cene_matrica.json" };
        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.Archive.AnyAsync() || await db.Lines.AnyAsync() || await db.Movements.AnyAsync()) throw new InvalidOperationException("Destination is not empty.");
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var archive = new Dictionary<string,byte[]>();
        var orders = new HashSet<Guid>();
        foreach (var file in files)
        {
            var path = Path.Combine(directory, file);
            if (!File.Exists(path) && file != files[0] && file != files[1]) continue;
            var bytes = await File.ReadAllBytesAsync(path);
            archive.Add(file, bytes);
            db.Archive.Add(new SourceFile { Id = file, Content = bytes });
            using var json = JsonDocument.Parse(new MemoryStream(bytes, bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()) ? 3 : 0, bytes.Length - (bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()) ? 3 : 0)));
            var root = json.RootElement;
            if (root.ValueKind != (file == files[6] ? JsonValueKind.Object : JsonValueKind.Array)) throw new InvalidDataException(file);
            if (file == files[0]) foreach (var item in root.EnumerateArray())
            {
                var x = item.Deserialize<StockTransaction>(options)!;
                if (item.GetProperty("id").GetGuid() == Guid.Empty || !Enum.IsDefined(x.Tip) || !item.TryGetProperty("tip", out _) || !item.TryGetProperty("kolicina", out _)) throw new InvalidDataException(file);
                db.Movements.Add(new Movement { Id = x.Id, Material = x.Materijal, Shade = x.Nijansa, Unit = x.Jedinica, Delta = x.EfekatNaStanje, Value = x.Cena, Date = x.Datum });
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
                    db.Lines.Add(new OrderRow { Id = line.Id, OrderId = order.Id, MaterialId = line.MaterialId, Number = order.OrderNumber, Supplier = order.SupplierName, Material = line.MaterialName, Shade = line.Shade, Unit = line.Unit, Ordered = line.OrderedQty, Received = line.ReceivedQty, Price = line.UnitPrice });
                }
            }
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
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
            await Operations.Import(db, dir.FullName);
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

static class Demo
{
    public static async Task Run(bool checkOnly)
    {
        var bin = new[] { "18", "17", "16" }.Select(v => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PostgreSQL", v, "bin"))
            .Append(@"D:\PostgreSQL\bin")
            .FirstOrDefault(p => new[] { "initdb.exe", "pg_ctl.exe", "postgres.exe" }
                .All(tool => File.Exists(Path.Combine(p, tool))))
            ?? throw new InvalidOperationException(@"Nedostaju PostgreSQL alati (initdb.exe, pg_ctl.exe, postgres.exe). Proverite Program Files\PostgreSQL ili D:\PostgreSQL\bin.");
        var root = Directory.CreateTempSubdirectory("DentalInventory-Demo-").FullName;
        var cluster = Path.Combine(root, "cluster");
        var key = Path.Combine(root, "key.txt");
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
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
            await File.WriteAllTextAsync(key, password);
            await RunTool("initdb", "-D", cluster, "-U", "demo_user", "-A", "scram-sha-256", "--pwfile", key, "--encoding=UTF8", "--locale=C");
            File.Delete(key);
            await RunTool("pg_ctl", "-D", cluster, "-l", Path.Combine(root, "postgres.log"), "-o", $"-p {port} -h 127.0.0.1", "-w", "start");
            running = true;
            var order = new PurchaseOrder { OrderNumber = "DEMO-01", SupplierName = "Probni dobavljač", Lines = {
                new PurchaseOrderLine { MaterialName = "Rukavice M", OrderedQty = 10, Unit = "kutija", UnitPrice = 600 },
                new PurchaseOrderLine { MaterialName = "Kompozit", Shade = "A2", OrderedQty = 5, UnitPrice = 2500 } } };
            await File.WriteAllTextAsync(Path.Combine(root, "narudzbine.json"), JsonSerializer.Serialize(new[] { order }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            await File.WriteAllTextAsync(Path.Combine(root, "stomatoloske_nabavke.json"), "[]");
            var cs = $"Host=127.0.0.1;Port={port};Database=postgres;Username=demo_user;Password={password};Pooling=false";
            await using (var db = new Inventory(new DbContextOptionsBuilder<Inventory>().UseNpgsql(cs).Options))
            {
                await db.Database.EnsureCreatedAsync();
                await Operations.Import(db, root);
            }
            var server = WebApplication.CreateBuilder(Array.Empty<string>());
            server.Services.AddDbContext<Inventory>(o => o.UseNpgsql(cs));
            await using var host = server.Build();
            Routes.Configure(host, token);
            host.Urls.Add("http://127.0.0.1:5179");
            await host.StartAsync();
            try
            {
                using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5179/") };
                if ((await http.GetAsync("orders")).StatusCode != System.Net.HttpStatusCode.Unauthorized) throw new Exception("Authorization");
                http.DefaultRequestHeaders.Authorization = new("Bearer", token);
                var lines = await http.GetFromJsonAsync<OrderRow[]>("orders");
                if (lines?.Length != 2) throw new Exception("Demo import");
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
                ui.Environment["INVENTORY_TOKEN"] = token;
                using var window = System.Diagnostics.Process.Start(ui)!;
                await window.WaitForExitAsync();
            }
            finally { await host.StopAsync(); }
        }
        finally
        {
            if (File.Exists(key)) File.Delete(key);
            if (running) await RunTool("pg_ctl", "-D", cluster, "-m", "fast", "-w", "stop");
            if (!File.Exists(Path.Combine(cluster, "postmaster.pid"))) Directory.Delete(root, true);
        }
    }
}
