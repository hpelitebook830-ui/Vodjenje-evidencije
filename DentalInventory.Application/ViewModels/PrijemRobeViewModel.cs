using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalInventory.Application.Abstractions;
using DentalInventory.Domain;

namespace DentalInventory.Application.ViewModels;

public partial class PrijemStavkaVm : ObservableObject
{
    public Guid OrderId { get; init; }
    public Guid OrderLineId { get; init; }
    public Guid MaterialId { get; init; }
    public string OrderNumber { get; init; } = "";
    public string MaterialName { get; init; } = "";
    public string Shade { get; init; } = "";
    public string SupplierName { get; init; } = "";
    public string Unit { get; init; } = "";
    public decimal OrderedQty { get; init; }
    public decimal AlreadyReceivedQty { get; init; }
    public decimal RemainingQty { get; init; }
    public decimal UnitPrice { get; init; }
    [ObservableProperty] private decimal? _receivedQty;
    [ObservableProperty] private bool _isIncluded = true;
}

public partial class PrijemDobavljacVm : ObservableObject
{
    public string SupplierName { get; }
    public ObservableCollection<PrijemStavkaVm> Items { get; } = new();
    public int ItemCount => Items.Count;

    [RelayCommand]
    private void PrimljenoSve()
    {
        foreach (var line in Items.Where(i => i.IsIncluded))
            line.ReceivedQty = line.RemainingQty;
    }

    public PrijemDobavljacVm(string supplierName) => SupplierName = supplierName;
}

public partial class PrijemRobeViewModel : TabViewModelBase
{
    private readonly IInventoryService _inventory;
    private readonly IProcurementOrderService _orders;
    public ObservableCollection<PrijemStavkaVm> Items { get; } = new();
    public ObservableCollection<PrijemDobavljacVm> SupplierGroups { get; } = new();
    [ObservableProperty] private string _statusMessage = "Otvorene narudžbine se automatski učitavaju.";
    [ObservableProperty] private bool _isPosting;

    public PrijemRobeViewModel(IInventoryService inventory, IProcurementOrderService orders)
    {
        Title = "📦 Prijem robe";
        _inventory = inventory;
        _orders = orders;
    }

    public override Task RefreshAsync() => IsPosting ? Task.CompletedTask : LoadItemsAsync();

    [RelayCommand]
    private async Task OsveziAsync() => await LoadItemsAsync();

    private async Task LoadItemsAsync()
    {
        Items.Clear();
        var orders = await _orders.GetOrdersAsync();
        // Preostala količina je merodavna za prijem. Ne skrivamo stavku samo zato
        // što je status narudžbine eventualno ostao pogrešno označen kao "Zatvorena".
        foreach (var order in orders)
        foreach (var line in order.Lines.Where(l => l.RemainingQty > 0))
        {
            Items.Add(new PrijemStavkaVm
            {
                OrderId = order.Id,
                OrderLineId = line.Id,
                MaterialId = line.MaterialId,
                OrderNumber = order.OrderNumber,
                MaterialName = line.MaterialName,
                Shade = line.Shade,
                SupplierName = order.SupplierName,
                Unit = line.Unit,
                OrderedQty = line.OrderedQty,
                AlreadyReceivedQty = line.ReceivedQty,
                RemainingQty = line.RemainingQty,
                UnitPrice = line.UnitPrice
            });
        }

        SupplierGroups.Clear();
        foreach (var group in Items
            .GroupBy(i => string.IsNullOrWhiteSpace(i.SupplierName) ? "Nepoznat dobavljač" : i.SupplierName.Trim())
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            var supplierGroup = new PrijemDobavljacVm(group.Key);
            foreach (var item in group.OrderBy(i => i.OrderNumber).ThenBy(i => i.MaterialName))
                supplierGroup.Items.Add(item);
            SupplierGroups.Add(supplierGroup);
        }

        var ordersWithRemaining = orders.Count(o => o.Lines.Any(l => l.RemainingQty > 0));
        StatusMessage = Items.Count == 0
            ? $"Nema stavki za prijem. Sačuvanih narudžbina: {orders.Count}; narudžbina sa preostalom količinom: {ordersWithRemaining}."
            : $"Učitano {Items.Count} stavki za prijem iz {ordersWithRemaining} narudžbina.";
    }

    [RelayCommand]
    private async Task PostPrijemAsync()
    {
        if (IsPosting) return;
        var toPost = Items.Where(i => i.IsIncluded && i.ReceivedQty is > 0).ToList();
        if (toPost.Count == 0) { StatusMessage = "⚠ Unesi količinu koja je stvarno stigla."; return; }
        var invalid = toPost.FirstOrDefault(i => i.ReceivedQty!.Value > i.RemainingQty);
        if (invalid != null) { StatusMessage = $"⚠ Primljena količina za {invalid.MaterialName} ne može biti veća od preostale naručene količine ({invalid.RemainingQty})."; return; }

        IsPosting = true;
        try
        {
            var orders = (await _orders.GetOrdersAsync()).ToDictionary(o => o.Id);
            var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            foreach (var item in toPost)
            {
                if (!orders.TryGetValue(item.OrderId, out var order)) continue;
                var line = order.Lines.FirstOrDefault(l => l.Id == item.OrderLineId);
                if (line == null) continue;
                var received = item.ReceivedQty!.Value;
                await _inventory.AddTransactionAsync(new StockTransaction
                {
                    Tip = TransactionType.Ulaz,
                    Datum = now,
                    Dobavljac = order.SupplierName,
                    Materijal = line.MaterialName,
                    Nijansa = line.Shade,
                    Jedinica = line.Unit,
                    Kolicina = received,
                    Cena = line.UnitPrice * received,
                    CenaPoJedinici = line.UnitPrice,
                    RokTrajanja = line.ExpiryDate,
                    Napomena = $"Prijem narudžbine {order.OrderNumber}"
                });
                line.ReceivedQty += received;
            }

            foreach (var order in orders.Values.Where(o => toPost.Any(i => i.OrderId == o.Id)))
            {
                if (order.Lines.All(l => l.RemainingQty <= 0)) order.Status = "Zatvorena";
                else if (order.Lines.Any(l => l.ReceivedQty > 0)) order.Status = "Delimično primljena";
                await _orders.UpdateOrderAsync(order);
            }
            StatusMessage = $"✅ Knjiženo {toPost.Count} prijema. Stanje magacina je ažurirano.";
            await LoadItemsAsync();
        }
        catch (Exception ex) { StatusMessage = $"Greška: {ex.Message}"; }
        finally { IsPosting = false; }
    }
}
