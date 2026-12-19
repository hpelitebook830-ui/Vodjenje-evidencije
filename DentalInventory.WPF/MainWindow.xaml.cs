using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Data;
using System.IO;
using System.Windows.Threading;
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
    private bool _isDarkTheme;
    private readonly string _themeFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DentalInventory", "theme.txt");

    static MainWindow()
    {
        // Prati i elemente koji se generišu naknadno (npr. redove tabela i stavke liste).
        EventManager.RegisterClassHandler(
            typeof(FrameworkElement),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(FrameworkElement_Loaded),
            true);
    }

    private static void FrameworkElement_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element
            && !IsCheckBoxOrPartOfCheckBox(element)
            && Window.GetWindow(element) is MainWindow window)
            window.ApplyThemeElement(element);
    }

    // CheckBox i njegovi elementi iz ControlTemplate-a ne smeju da se prepravljaju
    // tokom obilaska stabla teme. WPF tada sam upravlja klikom i stanjem kontrole.
    private static bool IsCheckBoxOrPartOfCheckBox(DependencyObject node)
    {
        DependencyObject? current = node;
        while (current != null)
        {
            if (current is CheckBox) return true;

            if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
                current = VisualTreeHelper.GetParent(current);
            else
                current = LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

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
        _isDarkTheme = File.Exists(_themeFile) && File.ReadAllText(_themeFile).Trim().Equals("dark", StringComparison.OrdinalIgnoreCase);
        Loaded += (_, _) => ApplyThemeToTree();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedTab))
                Dispatcher.BeginInvoke(ApplyThemeToTree, DispatcherPriority.Loaded);
        };
        foreach (var section in vm.Tabs.OfType<MainSectionViewModel>())
        {
            section.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainSectionViewModel.SelectedPage))
                    Dispatcher.BeginInvoke(ApplyThemeToTree, DispatcherPriority.Loaded);
            };
        }
    }


    private void MainContentHost_Loaded(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(ApplyThemeToTree, DispatcherPriority.Loaded);
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        _isDarkTheme = !_isDarkTheme;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_themeFile)!);
            File.WriteAllText(_themeFile, _isDarkTheme ? "dark" : "light");
        }
        catch (Exception ex)
        {
            AppLogger.Log("Theme preference", ex);
        }

        ApplyThemeToTree();
        UpdateThemeToggleContent();
    }

    private sealed class ThemeElementSnapshot
    {
        public object BackgroundLocal { get; init; } = DependencyProperty.UnsetValue;
        public Brush? BackgroundBrush { get; init; }
        public object ForegroundLocal { get; init; } = DependencyProperty.UnsetValue;
        public Brush? ForegroundBrush { get; init; }
        public object BorderBrushLocal { get; init; } = DependencyProperty.UnsetValue;
        public Brush? BorderBrush { get; init; }
        public object RowBackgroundLocal { get; init; } = DependencyProperty.UnsetValue;
        public Brush? RowBackgroundBrush { get; init; }
        public object AlternatingRowBackgroundLocal { get; init; } = DependencyProperty.UnsetValue;
        public Brush? AlternatingRowBackgroundBrush { get; init; }
        public object HorizontalGridLinesLocal { get; init; } = DependencyProperty.UnsetValue;
        public Brush? HorizontalGridLinesBrush { get; init; }
        public object VerticalGridLinesLocal { get; init; } = DependencyProperty.UnsetValue;
        public Brush? VerticalGridLinesBrush { get; init; }
    }

    private readonly Dictionary<FrameworkElement, ThemeElementSnapshot> _themeSnapshots = new();

    private void ApplyThemeToTree()
    {
        if (!IsLoaded) return;

        Background = Brush(_isDarkTheme ? "#0B1424" : "#F3F7FC");
        Resources["ThemeSurfaceBrush"] = Brush(_isDarkTheme ? "#15263C" : "#FFFFFF");
        Resources["ThemeFieldBrush"] = Brush(_isDarkTheme ? "#20334C" : "#F5F8FC");
        Resources["ThemeTextBrush"] = Brush(_isDarkTheme ? "#E8EEF8" : "#172D47");
        Resources["ThemeBorderBrush"] = Brush(_isDarkTheme ? "#344B68" : "#D8E2EF");
        Resources["ThemeSelectionBrush"] = Brush(_isDarkTheme ? "#38BDF8" : "#1769C2");
        Resources["ThemeSidebarBrush"] = Brush(_isDarkTheme ? "#101F33" : "#FFFFFF");
        Resources["ThemeSidebarTileBrush"] = Brush(_isDarkTheme ? "#1B304A" : "#EEF4FC");
        Resources["ThemeSidebarTextBrush"] = Brush(_isDarkTheme ? "#DCE8F8" : "#18314F");
        Resources["ThemeFooterBrush"] = Brush(_isDarkTheme ? "#0C1B30" : "#183B63");
        Resources["ThemeSelectedCellBrush"] = Brush(_isDarkTheme ? "#236B45" : "#D6F5D6");
        Resources["ThemeSelectedCellBorderBrush"] = Brush(_isDarkTheme ? "#65D995" : "#7FBF7F");
        Resources["ThemeMatrixAlternateCellBrush"] = Brush(_isDarkTheme ? "#22334B" : "#F9F9F9");
        Resources["ThemeMatrixCellBorderBrush"] = Brush(_isDarkTheme ? "#3C506B" : "#E0E0E0");

        UpdateThemeToggleContent();

        ApplyThemeRecursive(this);
    }

    private void ApplyThemeRecursive(DependencyObject node)
    {
        ApplyThemeRecursive(node, new HashSet<DependencyObject>());
    }

    private void ApplyThemeRecursive(DependencyObject node, HashSet<DependencyObject> visited)
    {
        // Ne diramo CheckBox niti njegove template elemente: tema menja samo
        // resurse boja, a originalni WPF ToggleButton mehanizam ostaje netaknut.
        if (IsCheckBoxOrPartOfCheckBox(node)) return;
        if (!visited.Add(node)) return;

        if (node is FrameworkElement element)
            ApplyThemeElement(element);

        // WPF deo sadržaja drži u logičkom stablu, a deo u vizuelnom (template/popup).
        // Obilazimo oba da ne ostanu neobojeni tekstovi i polja.
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            ApplyThemeRecursive(child, visited);

        if (node is Visual || node is System.Windows.Media.Media3D.Visual3D)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                ApplyThemeRecursive(VisualTreeHelper.GetChild(node, i), visited);
        }
    }

    private void ApplyThemeElement(FrameworkElement element)
    {
        // BestPriceCell ima sopstvene DataTrigger-e za najnižu cenu.
        // Ne postavljamo lokalnu pozadinu preko njih; oni koriste dinamičke resurse teme.
        if (element is Border bestPriceBorder
            && ReferenceEquals(bestPriceBorder.Style, TryFindResource("BestPriceCell")))
            return;

        if (!_themeSnapshots.TryGetValue(element, out var snapshot))
        {
            snapshot = CaptureThemeSnapshot(element);
            _themeSnapshots[element] = snapshot;
        }

        ApplyThemeSnapshot(element, snapshot);
    }

    private static ThemeElementSnapshot CaptureThemeSnapshot(FrameworkElement element)
    {
        var snapshot = new ThemeElementSnapshot();

        if (element is Border border)
        {
            snapshot = new ThemeElementSnapshot
            {
                BackgroundLocal = border.ReadLocalValue(Border.BackgroundProperty),
                BackgroundBrush = border.Background,
                ForegroundLocal = DependencyProperty.UnsetValue,
                BorderBrushLocal = border.ReadLocalValue(Border.BorderBrushProperty),
                BorderBrush = border.BorderBrush
            };
        }
        else if (element is DataGrid dataGrid)
        {
            snapshot = new ThemeElementSnapshot
            {
                BackgroundLocal = dataGrid.ReadLocalValue(Control.BackgroundProperty),
                BackgroundBrush = dataGrid.Background,
                ForegroundLocal = dataGrid.ReadLocalValue(Control.ForegroundProperty),
                ForegroundBrush = dataGrid.Foreground,
                RowBackgroundLocal = dataGrid.ReadLocalValue(DataGrid.RowBackgroundProperty),
                RowBackgroundBrush = dataGrid.RowBackground,
                AlternatingRowBackgroundLocal = dataGrid.ReadLocalValue(DataGrid.AlternatingRowBackgroundProperty),
                AlternatingRowBackgroundBrush = dataGrid.AlternatingRowBackground,
                HorizontalGridLinesLocal = dataGrid.ReadLocalValue(DataGrid.HorizontalGridLinesBrushProperty),
                HorizontalGridLinesBrush = dataGrid.HorizontalGridLinesBrush,
                VerticalGridLinesLocal = dataGrid.ReadLocalValue(DataGrid.VerticalGridLinesBrushProperty),
                VerticalGridLinesBrush = dataGrid.VerticalGridLinesBrush
            };
        }
        else if (element is Control control)
        {
            snapshot = new ThemeElementSnapshot
            {
                BackgroundLocal = control.ReadLocalValue(Control.BackgroundProperty),
                BackgroundBrush = control.Background,
                ForegroundLocal = control.ReadLocalValue(Control.ForegroundProperty),
                ForegroundBrush = control.Foreground
            };
        }
        else if (element is Panel panel)
        {
            snapshot = new ThemeElementSnapshot
            {
                BackgroundLocal = panel.ReadLocalValue(Panel.BackgroundProperty),
                BackgroundBrush = panel.Background
            };
        }
        else if (element is TextBlock text)
        {
            snapshot = new ThemeElementSnapshot
            {
                ForegroundLocal = text.ReadLocalValue(TextBlock.ForegroundProperty),
                ForegroundBrush = text.Foreground
            };
        }

        return snapshot;
    }

    private void ApplyThemeSnapshot(FrameworkElement element, ThemeElementSnapshot snapshot)
    {
        if (element is Border border)
        {
            ApplyBrush(border, Border.BackgroundProperty, snapshot.BackgroundLocal, snapshot.BackgroundBrush, ThemeBackground);
            ApplyBrush(border, Border.BorderBrushProperty, snapshot.BorderBrushLocal, snapshot.BorderBrush, ThemeBorder);
        }
        else if (element is DataGrid dataGrid)
        {
            ApplyBrush(dataGrid, Control.BackgroundProperty, snapshot.BackgroundLocal, snapshot.BackgroundBrush, ThemeBackground);
            ApplyBrush(dataGrid, Control.ForegroundProperty, snapshot.ForegroundLocal, snapshot.ForegroundBrush, ThemeForeground);
            ApplyBrush(dataGrid, DataGrid.RowBackgroundProperty, snapshot.RowBackgroundLocal, snapshot.RowBackgroundBrush, ThemeBackground);
            ApplyBrush(dataGrid, DataGrid.AlternatingRowBackgroundProperty, snapshot.AlternatingRowBackgroundLocal, snapshot.AlternatingRowBackgroundBrush, ThemeBackground);
            ApplyBrush(dataGrid, DataGrid.HorizontalGridLinesBrushProperty, snapshot.HorizontalGridLinesLocal, snapshot.HorizontalGridLinesBrush, ThemeBorder);
            ApplyBrush(dataGrid, DataGrid.VerticalGridLinesBrushProperty, snapshot.VerticalGridLinesLocal, snapshot.VerticalGridLinesBrush, ThemeBorder);
        }
        else if (element is Control control)
        {
            ApplyBrush(control, Control.BackgroundProperty, snapshot.BackgroundLocal, snapshot.BackgroundBrush, ThemeBackground);
            ApplyBrush(control, Control.ForegroundProperty, snapshot.ForegroundLocal, snapshot.ForegroundBrush, ThemeForeground);
        }
        else if (element is Panel panel)
        {
            ApplyBrush(panel, Panel.BackgroundProperty, snapshot.BackgroundLocal, snapshot.BackgroundBrush, ThemeBackground);
        }
        else if (element is TextBlock text)
        {
            ApplyBrush(text, TextBlock.ForegroundProperty, snapshot.ForegroundLocal, snapshot.ForegroundBrush, ThemeForeground);
        }
    }

    private void ApplyBrush(
        DependencyObject element,
        DependencyProperty property,
        object originalLocalValue,
        Brush? originalBrush,
        Func<Color, string> transform)
    {
        if (!_isDarkTheme)
        {
            // Vraćamo originalnu lokalnu vrednost (ili stil ako lokalna vrednost nije postojala).
            if (ReferenceEquals(originalLocalValue, DependencyProperty.UnsetValue))
                element.ClearValue(property);
            else
                element.SetValue(property, originalLocalValue);
            return;
        }

        // Foreground uvek vezujemo za zajedničku boju teksta teme.
        // Time uklanjamo slučajeve u kojima lokalna tamnoplava/siva boja ostane
        // na tamnoj podlozi ili se ne osveži pri promeni teme.
        if (property.Name == "Foreground")
        {
            if (element is FrameworkElement foregroundElement)
                foregroundElement.SetResourceReference(property, "ThemeTextBrush");
            else if (originalBrush is SolidColorBrush)
                element.SetValue(property, Brush("#E2E8F0"));
            return;
        }

        if (originalBrush is SolidColorBrush solidBrush)
        {
            element.SetValue(property, Brush(transform(solidBrush.Color)));
            return;
        }

        // Ako kontrola koristi sistemsku/tematsku četkicu umesto pune boje,
        // primenjujemo odgovarajuću četkicu teme umesto da ostane svetla.
        if (originalBrush != null && element is FrameworkElement frameworkElement)
        {
            var resourceKey = property.Name switch
            {
                "BorderBrush" or "HorizontalGridLinesBrush" or "VerticalGridLinesBrush" => "ThemeBorderBrush",
                "Background" when element is Control => "ThemeFieldBrush",
                "Background" => "ThemeSurfaceBrush",
                _ => null
            };

            if (resourceKey != null)
                frameworkElement.SetResourceReference(property, resourceKey);
        }
    }

    private string ThemeForeground(Color color) => _isDarkTheme ? "#E8EEF8" : ColorToHex(color);

    private string ThemeBackground(Color color)
    {
        if (color.A == 0) return "Transparent";

        var brightness = (color.R * 299 + color.G * 587 + color.B * 114) / 1000;
        if (brightness <= 145)
            return ColorToHex(color);

        // Neutralne svetle površine postaju duboka plavo-siva podloga.
        // Pastelne kartice zadržavaju svoju boju u prigušenoj tamnoj nijansi.
        var max = Math.Max(color.R, Math.Max(color.G, color.B));
        var min = Math.Min(color.R, Math.Min(color.G, color.B));
        var chroma = max - min;

        if (chroma < 12) return brightness > 190 ? "#18263A" : "#22334B";

        var hue = ColorHue(color);
        var saturation = Math.Max(0.30, chroma / (double)Math.Max(1, (int)max));
        var lightness = brightness > 210 ? 0.235 : 0.265;
        return HslToHex(hue, saturation, lightness);
    }

    private string ThemeBorder(Color color)
    {
        var max = Math.Max(color.R, Math.Max(color.G, color.B));
        var min = Math.Min(color.R, Math.Min(color.G, color.B));
        var chroma = max - min;
        if (chroma >= 24)
            return HslToHex(ColorHue(color), 0.42, 0.43);

        var brightness = (color.R * 299 + color.G * 587 + color.B * 114) / 1000;
        return brightness > 100 ? "#3C506B" : ColorToHex(color);
    }

    private static double ColorHue(Color color)
    {
        double r = color.R / 255d, g = color.G / 255d, b = color.B / 255d;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        if (delta == 0) return 0;
        double hue = max == r ? 60 * (((g - b) / delta) % 6)
                   : max == g ? 60 * (((b - r) / delta) + 2)
                   : 60 * (((r - g) / delta) + 4);
        return hue < 0 ? hue + 360 : hue;
    }

    private static string HslToHex(double hue, double saturation, double lightness)
    {
        double chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        double x = chroma * (1 - Math.Abs((hue / 60d) % 2 - 1));
        double m = lightness - chroma / 2;
        double r = 0, g = 0, b = 0;
        if (hue < 60) { r = chroma; g = x; }
        else if (hue < 120) { r = x; g = chroma; }
        else if (hue < 180) { g = chroma; b = x; }
        else if (hue < 240) { g = x; b = chroma; }
        else if (hue < 300) { r = x; b = chroma; }
        else { r = chroma; b = x; }
        byte rr = (byte)Math.Clamp(Math.Round((r + m) * 255), 0, 255);
        byte gg = (byte)Math.Clamp(Math.Round((g + m) * 255), 0, 255);
        byte bb = (byte)Math.Clamp(Math.Round((b + m) * 255), 0, 255);
        return $"#{rr:X2}{gg:X2}{bb:X2}";
    }
    private static string ColorToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static SolidColorBrush Brush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        _sidebarExpanded = !_sidebarExpanded;
        SidebarColumn.Width = _sidebarExpanded ? new GridLength(230) : new GridLength(74);
        SidebarToggleButton.Content = _sidebarExpanded ? "‹" : "›";
        SidebarToggleButton.ToolTip = _sidebarExpanded ? "Skupi bočni meni" : "Proširi bočni meni";

        for (var i = 0; i < SidebarNavigationList.Items.Count; i++)
        {
            if (SidebarNavigationList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container)
                continue;
            var title = FindVisualChild<TextBlock>(container, "NavTitleText");
            var tile = FindVisualChild<Border>(container, "NavTile");
            if (title == null) continue;

            if (tile != null)
                tile.Padding = _sidebarExpanded ? new Thickness(13, 14, 13, 14) : new Thickness(4, 10, 4, 10);
            title.Width = _sidebarExpanded ? double.NaN : 48;
            title.FontSize = _sidebarExpanded ? 13 : 21;
            title.TextAlignment = _sidebarExpanded ? TextAlignment.Left : TextAlignment.Center;
            title.HorizontalAlignment = _sidebarExpanded ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
            title.TextWrapping = _sidebarExpanded ? TextWrapping.Wrap : TextWrapping.NoWrap;
        }

        UpdateThemeToggleContent();
    }

    private void UpdateThemeToggleContent()
    {
        if (ThemeToggleButton == null) return;
        ThemeToggleButton.Content = _sidebarExpanded
            ? (_isDarkTheme ? "☀ Svetla tema" : "🌙 Tamna tema")
            : (_isDarkTheme ? "☀" : "🌙");
        ThemeToggleButton.Width = _sidebarExpanded ? double.NaN : 48;
        ThemeToggleButton.Margin = _sidebarExpanded ? new Thickness(6, 0, 6, 12) : new Thickness(0, 0, 0, 8);
        ThemeToggleButton.HorizontalContentAlignment = HorizontalAlignment.Center;
        ThemeToggleButton.ToolTip = _isDarkTheme ? "Prebaci na svetlu temu" : "Prebaci na tamnu temu";
    }

    private static T? FindVisualChild<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match && match.Name == name) return match;
            var nested = FindVisualChild<T>(child, name);
            if (nested != null) return nested;
        }
        return null;
    }

    private void NabavkaDataGrid_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DataGrid grid) return;

        var innerScroll = grid.Template.FindName("DG_ScrollViewer", grid) as ScrollViewer;
        var canScrollInner = innerScroll != null
            && ((e.Delta < 0 && innerScroll.VerticalOffset < innerScroll.ScrollableHeight)
                || (e.Delta > 0 && innerScroll.VerticalOffset > 0));

        if (canScrollInner)
        {
            innerScroll!.ScrollToVerticalOffset(innerScroll.VerticalOffset - e.Delta * 1.5);
            e.Handled = true;
            return;
        }

        DependencyObject? parent = grid;
        while (parent != null)
        {
            parent = parent is Visual || parent is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(parent)
                : LogicalTreeHelper.GetParent(parent);

            if (parent is ScrollViewer outerScroll)
            {
                outerScroll.ScrollToVerticalOffset(outerScroll.VerticalOffset - e.Delta * 1.5);
                e.Handled = true;
                return;
            }
        }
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
        var katalog = GetKatalog();
        if (katalog == null) return;

        var dijalog = new DobavljacDialog { Owner = this };
        if (dijalog.ShowDialog() == true && dijalog.Rezultat != null)
            await katalog.DodajDobavljacaAsync(dijalog.Rezultat);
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

        var dijalog = new DobavljacDialog(katalog.SelectedSupplier) { Owner = this };
        if (dijalog.ShowDialog() == true && dijalog.Rezultat != null)
        {
            var supplier = dijalog.Rezultat;
            katalog.SelectedSupplier.Name = supplier.Name;
            katalog.SelectedSupplier.Address = supplier.Address;
            katalog.SelectedSupplier.Phone = supplier.Phone;
            katalog.SelectedSupplier.Email = supplier.Email;
            katalog.SelectedSupplier.ContactPerson = supplier.ContactPerson;
            katalog.SelectedSupplier.TaxNumber = supplier.TaxNumber;
            katalog.SelectedSupplier.RegistrationNumber = supplier.RegistrationNumber;
            katalog.SelectedSupplier.BankAccount = supplier.BankAccount;
            katalog.SelectedSupplier.Website = supplier.Website;
            katalog.SelectedSupplier.Notes = supplier.Notes;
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

/// <summary>Unos i izmena osnovnih poslovnih podataka dobavljača.</summary>
internal sealed class DobavljacDialog : Window
{
    private readonly TextBox _name = new();
    private readonly TextBox _address = new();
    private readonly TextBox _phone = new();
    private readonly TextBox _email = new();
    private readonly TextBox _contact = new();
    private readonly TextBox _pib = new();
    private readonly TextBox _maticni = new();
    private readonly TextBox _racun = new();
    private readonly TextBox _website = new();
    private readonly TextBox _notes = new();
    private readonly SupplierColumn? _existing;
    private readonly TextBlock _heading;
    private readonly List<TextBlock> _labels = new();

    public SupplierColumn? Rezultat { get; private set; }

    public DobavljacDialog(SupplierColumn? supplier = null)
    {
        _existing = supplier;
        Title = supplier == null ? "Novi dobavljač" : "Podaci o dobavljaču";
        Width = 720;
        Height = 680;
        MinWidth = 650;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(245, 248, 252));

        _name.Text = supplier?.Name ?? string.Empty;
        _address.Text = supplier?.Address ?? string.Empty;
        _phone.Text = supplier?.Phone ?? string.Empty;
        _email.Text = supplier?.Email ?? string.Empty;
        _contact.Text = supplier?.ContactPerson ?? string.Empty;
        _pib.Text = supplier?.TaxNumber ?? string.Empty;
        _maticni.Text = supplier?.RegistrationNumber ?? string.Empty;
        _racun.Text = supplier?.BankAccount ?? string.Empty;
        _website.Text = supplier?.Website ?? string.Empty;
        _notes.Text = supplier?.Notes ?? string.Empty;

        var root = new DockPanel { Margin = new Thickness(20) };
        _heading = new TextBlock
        {
            Text = "Poslovni i kontakt podaci", FontSize = 20, FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 14), Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 49, 79))
        };
        DockPanel.SetDock(_heading, Dock.Top);
        root.Children.Add(_heading);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var save = new Button { Content = "Sačuvaj", Width = 120, Height = 36, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "Otkaži", Width = 100, Height = 36, IsCancel = true };
        save.Click += (_, _) => SaveResult();
        footer.Children.Add(save);
        footer.Children.Add(cancel);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var form = new Grid();
        form.ColumnDefinitions.Add(new ColumnDefinition());
        form.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 5; i++) form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddField(form, "Naziv dobavljača *", _name, 0, 0);
        AddField(form, "Adresa", _address, 0, 1);
        AddField(form, "Telefon", _phone, 1, 0);
        AddField(form, "E-mail", _email, 1, 1);
        AddField(form, "Kontakt osoba", _contact, 2, 0);
        AddField(form, "PIB", _pib, 2, 1);
        AddField(form, "Matični broj", _maticni, 3, 0);
        AddField(form, "Žiro račun", _racun, 3, 1);
        AddField(form, "Internet stranica", _website, 4, 0);
        AddField(form, "Napomena", _notes, 4, 1);
        var scroll = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        root.Children.Add(scroll);
        Content = root;
        Loaded += (_, _) => ApplyOwnerTheme();
    }

    private void ApplyOwnerTheme()
    {
        if (Owner == null) return;
        if (Owner.TryFindResource("ThemeSurfaceBrush") is System.Windows.Media.Brush surface) Background = surface;
        var field = Owner.TryFindResource("ThemeFieldBrush") as System.Windows.Media.Brush;
        var text = Owner.TryFindResource("ThemeTextBrush") as System.Windows.Media.Brush;
        var border = Owner.TryFindResource("ThemeBorderBrush") as System.Windows.Media.Brush;
        if (text != null)
        {
            _heading.Foreground = text;
            foreach (var label in _labels) label.Foreground = text;
            foreach (var box in new[] { _name, _address, _phone, _email, _contact, _pib, _maticni, _racun, _website, _notes })
            {
                box.Foreground = text;
                box.CaretBrush = text;
            }
        }
        foreach (var box in new[] { _name, _address, _phone, _email, _contact, _pib, _maticni, _racun, _website, _notes })
        {
            if (field != null) box.Background = field;
            if (border != null) box.BorderBrush = border;
        }
    }

    private void AddField(Grid grid, string label, TextBox box, int row, int column)
    {
        var panel = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 10, 0, column == 0 ? 10 : 0, 12) };
        var labelBlock = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5), Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(48, 65, 84)) };
        _labels.Add(labelBlock);
        panel.Children.Add(labelBlock);
        box.MinHeight = 34;
        box.Padding = new Thickness(9, 6, 9, 6);
        box.BorderThickness = new Thickness(1);
        box.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(205, 216, 229));
        panel.Children.Add(box);
        Grid.SetRow(panel, row);
        Grid.SetColumn(panel, column);
        grid.Children.Add(panel);
    }

    private void SaveResult()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
        {
            MessageBox.Show(this, "Unesite naziv dobavljača.", "Nedostaje naziv", MessageBoxButton.OK, MessageBoxImage.Warning);
            _name.Focus();
            return;
        }

        Rezultat = new SupplierColumn
        {
            Id = _existing?.Id ?? Guid.NewGuid(),
            SortOrder = _existing?.SortOrder ?? 0,
            Name = _name.Text.Trim(),
            Address = _address.Text.Trim(),
            Phone = _phone.Text.Trim(),
            Email = _email.Text.Trim(),
            ContactPerson = _contact.Text.Trim(),
            TaxNumber = _pib.Text.Trim(),
            RegistrationNumber = _maticni.Text.Trim(),
            BankAccount = _racun.Text.Trim(),
            Website = _website.Text.Trim(),
            Notes = _notes.Text.Trim()
        };
        DialogResult = true;
    }
}
