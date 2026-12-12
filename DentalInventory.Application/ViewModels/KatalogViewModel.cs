using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalInventory.Application.Abstractions;
using DentalInventory.Domain;

namespace DentalInventory.Application.ViewModels;

public partial class KatalogViewModel : TabViewModelBase
{
    private readonly IMaterialCatalogService _catalog;
    private readonly ISupplierService _supplierService;
    private readonly IShadeCatalogService _shadeService;

    public ObservableCollection<MaterialGroup> Groups { get; } = new();
    public ObservableCollection<MaterialItem> Materials { get; } = new();
    public ObservableCollection<SupplierColumn> Suppliers { get; } = new();
    public ObservableCollection<Shade> Shades { get; } = new();

    [ObservableProperty] private MaterialGroup? _selectedGroup;
    [ObservableProperty] private MaterialItem? _selectedMaterial;
    [ObservableProperty] private SupplierColumn? _selectedSupplier;
    [ObservableProperty] private Shade? _selectedShade;

    public KatalogViewModel(
        IMaterialCatalogService catalog,
        ISupplierService supplierService,
        IShadeCatalogService shadeService)
    {
        Title = "📋 Katalog";
        _catalog = catalog;
        _supplierService = supplierService;
        _shadeService = shadeService;
        _ = InitAsync();
    }

    private async Task InitAsync()
    {
        await LoadAllAsync();
    }

    public override Task RefreshAsync() => LoadAllAsync();

    public async Task LoadAllAsync()
    {
        Groups.Clear();
        foreach (var g in await _catalog.GetGroupsAsync()) Groups.Add(g);

        Materials.Clear();
        foreach (var m in await _catalog.GetMaterialsAsync()) Materials.Add(m);

        Suppliers.Clear();
        foreach (var s in await _supplierService.GetSuppliersAsync()) Suppliers.Add(s);

        Shades.Clear();
        foreach (var s in await _shadeService.GetShadesAsync()) Shades.Add(s);
    }

    public async Task DodajGrupuAsync(string naziv, string jedinica)
    {
        if (string.IsNullOrWhiteSpace(naziv)) return;
        await _catalog.AddGroupAsync(naziv.Trim(), jedinica);
        await LoadAllAsync();
    }

    public async Task DodajMaterijalAsync(MaterialItem item)
    {
        await _catalog.AddMaterialAsync(item);
        await LoadAllAsync();
    }

    public async Task DodajDobavljacaAsync(SupplierColumn dobavljac)
    {
        if (string.IsNullOrWhiteSpace(dobavljac.Name)) return;
        var added = await _supplierService.AddSupplierAsync(dobavljac.Name.Trim());
        added.Address = dobavljac.Address;
        added.Phone = dobavljac.Phone;
        added.Email = dobavljac.Email;
        added.ContactPerson = dobavljac.ContactPerson;
        added.TaxNumber = dobavljac.TaxNumber;
        added.RegistrationNumber = dobavljac.RegistrationNumber;
        added.BankAccount = dobavljac.BankAccount;
        added.Website = dobavljac.Website;
        added.Notes = dobavljac.Notes;
        await _supplierService.UpdateSupplierAsync(added);
        await LoadAllAsync();
    }

    public async Task DodajNijansuAsync(string naziv)
    {
        if (string.IsNullOrWhiteSpace(naziv)) return;
        await _shadeService.AddShadeAsync(naziv.Trim());
        await LoadAllAsync();
    }

    public async Task ObrisiGrupuAsync(MaterialGroup grupa)
    {
        var materijali = Materials.Where(m => m.GroupId == grupa.Id).ToList();
        if (materijali.Any())
        {
            return; // Ne brišemo ako ima materijala (u MainWindow.xaml.cs prikazujemo poruku)
        }
        await _catalog.DeleteGroupAsync(grupa.Id);
        await LoadAllAsync();
    }

    [RelayCommand]
    private async Task PromeniAktivnostMaterijalaAsync(MaterialItem? item)
    {
        if (item == null) return;
        item.IsActive = !item.IsActive;
        await _catalog.UpdateMaterialAsync(item);
        await LoadAllAsync();
    }

    public async Task ObrisiMaterijalAsync(MaterialItem item)
    {
        await _catalog.DeleteMaterialAsync(item.Id);
        await LoadAllAsync();
    }
}