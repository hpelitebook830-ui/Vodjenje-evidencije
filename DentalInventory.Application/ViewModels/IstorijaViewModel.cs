using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalInventory.Application.Abstractions;
using DentalInventory.Domain;

namespace DentalInventory.Application.ViewModels;

public partial class IstorijaViewModel : TabViewModelBase
{
    private readonly IInventoryService _inventory;

    public ObservableCollection<StockTransaction> Transakcije { get; } = new();

    [ObservableProperty] private string _filterText = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private int _ukupnoStavki;
    [ObservableProperty] private decimal _ukupnaVrednost;

    partial void OnFilterTextChanged(string value) => _ = LoadDataAsync();

    public IstorijaViewModel(IInventoryService inventory)
    {
        Title = "📜 Istorija";
        _inventory = inventory;
        _ = LoadDataAsync();
    }

    public override Task RefreshAsync() => LoadDataAsync();

    [RelayCommand]
    private async Task OsveziAsync()
    {
        await LoadDataAsync();
    }

    [RelayCommand]
    private async Task ObrisiSelektovanuAsync(StockTransaction transakcija)
    {
        if (transakcija == null) return;
        await _inventory.DeleteTransactionAsync(transakcija.Id);
        await LoadDataAsync();
        StatusMessage = "✓ Transakcija obrisana.";
    }

    private async Task LoadDataAsync()
    {
        var sve = await _inventory.GetTransactionsAsync();
        
        Transakcije.Clear();
        
        var filtrirano = sve.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(FilterText))
        {
            var upit = FilterText.ToLower();
            filtrirano = filtrirano.Where(t => 
                (t.Materijal ?? "").ToLower().Contains(upit) ||
                (t.Dobavljac ?? "").ToLower().Contains(upit) ||
                (t.Napomena ?? "").ToLower().Contains(upit));
        }

        foreach (var t in filtrirano) Transakcije.Add(t);

        UkupnoStavki = Transakcije.Count;
        UkupnaVrednost = Transakcije.Where(t => t.Tip == TransactionType.Ulaz).Sum(t => t.Cena);
        
        StatusMessage = $"Prikazano {Transakcije.Count} transakcija.";
    }
}