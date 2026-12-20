using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Infrastructure.Json;

public sealed class JsonShadeCatalogService : IShadeCatalogService
{
    private readonly AppPaths _paths;
    private readonly List<Shade> _shades;
    private readonly object _lock = new();

    public JsonShadeCatalogService(AppPaths paths)
    {
        _paths = paths;
        _shades = JsonStore.Load(paths.ShadesFile, new List<Shade>());
        if (_shades.Count == 0)
        {
            _shades = SeedData.DefaultShades.Select((s, i) => new Shade { Name = s, SortOrder = i }).ToList();
            JsonStore.SaveAtomic(paths.ShadesFile, _shades);
        }
    }

    // Sortiramo abecedno po imenu (A1, A2, A3...)
    public Task<IReadOnlyList<Shade>> GetShadesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Shade>>(_shades.OrderBy(s => s.Name).ToList());

    public Task<Shade> AddShadeAsync(string name, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var s = new Shade { Name = name, SortOrder = _shades.Count };
            _shades.Add(s);
            JsonStore.SaveAtomic(_paths.ShadesFile, _shades);
            return Task.FromResult(s);
        }
    }

    public Task UpdateShadeAsync(Shade shade, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var idx = _shades.FindIndex(s => s.Id == shade.Id);
            if (idx >= 0) _shades[idx] = shade;
            JsonStore.SaveAtomic(_paths.ShadesFile, _shades);
            return Task.CompletedTask;
        }
    }

    public Task DeleteShadeAsync(Guid id, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _shades.RemoveAll(s => s.Id == id);
            JsonStore.SaveAtomic(_paths.ShadesFile, _shades);
            return Task.CompletedTask;
        }
    }
}
