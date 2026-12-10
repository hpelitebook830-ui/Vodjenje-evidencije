using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Data;
using DentalInventory.Domain;
using DentalInventory.Application.Abstractions;
using DentalInventory.Application.ViewModels;
using DentalInventory.Infrastructure.Json;

namespace DentalInventory.WPF;

public partial class MainWindow : Window
{
    private bool _sidebarExpanded = true;
    private readonly IMaterialCatalogService _catalog;
    private readonly ISupplierService _supplierService;
    private readonly IShadeCatalogService _shadeService;
    private string _materialSearchText = string.Empty;

    public MainWindow()
    {
        InitializeComponent();

        var paths = new AppPaths();
        _catalog = new JsonMaterialCatalogService(paths);
        IInventoryService inventory = new JsonInventoryService(paths);
        IBackupService backup = new JsonBackupService(paths);
        IReceiptArchiveService receiptArchive = new FileSystemReceiptArchiveService(paths);
        _supplierService = new JsonSupplierService(paths);
        _shadeService = new JsonShadeCatalogService(paths);
        IPriceMatrixService priceMatrixService = new JsonPriceMatrixService(paths);
        IProcurementOrderService orders = new JsonProcurementOrderService(paths);

        var vm = new MainViewModel(_catalog, inventory, backup, receiptArchive, _supplierService, _shadeService, priceMatrixService, orders);
        DataContext = vm;
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        _sidebarExpanded = !_sidebarExpanded;
        SidebarColumn.Width = _sidebarExpanded ? new GridLength(230) : new GridLength(0);
        SidebarToggleButton.Content = _sidebarExpanded ? "‹" : "›";
        SidebarToggleButton.ToolTip = _sidebarExpanded ? "Skupi bočni meni" : "Proširi bočni meni";
    }

    private void PretragaMaterijala_TextChanged(object sender, TextChangedEventArgs e)
    {
        _materialSearchText = (sender as TextBox)?.Text?.Trim() ?? string.Empty;
        if (sender is FrameworkElement element && element.FindResource("MaterialsView") is CollectionViewSource view)
            view.View?.Refresh();
    }

    private void MaterialsView_Filter(object sender, FilterEventArgs e)
    {
        var query = _materialSearchText;
        if (string.IsNullOrWhiteSpace(query))
        {
            e.Accepted = true;
            return;
        }

        if (e.Item is MaterialItem material)
        {
            e.Accepted = material.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || material.GroupName.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            return;
        }

        e.Accepted = false;
    }

    private KatalogViewModel? GetKatalog()
    {
        if (DataContext is MainViewModel main)
            return main.Tabs
                .OfType<MainSectionViewModel>()
                .SelectMany(section => section.Pages)
                .OfType<KatalogViewModel>()
                .FirstOrDefault();
        return null;
    }

    private void DgMaterijali_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element != null && element is not DataGridRow)
            element = VisualTreeHelper.GetParent(element);

        if (element is DataGridRow row)
        {
            row.IsSelected = true;
            if (sender is DataGrid grid) grid.SelectedItem = row.Item;
            row.Focus();
        }
    }

    private async void DodajDobavljaca_Click(object sender, RoutedEventArgs e)
    {
        var dijalog = new InputDialog("Novi dobavljač", "Unesite naziv dobavljača:") { Owner = this };
        if (dijalog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dijalog.UnetaVrednost))
        {
            var katalog = GetKatalog();
            if (katalog != null) await katalog.DodajDobavljacaAsync(dijalog.UnetaVrednost);
        }
    }

    private async void DodajNijansu_Click(object sender, RoutedEventArgs e)
    {
        var dijalog = new InputDialog("Nova nijansa", "Unesite naziv nijanse (npr. A3.5):") { Owner = this };
        if (dijalog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dijalog.UnetaVrednost))
        {
            var katalog = GetKatalog();
            if (katalog != null) await katalog.DodajNijansuAsync(dijalog.UnetaVrednost);
        }
    }

    private async void DodajGrupu_Click(object sender, RoutedEventArgs e)
    {
        var dijalog = new GrupaDialog { Owner = this };
        if (dijalog.ShowDialog() == true)
        {
            var katalog = GetKatalog();
            if (katalog != null) await katalog.DodajGrupuAsync(dijalog.Naziv, dijalog.Jedinica);
        }
    }

    private async void DodajMaterijal_Click(object sender, RoutedEventArgs e)
    {
        var katalog = GetKatalog();
        if (katalog == null) return;

        var dijalog = new MaterijalDialog(katalog.Groups) { Owner = this };
        if (dijalog.ShowDialog() == true && dijalog.Rezultat != null)
        {
            await katalog.DodajMaterijalAsync(dijalog.Rezultat);
        }
    }

    private async void IzmeniDobavljaca_Click(object sender, RoutedEventArgs e)
    {
        var katalog = GetKatalog();
        if (katalog?.SelectedSupplier == null) 
        { 
            MessageBox.Show("Izaberite dobavljača.", "Info", MessageBoxButton.OK, MessageBoxImage.Information); 
            return; 
        }

        var dijalog = new InputDialog("Izmena dobavljača", "Naziv dobavljača:", katalog.SelectedSupplier.Name) { Owner = this };
        if (dijalog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dijalog.UnetaVrednost))
        {
            katalog.SelectedSupplier.Name = dijalog.UnetaVrednost;
            await _supplierService.UpdateSupplierAsync(katalog.SelectedSupplier);
            await katalog.LoadAllAsync();
        }
    }

    private async void IzmeniNijansu_Click(object sender, RoutedEventArgs e)
    {
        var katalog = GetKatalog();
        if (katalog?.SelectedShade == null)
        {
            MessageBox.Show("Izaberite nijansu.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dijalog = new InputDialog("Izmena nijanse", "Naziv nijanse:", katalog.SelectedShade.Name) { Owner = this };
        if (dijalog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dijalog.UnetaVrednost))
        {
            katalog.SelectedShade.Name = dijalog.UnetaVrednost;
            await _shadeService.UpdateShadeAsync(katalog.SelectedShade);
            await katalog.LoadAllAsync();
        }
    }

    private async void IzmeniGrupu_Click(object sender, RoutedEventArgs e)
    {
        var katalog = GetKatalog();
        if (katalog?.SelectedGroup == null)
        {
            MessageBox.Show("Izaberite grupu.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dijalog = new GrupaDialog();
        dijalog.txtNaziv.Text = katalog.SelectedGroup.Name;
        dijalog.txtJedinica.Text = katalog.SelectedGroup.DefaultUnit;

        if (dijalog.ShowDialog() == true)
        {
            katalog.SelectedGroup.Name = dijalog.Naziv;
            katalog.SelectedGroup.DefaultUnit = dijalog.Jedinica;
            await _catalog.UpdateGroupAsync(katalog.SelectedGroup);
            await katalog.LoadAllAsync();
        }
    }

    private async void IzmeniMaterijal_Click(object sender, RoutedEventArgs e)
    {
        var katalog = GetKatalog();
        if (katalog?.SelectedMaterial == null)
        {
            MessageBox.Show("Izaberite materijal.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dijalog = new MaterijalDialog(katalog.Groups) { Owner = this };
        dijalog.txtNaziv.Text = katalog.SelectedMaterial.Name;
        dijalog.cmbGrupa.SelectedItem = katalog.Groups.FirstOrDefault(g => g.Id == katalog.SelectedMaterial.GroupId);
        dijalog.txtJedinica.Text = katalog.SelectedMaterial.Unit;
        dijalog.txtMinZaliha.Text = katalog.SelectedMaterial.MinStockLevel.ToString();
        dijalog.txtRokIsporuke.Text = katalog.SelectedMaterial.LeadTimeDays.ToString();
        dijalog.txtDaniPokrica.Text = katalog.SelectedMaterial.CoverageDays.ToString();
        dijalog.txtDaniRezerve.Text = katalog.SelectedMaterial.SafetyReserveDays.ToString();
        dijalog.txtRucnaRezerva.Text = katalog.SelectedMaterial.ManualSafetyReserveQty.ToString();

        if (dijalog.ShowDialog() == true && dijalog.Rezultat != null)
        {
            katalog.SelectedMaterial.Name = dijalog.Rezultat.Name;
            katalog.SelectedMaterial.GroupId = dijalog.Rezultat.GroupId;
            katalog.SelectedMaterial.Unit = dijalog.Rezultat.Unit;
            katalog.SelectedMaterial.MinStockLevel = dijalog.Rezultat.MinStockLevel;
            katalog.SelectedMaterial.LeadTimeDays = dijalog.Rezultat.LeadTimeDays;
            katalog.SelectedMaterial.CoverageDays = dijalog.Rezultat.CoverageDays;
            katalog.SelectedMaterial.SafetyReserveDays = dijalog.Rezultat.SafetyReserveDays;
            katalog.SelectedMaterial.ManualSafetyReserveQty = dijalog.Rezultat.ManualSafetyReserveQty;
            
            await _catalog.UpdateMaterialAsync(katalog.SelectedMaterial);
            await katalog.LoadAllAsync();
        }
    }

    private async void ObrisiDobavljaca_Click(object sender, RoutedEventArgs e)
    {
        var katalog = GetKatalog();
        if (katalog?.SelectedSupplier == null)
        {
            MessageBox.Show("Izaberite dobavljača.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var result = MessageBox.Show($"Da li sigurno želiš da obrišeš dobavljača '{katalog.SelectedSupplier.Name}'?",
                                     "Potvrda", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            await _supplierService.DeleteSupplierAsync(katalog.SelectedSupplier.Id);
            await katalog.LoadAllAsync();
        }
    }

    private async void ObrisiNijansu_Click(object sender, RoutedEventArgs e)
    {
        var katalog = GetKatalog();
        if (katalog?.SelectedShade == null)
        {
            MessageBox.Show("Izaberite nijansu.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var result = MessageBox.Show($"Da li sigurno želiš da obrišeš nijansu '{katalog.SelectedShade.Name}'?",
                                     "Potvrda", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            await _shadeService.DeleteShadeAsync(katalog.SelectedShade.Id);
            await katalog.LoadAllAsync();
        }
    }

    private async void ObrisiGrupu_Click(object sender, RoutedEventArgs e)
    {
        var katalog = GetKatalog();
        if (katalog?.SelectedGroup == null)
        {
            MessageBox.Show("Izaberite grupu.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var result = MessageBox.Show($"Da li sigurno želiš da obrišeš grupu '{katalog.SelectedGroup.Name}'?",
                                     "Potvrda", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            await katalog.ObrisiGrupuAsync(katalog.SelectedGroup);
        }
    }

    private async void ObrisiMaterijal_Click(object sender, RoutedEventArgs e)
    {
        var katalog = GetKatalog();
        if (katalog?.SelectedMaterial == null)
        {
            MessageBox.Show("Izaberite materijal.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var result = MessageBox.Show($"Da li sigurno želiš da obrišeš materijal '{katalog.SelectedMaterial.Name}'?",
                                     "Potvrda", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            await katalog.ObrisiMaterijalAsync(katalog.SelectedMaterial);
        }
    }
}