using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalInventory.Application.Abstractions;

namespace DentalInventory.Application.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly IBackupService _backup;

    [ObservableProperty] private string _statusText = "Spremno.";
    [ObservableProperty] private string _backupInfo = "Nema backup-a";
    [ObservableProperty] private TabViewModelBase? _selectedTab;

    public ObservableCollection<TabViewModelBase> Tabs { get; } = new();

    public MainViewModel(
        IMaterialCatalogService catalog,
        IInventoryService inventory,
        IBackupService backup,
        IReceiptArchiveService receiptArchive,
        ISupplierService supplierService,
        IShadeCatalogService shadeService,
        IPriceMatrixService priceMatrixService,
        IProcurementOrderService orders)
    {
        _backup = backup;

        var matricaVm = new MatricaCenaViewModel(catalog, supplierService, shadeService, priceMatrixService);
        var stanjeVm = new StanjeViewModel(inventory, catalog, orders);
        var prijemVm = new PrijemRobeViewModel(inventory, orders);
        var trosenjeVm = new TrosenjeViewModel(catalog, inventory, shadeService);

        stanjeVm.DodajUNarudzbinuRequested += async (materialId, materialName, shade, kolicina, jedinica) =>
        {
            await matricaVm.DodajStavkuIzUpozorenjaAsync(materialId, materialName, shade, kolicina, jedinica);
            SelectedTab = matricaVm;
        };

        Tabs.Add(matricaVm);
        Tabs.Add(new NabavkaViewModel(catalog, inventory, receiptArchive, shadeService, orders));
        Tabs.Add(trosenjeVm);
        Tabs.Add(stanjeVm);
        Tabs.Add(prijemVm);
        Tabs.Add(new IstorijaViewModel(inventory));
        Tabs.Add(new TabViewModelBase { Title = "🏆 Dobavljači" });
        Tabs.Add(new TabViewModelBase { Title = "⏰ Rokovi" });
        Tabs.Add(new KatalogViewModel(catalog, supplierService, shadeService));

        SelectedTab = Tabs.FirstOrDefault();
        _ = InitializeAsync(catalog);
    }

    private async Task InitializeAsync(IMaterialCatalogService catalog)
    {
        try
        {
            var lastBackup = await _backup.GetLastBackupTimestampAsync();
            if (!string.IsNullOrEmpty(lastBackup) && lastBackup.Length >= 15)
            {
                BackupInfo = $"Poslednji backup: {lastBackup[6..8]}.{lastBackup[4..6]}.{lastBackup[..4]}. {lastBackup[9..11]}:{lastBackup[11..13]}";
            }
            var groups = await catalog.GetGroupsAsync();
            var materials = await catalog.GetMaterialsAsync();
            StatusText = $"Spremno • Učitano {groups.Count} grupa i {materials.Count} materijala.";
        }
        catch (Exception ex)
        {
            StatusText = $"Greška: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task BackupAsync()
    {
        var folder = await _backup.CreateBackupAsync();
        if (folder != null)
        {
            StatusText = $"✓ Backup napravljen: {System.IO.Path.GetFileName(folder)}";
        }
        else
        {
            StatusText = "Greška: Backup nije napravljen.";
        }
    }
}