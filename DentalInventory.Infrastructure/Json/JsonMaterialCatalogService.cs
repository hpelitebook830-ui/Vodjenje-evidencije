using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Infrastructure.Json;

public sealed class JsonMaterialCatalogService : IMaterialCatalogService
{
    private readonly AppPaths _paths;
    private List<MaterialGroup> _groups;
    private List<MaterialItem> _materials;
    private readonly object _lock = new();

    public JsonMaterialCatalogService(AppPaths paths)
    {
        _paths = paths;
        _groups = JsonStore.Load(paths.GroupsFile, new List<MaterialGroup>());
        _materials = JsonStore.Load(paths.CatalogFile, new List<MaterialItem>());

        if (_groups.Count == 0)
        {
            _groups = SeedData.DefaultGroups
                .Select((g, i) => new MaterialGroup { Name = g.Name, DefaultUnit = g.Unit, SortOrder = i })
                .ToList();
            JsonStore.SaveAtomic(paths.GroupsFile, _groups);
        }

        if (_materials.Count == 0)
        {
            _materials = SeedData.DefaultMaterials
                .Select(m =>
                {
                    var g = _groups.First(x => x.Name == m.Group);
                    return new MaterialItem { Name = m.Name, GroupId = g.Id, Unit = m.Unit, MinStockLevel = m.MinStock };
                })
                .ToList();
            JsonStore.SaveAtomic(paths.CatalogFile, _materials);
        }

        // Popunjavamo GroupName za svaki materijal
        PopulateGroupNames();
    }

    private void PopulateGroupNames()
    {
        var dict = _groups.ToDictionary(g => g.Id, g => g.Name);
        foreach (var m in _materials)
        {
            m.GroupName = dict.TryGetValue(m.GroupId, out var name) ? name : "Nepoznato";
        }
    }

    // Grupe sortirane abecedno
    public Task<IReadOnlyList<MaterialGroup>> GetGroupsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaterialGroup>>(_groups.OrderBy(g => g.Name).ToList());

    // Materijali sortirani po nazivu
    public Task<IReadOnlyList<MaterialItem>> GetMaterialsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaterialItem>>(_materials.OrderBy(m => m.Name).ToList());

    public Task<IReadOnlyList<MaterialItem>> GetMaterialsForGroupAsync(Guid groupId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaterialItem>>(_materials.Where(m => m.GroupId == groupId).OrderBy(m => m.Name).ToList());

    public Task<MaterialGroup> AddGroupAsync(string name, string defaultUnit, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var g = new MaterialGroup { Name = name, DefaultUnit = defaultUnit, SortOrder = _groups.Count };
            _groups.Add(g);
            JsonStore.SaveAtomic(_paths.GroupsFile, _groups);
            return Task.FromResult(g);
        }
    }

    public Task UpdateGroupAsync(MaterialGroup group, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var idx = _groups.FindIndex(g => g.Id == group.Id);
            if (idx >= 0) _groups[idx] = group;
            JsonStore.SaveAtomic(_paths.GroupsFile, _groups);
            PopulateGroupNames();
            return Task.CompletedTask;
        }
    }

    public Task<MaterialItem> AddMaterialAsync(MaterialItem item, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _materials.Add(item);
            JsonStore.SaveAtomic(_paths.CatalogFile, _materials);
            PopulateGroupNames();
            return Task.FromResult(item);
        }
    }

    public Task UpdateMaterialAsync(MaterialItem item, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var idx = _materials.FindIndex(m => m.Id == item.Id);
            if (idx >= 0) _materials[idx] = item;
            JsonStore.SaveAtomic(_paths.CatalogFile, _materials);
            PopulateGroupNames();
            return Task.CompletedTask;
        }
    }

    public Task DeleteMaterialAsync(Guid id, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var item = _materials.FirstOrDefault(m => m.Id == id);
            if (item == null || !item.IsActive) return Task.CompletedTask;
            item.IsActive = false;
            JsonStore.SaveAtomic(_paths.CatalogFile, _materials);
            return Task.CompletedTask;
        }
    }

    public Task DeleteGroupAsync(Guid id, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _groups.RemoveAll(g => g.Id == id);
            JsonStore.SaveAtomic(_paths.GroupsFile, _groups);
            PopulateGroupNames();
            return Task.CompletedTask;
        }
    }

    public Task<bool> GroupHasShadesAsync(Guid groupId, CancellationToken ct = default)
    {
        var g = _groups.FirstOrDefault(x => x.Id == groupId);
        return Task.FromResult(g is not null && SeedData.GroupsWithShades.Contains(g.Name));
    }
}
