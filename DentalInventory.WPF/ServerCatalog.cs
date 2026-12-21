using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.WPF;

internal sealed class CatalogWriteException(string message, Exception? cause = null) : Exception(message, cause) { }

internal sealed class ServerCatalog : IMaterialCatalogService, ISupplierService, IShadeCatalogService
{
    private sealed record Snapshot(Guid Revision, List<MaterialGroup> Groups, List<MaterialItem> Materials,
        List<SupplierColumn> Suppliers, List<Shade> Shades);
    private readonly HttpClient client;
    private Snapshot saved;
    private bool writing;
    public bool Writing => writing;

    private ServerCatalog(HttpClient client, Snapshot initial) => (this.client, saved) = (client, initial);

    public static async Task<ServerCatalog> OpenAsync(HttpClient client) =>
        new(client, await client.GetFromJsonAsync<Snapshot>("catalog") ?? throw new InvalidDataException("Nema kataloga."));

    // Dialogs change their objects before saving. Keep the committed state separate.
    private static T Copy<T>(T input) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(input))!;

    private async Task SaveAsync(Action<Snapshot> change, CancellationToken ct)
    {
        if (writing) throw new CatalogWriteException("Sačekajte da se prethodno čuvanje završi.");
        writing = true;
        try
        {
            var next = Copy(saved);
            change(next);
            using var response = await client.PutAsJsonAsync("catalog", next, ct);
            if (response.StatusCode == HttpStatusCode.Conflict)
                throw new CatalogWriteException("Katalog je promenjen. Zatvorite katalog i ponovo ga otvorite.");
            if (response.StatusCode == HttpStatusCode.BadRequest)
                throw new CatalogWriteException("Proverite naziv i grupu. Grupa sa materijalima ne može se obrisati.");
            response.EnsureSuccessStatusCode();
            saved = await response.Content.ReadFromJsonAsync<Snapshot>(ct) ?? throw new InvalidDataException();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException)
        {
            throw new CatalogWriteException("Čuvanje nije potvrđeno. Ponovo otvorite katalog i proverite podatke pre novog unosa.", ex);
        }
        finally { writing = false; }
    }

    private static int Index<T>(List<T> list, Predicate<T> match)
    {
        var i = list.FindIndex(match);
        return i >= 0 ? i : throw new CatalogWriteException("Stavka nije pronađena. Ponovo otvorite katalog.");
    }

    private IEnumerable<MaterialItem> Materials()
    {
        var names = saved.Groups.ToDictionary(g => g.Id, g => g.Name);
        foreach (var item in Copy(saved.Materials))
        {
            item.GroupName = names.GetValueOrDefault(item.GroupId, "Nepoznato");
            yield return item;
        }
    }
    public Task<IReadOnlyList<MaterialItem>> GetMaterialsForGroupAsync(Guid groupId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaterialItem>>(Materials().Where(x => x.GroupId == groupId).OrderBy(x => x.Name).ToList());
    public Task<bool> GroupHasShadesAsync(Guid groupId, CancellationToken ct = default) =>
        Task.FromResult(saved.Groups.Any(g => g.Id == groupId && SeedData.GroupsWithShades.Contains(g.Name)));
    public Task AddCompleteSupplierAsync(SupplierColumn item) => SaveAsync(s =>
    {
        item.SortOrder = s.Suppliers.Count + 1;
        s.Suppliers.Add(item);
    }, default);

    public Task<IReadOnlyList<MaterialGroup>> GetGroupsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaterialGroup>>(Copy(saved.Groups).OrderBy(x => x.Name).ToList());
    public async Task<MaterialGroup> AddGroupAsync(string name, string defaultUnit, CancellationToken ct = default)
    {
        var item = new MaterialGroup { Name = name, DefaultUnit = defaultUnit, SortOrder = saved.Groups.Count };
        await SaveAsync(s => s.Groups.Add(item), ct);
        return item;
    }
    public Task UpdateGroupAsync(MaterialGroup item, CancellationToken ct = default) =>
        SaveAsync(s => s.Groups[Index(s.Groups, x => x.Id == item.Id)] = item, ct);
    public Task DeleteGroupAsync(Guid id, CancellationToken ct = default) =>
        SaveAsync(s => s.Groups.RemoveAt(Index(s.Groups, x => x.Id == id)), ct);

    public Task<IReadOnlyList<MaterialItem>> GetMaterialsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaterialItem>>(Materials().OrderBy(x => x.Name).ToList());
    public async Task<MaterialItem> AddMaterialAsync(MaterialItem item, CancellationToken ct = default)
    {
        await SaveAsync(s => s.Materials.Add(item), ct);
        return item;
    }
    public Task UpdateMaterialAsync(MaterialItem item, CancellationToken ct = default) =>
        SaveAsync(s => s.Materials[Index(s.Materials, x => x.Id == item.Id)] = item, ct);
    public Task DeleteMaterialAsync(Guid id, CancellationToken ct = default) =>
        SaveAsync(s => s.Materials[Index(s.Materials, x => x.Id == id)].IsActive = false, ct);

    public Task<IReadOnlyList<SupplierColumn>> GetSuppliersAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<SupplierColumn>>(Copy(saved.Suppliers).OrderBy(x => x.Name).ToList());
    public async Task<SupplierColumn> AddSupplierAsync(string name, CancellationToken ct = default)
    {
        var item = new SupplierColumn { Name = name, SortOrder = saved.Suppliers.Count + 1 };
        await SaveAsync(s => s.Suppliers.Add(item), ct);
        return item;
    }
    public Task UpdateSupplierAsync(SupplierColumn item, CancellationToken ct = default) =>
        SaveAsync(s => s.Suppliers[Index(s.Suppliers, x => x.Id == item.Id)] = item, ct);
    public Task DeleteSupplierAsync(Guid id, CancellationToken ct = default) =>
        SaveAsync(s => s.Suppliers.RemoveAt(Index(s.Suppliers, x => x.Id == id)), ct);

    public Task<IReadOnlyList<Shade>> GetShadesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Shade>>(Copy(saved.Shades).OrderBy(x => x.Name).ToList());
    public async Task<Shade> AddShadeAsync(string name, CancellationToken ct = default)
    {
        var item = new Shade { Name = name, SortOrder = saved.Shades.Count };
        await SaveAsync(s => s.Shades.Add(item), ct);
        return item;
    }
    public Task UpdateShadeAsync(Shade item, CancellationToken ct = default) =>
        SaveAsync(s => s.Shades[Index(s.Shades, x => x.Id == item.Id)] = item, ct);
    public Task DeleteShadeAsync(Guid id, CancellationToken ct = default) =>
        SaveAsync(s => s.Shades.RemoveAt(Index(s.Shades, x => x.Id == id)), ct);
}
