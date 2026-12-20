using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalInventory.Application.Abstractions;

namespace DentalInventory.Application.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public IAsyncRelayCommand PripremiNabavkuCommand { get; }

    private readonly IBackupService _backup;
    private readonly IUpdateService _updateService;
    private UpdateRelease? _availableUpdate;

    [ObservableProperty] private string _updateButtonText = "↻ Proveri ažuriranja";
    public event EventHandler? UpdateInstallationStarted;

    [ObservableProperty] private string _statusText = "Spremno.";
    [ObservableProperty] private string _backupInfo = "Nema backup-a";
    [ObservableProperty] private TabViewModelBase? _selectedTab;

    public ObservableCollection<TabViewModelBase> Tabs { get; } = new();

    partial void OnSelectedTabChanged(TabViewModelBase? value)
    {
        if (value != null) _ = value.RefreshAsync();
    }

    public MainViewModel(
        IMaterialCatalogService catalog,
        IInventoryService inventory,
        IBackupService backup,
        IReceiptArchiveService receiptArchive,
        ISupplierService supplierService,
        IShadeCatalogService shadeService,
        IPriceMatrixService priceMatrixService,
        IProcurementOrderService orders,
        IUpdateService updateService)
    {
        _backup = backup;
        _updateService = updateService;

        var matricaVm = new MatricaCenaViewModel(catalog, supplierService, shadeService, priceMatrixService, orders);
        var pocetnaVm = new PocetnaViewModel(inventory, catalog, orders);
        var stanjeVm = new StanjeViewModel(inventory, catalog, orders);
        var prijemVm = new PrijemRobeViewModel(inventory, orders);
        var trosenjeVm = new TrosenjeViewModel(catalog, inventory, shadeService);
        var katalogVm = new KatalogViewModel(catalog, supplierService, shadeService);
        var nabavkaVm = new NabavkaViewModel(catalog, inventory, receiptArchive, shadeService, orders, supplierService);
        var istorijaVm = new IstorijaViewModel(inventory);

        var pocetna = new MainSectionViewModel("🏠 Početna", pocetnaVm);
        var pregledStanja = new MainSectionViewModel("🧭 Pregled stanja", stanjeVm);
        var materijali = new MainSectionViewModel("📋 Katalog materijala", katalogVm);
        var magacin = new MainSectionViewModel("📦 Magacin", prijemVm, trosenjeVm);
        var nabavka = new MainSectionViewModel("🛒 Nabavka", matricaVm, nabavkaVm);
        var izvestaji = new MainSectionViewModel("📊 Izveštaji", istorijaVm);

        matricaVm.KreirajNabavkuRequested += stavke =>
        {
            nabavkaVm.DodajIzMatrice(stavke);

            // Prvo promeni unutrašnju stranicu, zatim osveži prikaz glavne oblasti.
            // Ako je oblast Nabavka već aktivna, ponovno dodeljivanje iste kartice
            // ne izaziva promenu SelectedTab, pa je kratko resetujemo da WPF
            // ponovo poveže prikaz i grupisanu listu stavki.
            nabavka.SelectedPage = nabavkaVm;
            if (ReferenceEquals(SelectedTab, nabavka))
                SelectedTab = null;

            SelectedTab = nabavka;
        };

        stanjeVm.DodajUNarudzbinuRequested += async (materialId, materialName, shade, kolicina, jedinica) =>
        {
            // Dodajemo stavku u matricu, ali ostajemo na Pregledu stanja
            // kako bi korisnik mogao da izabere više materijala zaredom.
            await matricaVm.DodajStavkuIzUpozorenjaAsync(materialId, materialName, shade, kolicina, jedinica);
        };

        PripremiNabavkuCommand = new AsyncRelayCommand(async () =>
        {
            try
            {
                await stanjeVm.RefreshAsync();
                var predlozi = stanjeVm.Warnings.ToArray();
                nabavka.SelectedPage = matricaVm;
                SelectedTab = nabavka;
                await matricaVm.PripremiAsync(predlozi);
            }
            catch (Exception ex)
            {
                StatusText = matricaVm.StatusMessage = $"Greška pri pripremi nabavke. {ex.Message}";
            }
        });

        Tabs.Add(pocetna);
        Tabs.Add(pregledStanja);
        Tabs.Add(nabavka);
        Tabs.Add(magacin);
        Tabs.Add(izvestaji);
        Tabs.Add(materijali);

        SelectedTab = pocetna;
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
    private async Task ProveriAzuriranjeAsync()
    {
        try
        {
            if (_availableUpdate == null)
            {
                StatusText = "Proveravam dostupna ažuriranja...";
                var currentVersion = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "5.3.0";
                _availableUpdate = await _updateService.CheckForUpdateAsync(currentVersion);

                if (_availableUpdate == null)
                {
                    UpdateButtonText = "↻ Proveri ažuriranja";
                    StatusText = "DentalInventory je ažuran.";
                    return;
                }

                UpdateButtonText = $"⬇ Instaliraj {_availableUpdate.Version}";
                StatusText = $"Dostupna je verzija {_availableUpdate.Version}. Kliknite ponovo da je instalirate.";
                return;
            }

            UpdateButtonText = "Preuzimam...";
            var downloaded = await _updateService.DownloadUpdateAsync(_availableUpdate);
            StatusText = $"Verzija {_availableUpdate.Version} je preuzeta i proverena. Zatvaram program radi instalacije...";
            await _updateService.StartInstallerAsync(downloaded, AppContext.BaseDirectory, Environment.ProcessId);
            UpdateInstallationStarted?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _availableUpdate = null;
            UpdateButtonText = "↻ Proveri ažuriranja";
            StatusText = $"Ažuriranje nije pokrenuto: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task BackupAsync()
    {
        var folder = await _backup.CreateBackupAsync();
        if (folder != null)
            StatusText = $"✓ Backup napravljen: {System.IO.Path.GetFileName(folder)}";
        else
            StatusText = "Greška: Backup nije napravljen.";
    }
}
