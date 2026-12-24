using System.Windows.Media.Animation;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Data;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;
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
    private readonly ThemeManager _themeManager;
    private readonly IBackupService _backupService;
    private readonly IUpdateService _updateService;
    private readonly MainViewModel _viewModel;
    private readonly string _settingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DentalInventory", "settings.json");
    private string _lastBackupFolder = string.Empty;
    private string _lastUpdateFolder = string.Empty;

    public MainWindow(
        MainViewModel vm,
        IMaterialCatalogService catalog,
        ISupplierService supplierService,
        IShadeCatalogService shadeService,
        IBackupService backupService,
        IUpdateService updateService)
    {
        InitializeComponent();
        _catalog = catalog;
        _supplierService = supplierService;
        _shadeService = shadeService;
        _backupService = backupService;
        _updateService = updateService;
        _viewModel = vm;
        if (catalog is ServerCatalog server)
        {
            vm.BackupInfo = "Probna baza • odvojeno od 5.3";
            Closing += (_, e) => { if (server.Writing) e.Cancel = true; };
        }
        else LoadSettings();
        _themeManager = new ThemeManager(this, UpdateThemeToggleContent);
        DataContext = vm;
        vm.UpdateInstallationStarted += (_, _) => Dispatcher.BeginInvoke(new Action(Close));

        InitializeMenu();
        Loaded += (_, _) =>
        {
            _themeManager.ApplyThemeToTree();
            StyleMenuItems();
            if (PreviewUiCheck)
            {
                foreach (var expanded in new[] { true, false })
                {
                    _sidebarExpanded = expanded;
                    ApplyMenu(false);
                    UpdateLayout();
                    if (_quickActions.Columns != (expanded ? 2 : 1) || _quickActions.Children.Count != 2)
                        throw new InvalidDataException("Sidebar quick actions");
                    var before = SidebarColumn.ActualWidth;
                    _hideMenu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    UpdateLayout();
                    if (SidebarColumn.ActualWidth > 0.5 || !Equals(SidebarToggleButton.Content, "›"))
                        throw new InvalidDataException("Sidebar not hidden");
                    SidebarToggleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    UpdateLayout();
                    if (before < 60 || Math.Abs(SidebarColumn.ActualWidth - before) > 1 || _sidebarExpanded != expanded)
                        throw new InvalidDataException("Sidebar not restored");
                }
                _sidebarExpanded = true;
                ApplyMenu(false);
            }
        };
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedTab))
                Dispatcher.BeginInvoke(_themeManager.ApplyThemeToTree, DispatcherPriority.Loaded);
        };
        foreach (var section in vm.Tabs.OfType<MainSectionViewModel>())
        {
            section.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainSectionViewModel.SelectedPage))
                    Dispatcher.BeginInvoke(_themeManager.ApplyThemeToTree, DispatcherPriority.Loaded);
            };
        }
    }


    private void ToggleTheme_Click(object sender, RoutedEventArgs e) => _themeManager.Toggle();

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        // ContextMenu se prikazuje u zasebnom popup stablu, zato mu eksplicitno
        // prosleđujemo resurse i stilove aktivne teme.
        foreach (var key in new[] { "ThemeSurfaceBrush", "ThemeTextBrush", "ThemeBorderBrush", "ThemeSidebarTileBrush" })
            if (TryFindResource(key) is object brush) menu.Resources[key] = brush;
        if (TryFindResource(typeof(MenuItem)) is Style menuItemStyle)
            menu.Resources[typeof(MenuItem)] = menuItemStyle;
        if (TryFindResource(typeof(ContextMenu)) is Style contextMenuStyle)
            menu.Style = contextMenuStyle;
        menu.Background = TryFindResource("ThemeSurfaceBrush") as Brush;
        menu.Foreground = TryFindResource("ThemeTextBrush") as Brush;
        menu.BorderBrush = TryFindResource("ThemeBorderBrush") as Brush;

        var theme = new MenuItem { Header = "🎨 Tema" };
        var light = new MenuItem { Header = "Svetla tema", IsCheckable = true, IsChecked = !_themeManager.IsDarkTheme };
        var dark = new MenuItem { Header = "Tamna tema", IsCheckable = true, IsChecked = _themeManager.IsDarkTheme };
        light.Click += (_, _) => { if (_themeManager.IsDarkTheme) _themeManager.Toggle(); };
        dark.Click += (_, _) => { if (!_themeManager.IsDarkTheme) _themeManager.Toggle(); };
        theme.Items.Add(light);
        theme.Items.Add(dark);
        menu.Items.Add(theme);
        if (_catalog is ServerCatalog)
        {
            menu.PlacementTarget = SettingsSidebarButton;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            menu.IsOpen = true;
            return;
        }
        menu.Items.Add(new Separator());
        var backup = new MenuItem { Header = "💾 Napravi backup" };
        backup.Click += async (_, _) => await CreateBackupFromMenuAsync();
        menu.Items.Add(backup);
        var update = new MenuItem { Header = "↻ Ažuriranje" };
        update.Click += async (_, _) => await InstallUpdateFromMenuAsync();
        menu.Items.Add(update);
        menu.PlacementTarget = SettingsSidebarButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen = true;
    }

    private async Task CreateBackupFromMenuAsync()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Izaberite folder u koji će biti sačuvan backup",
            InitialDirectory = Directory.Exists(_lastBackupFolder) ? _lastBackupFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;

        _lastBackupFolder = dialog.FolderName;
        SaveSettings();
        _viewModel.StatusText = "Pravim rezervnu kopiju podataka...";
        var folder = await _backupService.CreateBackupAsync(_lastBackupFolder);
        if (folder == null)
            _viewModel.StatusText = "Greška: Backup nije napravljen. Proverite dozvole za izabrani folder.";
        else
        {
            _viewModel.StatusText = $"✓ Backup sačuvan: {folder}";
            _viewModel.BackupInfo = $"Poslednji backup: {DateTime.Now:dd.MM.yyyy. HH:mm}";
        }
    }

    private async Task InstallUpdateFromMenuAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Izaberite ZIP fajl ažuriranja koji ste kopirali u folder",
            Filter = "DentalInventory update (*.zip)|*.zip|Svi ZIP fajlovi (*.zip)|*.zip",
            InitialDirectory = Directory.Exists(_lastUpdateFolder) ? _lastUpdateFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;

        _lastUpdateFolder = Path.GetDirectoryName(dialog.FileName) ?? _lastUpdateFolder;
        SaveSettings();
        try
        {
            _viewModel.StatusText = "Proveravam ZIP paket ažuriranja...";
            await using var stream = File.OpenRead(dialog.FileName);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
            var package = new DownloadedUpdate(dialog.FileName, hash);
            _viewModel.StatusText = "ZIP je proveren. Pokrećem instalaciju; program će se zatvoriti i ponovo pokrenuti...";
            await _updateService.StartInstallerAsync(package, AppContext.BaseDirectory, Environment.ProcessId);
            Dispatcher.BeginInvoke(new Action(Close));
        }
        catch (Exception ex)
        {
            _viewModel.StatusText = $"Ažuriranje nije pokrenuto: {ex.Message}";
            MessageBox.Show(this, _viewModel.StatusText, "Greška pri ažuriranju", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private sealed class SettingsData
    {
        public string LastBackupFolder { get; set; } = string.Empty;
        public string LastUpdateFolder { get; set; } = string.Empty;
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsFile)) return;
            var settings = JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(_settingsFile));
            _lastBackupFolder = settings?.LastBackupFolder ?? string.Empty;
            _lastUpdateFolder = settings?.LastUpdateFolder ?? string.Empty;
        }
        catch (Exception ex) { AppLogger.Log("Load settings", ex); }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile)!);
            File.WriteAllText(_settingsFile, JsonSerializer.Serialize(new SettingsData
            {
                LastBackupFolder = _lastBackupFolder,
                LastUpdateFolder = _lastUpdateFolder
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { AppLogger.Log("Save settings", ex); }
    }

    private void MainContentHost_Loaded(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(_themeManager.ApplyThemeToTree, DispatcherPriority.Loaded);
    }

    private bool _menuHidden;
    private readonly System.Windows.Controls.Primitives.Popup _menuFlyout = new()
    {
        AllowsTransparency = true,
        Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
        StaysOpen = true
    };
    private int _lastMenuIndex = -1;

    private void PreviewMenuItem(Border tile, ListBoxItem item, TextBlock title)
    {
        if (_sidebarExpanded || _menuHidden || PreviewUiCheck) return;
        _menuFlyout.IsOpen = false;
        var label = new TextBlock { Foreground = title.Foreground, FontSize = 13, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        label.SetBinding(TextBlock.TextProperty, new Binding("Title") { Source = item.DataContext });
        var frame = new Border { Background = _menuPanel.Background, CornerRadius = tile.CornerRadius,
            Height = tile.ActualHeight, Width = 196, Cursor = Cursors.Hand, ClipToBounds = true,
            Child = new Border { Background = tile.Background, CornerRadius = tile.CornerRadius, Child = label } };
        frame.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _menuFlyout.IsOpen = false;
            item.IsSelected = true;
            item.Focus();
        };
        frame.MouseLeave += (_, _) => { if (!tile.IsMouseOver) _menuFlyout.IsOpen = false; };
        _menuFlyout.PlacementTarget = tile;
        _menuFlyout.Child = frame;
        _menuFlyout.IsOpen = true;
        if (SystemParameters.ClientAreaAnimation)
            frame.BeginAnimation(WidthProperty, new DoubleAnimation(tile.ActualWidth, 196, TimeSpan.FromMilliseconds(300))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
    private readonly Button _hideMenu = new();
    private readonly Button _switchTheme = new();
    private readonly System.Windows.Controls.Primitives.UniformGrid _quickActions = new();
    private Border _menuPanel = null!;
    private bool PreviewUiCheck => Environment.GetCommandLineArgs().Contains("--catalog-check");
    private string MenuFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        _catalog is ServerCatalog ? "DentalInventory6-Preview" : "DentalInventory", "sidebar-mode.txt");

    private void InitializeMenu()
    {
        var dock = (DockPanel)SidebarNavigationList.Parent;
        _menuPanel = (Border)dock.Parent;
        Deactivated += (_, _) => _menuFlyout.IsOpen = false;
        LocationChanged += (_, _) => _menuFlyout.IsOpen = false;
        SizeChanged += (_, _) => _menuFlyout.IsOpen = false;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) _menuFlyout.IsOpen = false; };
        _menuPanel.ClipToBounds = true;
        _menuPanel.CornerRadius = new CornerRadius(0, 26, 26, 0);
        _menuPanel.Padding = new Thickness(6, 12, 6, 10);
        _menuPanel.Width = 196;
        SidebarColumn.MinWidth = 0;
        SidebarColumn.Width = GridLength.Auto;
        _hideMenu.ToolTip = "Potpuno sakrij bočni meni";
        _hideMenu.Cursor = Cursors.Hand;
        _hideMenu.Click += (_, _) => { _menuHidden = true; ApplyMenu(true); };
        _switchTheme.Click += ToggleTheme_Click;
        _switchTheme.ToolTip = "Promeni temu";
        foreach (var action in new[] { _switchTheme, _hideMenu })
        {
            action.Style = SettingsSidebarButton.Style;
            action.SetResourceReference(BackgroundProperty, "ThemeSidebarTileBrush");
            action.SetResourceReference(ForegroundProperty, "ThemeSidebarTextBrush");
            action.BorderThickness = new Thickness(0);
            action.Padding = new Thickness(0);
            action.Margin = new Thickness(4, 3, 4, 5);
            action.Height = 38;
            action.FontSize = 19;
            action.Cursor = Cursors.Hand;
            action.HorizontalContentAlignment = HorizontalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetName(action, action.ToolTip.ToString()!);
            _quickActions.Children.Add(action);
        }
        ((StackPanel)SettingsSidebarButton.Parent).Children.Insert(1, _quickActions);
        SidebarNavigationList.SelectionChanged += (_, _) => Dispatcher.InvokeAsync(StyleMenuItems, DispatcherPriority.Background);
        if (!PreviewUiCheck)
        {
            try
            {
                var mode = File.ReadAllText(MenuFile).Trim();
                _sidebarExpanded = mode != "mini" && mode != "hidden-mini";
                _menuHidden = mode == "hidden" || mode == "hidden-mini";
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Closed += (_, _) => {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(MenuFile)!);
                    File.WriteAllText(MenuFile, _menuHidden ? (_sidebarExpanded ? "hidden" : "hidden-mini") : (_sidebarExpanded ? "full" : "mini"));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            };
        }
        SidebarNavigationList.ItemContainerGenerator.StatusChanged += (_, _) => {
            if (SidebarNavigationList.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated)
                Dispatcher.InvokeAsync(StyleMenuItems, DispatcherPriority.Loaded);
        };
        ApplyMenu(false);
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        if (_menuHidden) _menuHidden = false;
        else _sidebarExpanded = !_sidebarExpanded;
        ApplyMenu(true);
    }

    private void ApplyMenu(bool animate)
    {
        _menuFlyout.IsOpen = false;
        var panel = _menuPanel;
        var width = _menuHidden ? 0d : _sidebarExpanded ? 196d : 80d;
        var start = panel.Width;
        var alpha = panel.Opacity;
        panel.BeginAnimation(WidthProperty, null);
        panel.BeginAnimation(OpacityProperty, null);
        panel.Width = width;
        panel.Opacity = _menuHidden ? 0 : 1;
        panel.IsEnabled = !_menuHidden;
        if (_menuHidden) SidebarToggleButton.Focus();
        SidebarToggleButton.Content = !_menuHidden && _sidebarExpanded ? "‹" : "›";
        SidebarToggleButton.ToolTip = _menuHidden ? "Prikaži bočni meni" : _sidebarExpanded ? "Skupi bočni meni" : "Proširi bočni meni";
        System.Windows.Automation.AutomationProperties.SetName(SidebarToggleButton, SidebarToggleButton.ToolTip.ToString()!);
        _quickActions.Columns = _sidebarExpanded ? 2 : 1;
        _hideMenu.Content = "◧";
        var dock = (DockPanel)panel.Child;
        if (dock.Children[0] is TextBlock brand)
        {
            brand.Text = _sidebarExpanded ? "DENTAL INVENTORY" : "DI";
            brand.TextAlignment = _sidebarExpanded ? TextAlignment.Left : TextAlignment.Center;
        }
        StyleMenuItems();
        UpdateThemeToggleContent();
        if (!animate || !SystemParameters.ClientAreaAnimation || PreviewUiCheck) return;
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
        panel.BeginAnimation(WidthProperty, new DoubleAnimation(start, width, TimeSpan.FromMilliseconds(400)) { EasingFunction = easing, FillBehavior = FillBehavior.Stop });
        panel.BeginAnimation(OpacityProperty, new DoubleAnimation(alpha, panel.Opacity, TimeSpan.FromMilliseconds(260)) { FillBehavior = FillBehavior.Stop });
    }

    private void StyleMenuItems()
    {
        for (var i = 0; i < SidebarNavigationList.Items.Count; i++)
        {
            if (SidebarNavigationList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container)
                continue;
            var title = FindVisualChild<TextBlock>(container, "NavTitleText");
            var tile = FindVisualChild<Border>(container, "NavTile");
            if (title == null) continue;

            if (tile != null)
                {
                var active = container.IsSelected;
                var dark = _themeManager.IsDarkTheme;
                var accent = i % 3 == 0 ? Color.FromRgb(79,111,168) : i % 3 == 1 ? Color.FromRgb(75,127,158) : Color.FromRgb(67,133,128);
                tile.Background = new SolidColorBrush(Color.FromArgb((byte)(active ? (dark ? 164 : 66) : (dark ? 55 : 23)), accent.R, accent.G, accent.B));
                tile.CornerRadius = new CornerRadius(15);
                tile.Padding = _sidebarExpanded ? new Thickness(3, 14, 3, 14) : new Thickness(3, 10, 3, 10);
                title.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSidebarTextBrush");
                var target = new Thickness(_sidebarExpanded && !active ? 7 : 2, 2, _sidebarExpanded && !active ? 7 : 2, 2);
                var from = tile.Margin;
                tile.Margin = target;
                if (from != target && SystemParameters.ClientAreaAnimation && !PreviewUiCheck)
                    tile.BeginAnimation(MarginProperty, new ThicknessAnimation(from, target, TimeSpan.FromMilliseconds(300))
                        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
            }
            var fullName = container.DataContext?.GetType().GetProperty("Title")?.GetValue(container.DataContext)?.ToString() ?? title.Text;
            container.ToolTip = _sidebarExpanded ? fullName : null;
            if (_sidebarExpanded) title.SetBinding(TextBlock.TextProperty, new Binding("Title"));
            else title.Text = fullName.Split(' ', 2)[0];
            if (tile != null && tile.RenderTransform is not ScaleTransform)
            {
                tile.RenderTransformOrigin = new Point(0.5, 0.5);
                var zoom = new ScaleTransform(1, 1);
                tile.RenderTransform = zoom;
                void ScaleTo(double value)
                {
                    if (!SystemParameters.ClientAreaAnimation) return;
                    var effect = new DoubleAnimation(value, TimeSpan.FromMilliseconds(140));
                    zoom.BeginAnimation(ScaleTransform.ScaleXProperty, effect);
                    zoom.BeginAnimation(ScaleTransform.ScaleYProperty, effect);
                }
                tile.MouseEnter += (_, _) => { ScaleTo(1.04); PreviewMenuItem(tile, container, title); };
                tile.MouseLeave += (_, _) =>
                {
                    ScaleTo(1);
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (_menuFlyout.PlacementTarget == tile && !tile.IsMouseOver && _menuFlyout.Child?.IsMouseOver != true)
                            _menuFlyout.IsOpen = false;
                    }, DispatcherPriority.ContextIdle);
                };
            }
            if (container.IsSelected && tile?.RenderTransform is ScaleTransform selected && i != _lastMenuIndex)
            {
                var distance = Math.Abs(i - _lastMenuIndex);
                if (_lastMenuIndex >= 0 && SystemParameters.ClientAreaAnimation && !PreviewUiCheck)
                {
                    void Stretch(DependencyProperty property, double peak, double rebound)
                    {
                        var frames = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(600), FillBehavior = FillBehavior.Stop };
                        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
                        foreach (var (at, value) in new[] { (0d, 1d), (0.32, peak), (0.7, rebound), (1d, 1d) })
                            frames.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromPercent(at), ease));
                        selected.BeginAnimation(property, frames);
                    }
                    Stretch(ScaleTransform.ScaleYProperty, Math.Min(1.25, 1.1 + distance * 0.05), 0.94);
                    Stretch(ScaleTransform.ScaleXProperty, 0.93, 1.03);
                }
                _lastMenuIndex = i;
            }
            title.Width = double.NaN;
            title.FontSize = _sidebarExpanded ? 13 : 25;
            title.TextAlignment = TextAlignment.Center;
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.TextWrapping = _sidebarExpanded ? TextWrapping.Wrap : TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.None;
        }
    }

    private void UpdateThemeToggleContent()
    {
        if (SettingsSidebarButton == null) return;
        _switchTheme.Content = _themeManager?.IsDarkTheme == true ? "☀" : "☾";
        if (_menuPanel != null) Dispatcher.InvokeAsync(StyleMenuItems, DispatcherPriority.Background);
        SettingsSidebarButton.Content = _sidebarExpanded ? "⚙ Podešavanja" : "⚙";
        SettingsSidebarButton.Width = _sidebarExpanded ? double.NaN : 48;
        SettingsSidebarButton.Margin = _sidebarExpanded ? new Thickness(6, 0, 6, 8) : new Thickness(0, 0, 0, 8);
        SettingsSidebarButton.HorizontalContentAlignment = _sidebarExpanded ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        SettingsSidebarButton.ToolTip = "Tema, backup i ažuriranje";
        if (SidebarBackupInfo != null)
            SidebarBackupInfo.Visibility = _sidebarExpanded ? Visibility.Visible : Visibility.Collapsed;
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
        {
            if (_supplierService is ServerCatalog server)
            {
                await server.AddCompleteSupplierAsync(dijalog.Rezultat);
                await katalog.LoadAllAsync();
            }
            else await katalog.DodajDobavljacaAsync(dijalog.Rezultat);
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
