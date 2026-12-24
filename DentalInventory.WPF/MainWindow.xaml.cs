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
        IUpdateService updateService, IInventoryService inventory)
    {
        InitializeComponent();
        _inventory = inventory;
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
            menu.PlacementTarget = (Button)sender;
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
        menu.PlacementTarget = (Button)sender;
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

    private readonly IInventoryService _inventory;
    private readonly Dictionary<string,string> _cardValues = new();
    private const double MenuStep = 66;

    private void DashboardLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key, Content: Border { Child: Grid grid } card } button ||
            grid.Children.Count < 2 || grid.Children[1] is not TextBlock number) return;
        var accent = key switch
        {
            "Enough" => Color.FromRgb(43,155,81), "Low" => Color.FromRgb(211,63,65),
            "Near" or "Pending" => Color.FromRgb(227,139,34),
            "NoMinimum" or "Last" => Color.FromRgb(145,98,194), _ => Color.FromRgb(56,141,211)
        };
        if (card.RenderTransform is not TransformGroup { Children.Count: 2 })
        {
            var zoom = new ScaleTransform();
            var lift = new TranslateTransform();
            card.RenderTransformOrigin = new Point(.5,.5);
            card.RenderTransform = new TransformGroup { Children = { zoom, lift } };
            var digits = new ScaleTransform();
            number.RenderTransformOrigin = new Point(0,.5);
            number.RenderTransform = digits;
            var shine = new RadialGradientBrush(Color.FromArgb(65,255,255,255),Color.FromArgb(0,255,255,255)) { RadiusX=.66, RadiusY=.75 };
            var highlight = new Border { IsHitTestVisible=false, Margin=new Thickness(-12), CornerRadius=card.CornerRadius,
                Background=shine, Opacity=0, BorderBrush=new SolidColorBrush(accent), BorderThickness=new Thickness(1.5) };
            Grid.SetRowSpan(highlight,2);
            grid.Children.Add(highlight);
            var glow = new System.Windows.Media.Effects.DropShadowEffect { Color=accent, ShadowDepth=2, BlurRadius=16, Opacity=0 };
            highlight.Effect=glow;
            void Hover(bool over)
            {
                Panel.SetZIndex(button,over ? 1 : 0);
                int ms=over ? 250 : 200;
                Tween(highlight,OpacityProperty,over ? 1 : 0,ms);
                Tween(glow,System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,over ? .55 : 0,ms);
                if (!Animated) return;
                Tween(zoom,ScaleTransform.ScaleXProperty,over ? 1.025 : 1,ms);
                Tween(zoom,ScaleTransform.ScaleYProperty,over ? 1.025 : 1,ms);
                Tween(digits,ScaleTransform.ScaleXProperty,over ? 1.05 : 1,ms);
                Tween(digits,ScaleTransform.ScaleYProperty,over ? 1.05 : 1,ms);
                Tween(lift,TranslateTransform.YProperty,over ? -4 : 0,ms);
                if (over) lift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(0,-4,TimeSpan.FromMilliseconds(ms))
                    { EasingFunction=new BackEase { Amplitude=.25,EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop });
            }
            button.MouseEnter += (_,_) => Hover(true);
            button.MouseLeave += (_,_) => Hover(false);
            button.Unloaded += (_,_) => Hover(false);
            button.MouseMove += (_,args) =>
            {
                if (!Animated || highlight.ActualWidth<=0 || highlight.ActualHeight<=0) return;
                var p=args.GetPosition(highlight);
                shine.Center=shine.GradientOrigin=new Point(p.X/highlight.ActualWidth,p.Y/highlight.ActualHeight);
            };
            number.TargetUpdated += (_,_) =>
            {
                if (button.IsLoaded) UpdateCard(button,number,key);
            };
        }
        UpdateCard(button,number,key);
    }

    private void UpdateCard(Button button, TextBlock number, string key)
    {
        var value=number.GetAnimationBaseValue(TextBlock.TextProperty) as string;
        if (string.IsNullOrWhiteSpace(value)) return;
        bool first=!_cardValues.TryGetValue(key,out var previous);
        if (previous==value) return;
        _cardValues[key]=value;
        number.BeginAnimation(TextBlock.TextProperty,null);
        if (!Animated) return;
        if (!first)
        {
            if (button.Content is Border { Child: Grid grid } && grid.Children.Count>2 && !button.IsMouseOver)
                grid.Children[2].BeginAnimation(OpacityProperty,new DoubleAnimation(0,.85,TimeSpan.FromMilliseconds(220))
                    { AutoReverse=true,FillBehavior=FillBehavior.Stop });
            return;
        }
        int index=(button.Parent as Panel)?.Children.IndexOf(button) ?? 0;
        var delay=TimeSpan.FromMilliseconds(Math.Max(0,index)*40);
        button.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(300))
            { BeginTime=delay, FillBehavior=FillBehavior.Stop, EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut } });
        if (!int.TryParse(value,out var count) || count<=0) return;
        var frames=new StringAnimationUsingKeyFrames { Duration=TimeSpan.FromMilliseconds(550),BeginTime=delay,FillBehavior=FillBehavior.Stop };
        int steps=Math.Min(count,25);
        for(int i=0;i<=steps;i++) frames.KeyFrames.Add(new DiscreteStringKeyFrame(
            ((long)count*i/steps).ToString(),KeyTime.FromPercent((double)i/steps)));
        number.BeginAnimation(TextBlock.TextProperty,frames);
    }

    private async void LastReceipt_Click(object sender,RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: StanjeViewModel vm } button) return;
        var day=vm.PoslednjaNarudzbina;
        button.IsEnabled=false;
        try
        {
            var rows=(await _inventory.GetTransactionsAsync()).Where(t=>t.Tip==TransactionType.Ulaz &&
                day.Length==10 && t.Datum.StartsWith(day,StringComparison.Ordinal)).OrderByDescending(t=>t.Datum)
                .Select(t=>new { Vreme=t.Datum.Length>=16 ? t.Datum.Substring(11,5) : "", Materijal=t.Materijal,
                    Nijansa=t.Nijansa, Količina=t.Kolicina, JM=t.Jedinica, Dobavljač=t.Dobavljac }).ToList();
            if (rows.Count==0) { MessageBox.Show(this,"Nema evidentiranog prijema za prikaz.","Poslednji prijem"); return; }
            var table=new DataGrid { IsReadOnly=true, CanUserAddRows=false, ItemsSource=rows, Margin=new Thickness(14),
                AutoGenerateColumns=true,ColumnWidth=new DataGridLength(1,DataGridLengthUnitType.Star),MinColumnWidth=82 };
            var window=new Window { Owner=this,Title="Prijemi • "+day,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(860,ActualWidth),Height=Math.Min(450,ActualHeight),Content=table,Background=Background };
            window.PreviewKeyDown += (_,args)=> { if(args.Key==Key.Escape) window.Close(); };
            window.ShowDialog();
        }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"Prijem nije učitan"); }
        finally { button.IsEnabled=true; }
    }

    private void MainContentHost_Loaded(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(_themeManager.ApplyThemeToTree, DispatcherPriority.Loaded);
    }

    private bool _menuHidden;
    private readonly Button _pinMenu = new() { Height = 44, Margin = new Thickness(0,0,0,12), Cursor = Cursors.Hand };
    private readonly Border _pill = new() { Height = 48, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, RenderTransformOrigin = new Point(.5,.5) };
    private readonly ScaleTransform _drop = new();
    private readonly ScaleTransform _hover = new();
    private readonly TranslateTransform _slide = new();
    private int _lastMenuIndex = -1;
    private bool Animated => SystemParameters.ClientAreaAnimation && !PreviewUiCheck;
    private static readonly TimeSpan SpringTime = TimeSpan.FromMilliseconds(550);

    private sealed class SpringCurve : EasingFunctionBase
    {
        protected override double EaseInCore(double time)
        {
            static double Curve(double t, double a, double b) => 3*(1-t)*(1-t)*t*a + 3*(1-t)*t*t*b + t*t*t;
            double low = 0, high = 1;
            for (int i = 0; i < 24; i++)
            {
                double mid = (low + high) / 2;
                if (Curve(mid, .34, .5) < time) low = mid; else high = mid;
            }
            return Curve(low, 1.45, 1);
        }
        protected override Freezable CreateInstanceCore() => new SpringCurve();
    }

    private static void Bounce(ScaleTransform scale, double rest, double peak, bool moving)
    {
        void Run(DependencyProperty property, double first, double second)
        {
            var frames = new DoubleAnimationUsingKeyFrames { Duration = SpringTime, FillBehavior = FillBehavior.Stop };
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            foreach (var (value, at) in new[] { (first,.35), (second,.7), (rest,1d) })
                frames.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromPercent(at), ease));
            scale.SetValue(property, rest);
            scale.BeginAnimation(property, frames);
        }
        Run(ScaleTransform.ScaleYProperty, peak, moving ? .9 : .92);
        Run(ScaleTransform.ScaleXProperty, moving ? .9 : .92, moving ? 1.04 : 1.06);
    }

    private void Tween(IAnimatable target, DependencyProperty property, double value, int ms)
    {
        var obj = (DependencyObject)target;
        var from = (double)obj.GetValue(property);
        target.BeginAnimation(property, null);
        obj.SetValue(property, value);
        if (Animated && double.IsFinite(from) && from != value)
            target.BeginAnimation(property, new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(ms))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    private void ResizeTile(Border tile, Thickness margin, double height, bool popped)
    {
        var from = tile.Margin;
        tile.BeginAnimation(MarginProperty, null);
        tile.Margin = margin;
        if (Animated && from != margin)
            tile.BeginAnimation(MarginProperty, new ThicknessAnimation(from, margin, popped ? SpringTime : TimeSpan.FromMilliseconds(300))
                { EasingFunction = popped ? new SpringCurve { EasingMode = EasingMode.EaseIn } : new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        tile.CornerRadius = new CornerRadius(height/2);
        Tween(tile, HeightProperty, height, 300);
    }

    private static System.Windows.Shapes.Path MenuIcon(string path)
    {
        var icon = new System.Windows.Shapes.Path { Data = Geometry.Parse(path), Width = 24, Height = 24, StrokeThickness = 1.7,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ThemeSidebarTextBrush");
        return icon;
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
        Panel.SetZIndex(_menuPanel, 5);
        Grid.SetColumnSpan(_menuPanel, 3);
        _menuPanel.HorizontalAlignment = HorizontalAlignment.Left;
        _menuPanel.CornerRadius = new CornerRadius(30);
        _menuPanel.Margin = new Thickness(8);
        _menuPanel.Padding = new Thickness(10);
        dock.Children.RemoveAt(0);
        DockPanel.SetDock(_pinMenu, Dock.Top);
        _pinMenu.SetResourceReference(BackgroundProperty, "ThemeSidebarTileBrush");
        _pinMenu.SetResourceReference(ForegroundProperty, "ThemeSidebarTextBrush");
        _pinMenu.Padding = new Thickness(0);
        _pinMenu.Click += ToggleSidebar_Click;
        dock.Children.Insert(0, _pinMenu);
        dock.Children.Remove(SidebarNavigationList);
        var layer = new Grid();
        _pill.RenderTransform = new TransformGroup { Children = { _drop, _hover, _slide } };
        layer.Children.Add(_pill);
        layer.Children.Add(SidebarNavigationList);
        dock.Children.Add(layer);
        // Only the tiles should intercept clicks over the data area.
        SidebarNavigationList.Template = new ControlTemplate(typeof(ListBox)) { VisualTree = new FrameworkElementFactory(typeof(ItemsPresenter)) };
        SidebarNavigationList.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(StackPanel)));
        SidebarNavigationList.Background = null;
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(HeightProperty, MenuStep));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = presenter }));
        SidebarNavigationList.ItemContainerStyle = style;
        SidebarColumn.MinWidth = 0;
        if (!PreviewUiCheck) _sidebarExpanded = false;
        _hideMenu.ToolTip = "Potpuno sakrij bočni meni";
        _hideMenu.Cursor = Cursors.Hand;
        _hideMenu.Click += (_, _) => { _menuHidden = true; ApplyMenu(true); };
        _switchTheme.Click += ToggleTheme_Click;
        _switchTheme.ToolTip = "Promeni temu";
        foreach (var action in new[] { _switchTheme, _hideMenu })
        {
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
        ((StackPanel)SidebarBackupInfo.Parent).Children.Insert(0, _quickActions);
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
        SidebarColumn.Width = new GridLength(_menuHidden ? 0 : _sidebarExpanded ? 216 : 100);
        SidebarToggleButton.Visibility = _menuHidden ? Visibility.Visible : Visibility.Collapsed;
        ((Grid)_menuPanel.Parent).ColumnDefinitions[1].Width = new GridLength(_menuHidden ? 34 : 0);
        _menuPanel.ClipToBounds = _menuHidden;
        SidebarNavigationList.Margin = new Thickness(0,0,_sidebarExpanded ? 0 : -160,0);
        var panel = _menuPanel;
        var width = _menuHidden ? 0d : _sidebarExpanded ? 196d : 80d;
        var start = panel.Width;
        var alpha = panel.Opacity;
        panel.BeginAnimation(WidthProperty, null);
        panel.BeginAnimation(OpacityProperty, null);
        panel.Width = width;
        panel.Opacity = _menuHidden ? 0 : 1;
        panel.IsEnabled = panel.IsHitTestVisible = !_menuHidden;
        if (_menuHidden) SidebarToggleButton.Focus();
        SidebarToggleButton.Content = !_menuHidden && _sidebarExpanded ? "‹" : "›";
        SidebarToggleButton.ToolTip = _menuHidden ? "Prikaži bočni meni" : _sidebarExpanded ? "Skupi bočni meni" : "Proširi bočni meni";
        System.Windows.Automation.AutomationProperties.SetName(SidebarToggleButton, SidebarToggleButton.ToolTip.ToString()!);
        _quickActions.Columns = _sidebarExpanded ? 2 : 1;
        _hideMenu.Content = MenuIcon("M3,4 H21 V20 H3 Z M9,4 V20 M16,9 L13,12 16,15");
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(MenuIcon("M17,6 L11,12 17,18 M11,6 L5,12 11,18"));
        if (_sidebarExpanded) header.Children.Add(new TextBlock { Text = "Inventar", FontSize = 16, Margin = new Thickness(10,0,0,0), VerticalAlignment = VerticalAlignment.Center });
        else header.RenderTransform = new ScaleTransform(-1,1,12,12);
        _pinMenu.Content = header;
        _pinMenu.ToolTip = _sidebarExpanded ? "Otkači meni" : "Zakači meni da ostane otvoren";
        System.Windows.Automation.AutomationProperties.SetName(_pinMenu, (string)_pinMenu.ToolTip);
        StyleMenuItems();
        UpdateThemeToggleContent();
        if (!animate || !SystemParameters.ClientAreaAnimation || PreviewUiCheck) return;
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
        panel.BeginAnimation(WidthProperty, new DoubleAnimation(start, width, TimeSpan.FromMilliseconds(400)) { EasingFunction = easing, FillBehavior = FillBehavior.Stop });
        panel.BeginAnimation(OpacityProperty, new DoubleAnimation(alpha, panel.Opacity, TimeSpan.FromMilliseconds(260)) { FillBehavior = FillBehavior.Stop });
    }

    private void StyleMenuItems()
    {
        var dark = _themeManager.IsDarkTheme;
        _pill.Visibility = SidebarNavigationList.SelectedIndex < 0 ? Visibility.Hidden : Visibility.Visible;
        for (int i = 0; i < SidebarNavigationList.Items.Count; i++)
        {
            if (SidebarNavigationList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container) continue;
            var tile = FindVisualChild<Border>(container, "NavTile");
            var title = FindVisualChild<TextBlock>(container, "NavTitleText");
            if (tile == null || title == null) continue;
            var fullName = container.DataContext?.GetType().GetProperty("Title")?.GetValue(container.DataContext)?.ToString() ?? title.Text;
            var parts = fullName.Split(' ', 2);
            System.Windows.Automation.AutomationProperties.SetName(container, parts[^1]);
            var active = container.IsSelected;
            var popped = !_sidebarExpanded && !_menuHidden && !PreviewUiCheck && tile.IsMouseOver;
            var open = popped || _sidebarExpanded;
            var accent = i % 3 == 0 ? Color.FromRgb(79,111,168) : i % 3 == 1 ? Color.FromRgb(75,127,158) : Color.FromRgb(67,133,128);
            var path = parts[0] switch
            {
                "🧭" or "📊" => "M4,12 H8 V20 H4 Z M10,4 H14 V20 H10 Z M16,9 H20 V20 H16 Z",
                "📋" => "M9,5 H5 V21 H19 V5 H15 M9,3 H15 V7 H9 Z M9,12 H15 M9,16 H15",
                "📦" => "M12,3 L21,7.5 V16.5 L12,21 3,16.5 V7.5 Z M3,7.5 L12,12 21,7.5 M12,12 V21",
                "🛒" => "M3,4 H6 L8,15 H18 L21,7 H7 M9,19 A1,1 0 1 0 11,19 A1,1 0 1 0 9,19 M16,19 A1,1 0 1 0 18,19 A1,1 0 1 0 16,19",
                _ => "M3,10 L12,3 21,10 V21 H15 V14 H9 V21 H3 Z"
            };
            if (tile.Child == title)
            {
                tile.Child = null;
                var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var symbol = MenuIcon(path);
                stack.Children.Add(symbol);
                stack.Children.Add(title);
                tile.Child = stack;
                var zoom = new ScaleTransform();
                var shift = new TranslateTransform();
                tile.RenderTransformOrigin = new Point(.5,.5);
                tile.RenderTransform = zoom;
                symbol.RenderTransform = shift;
                void Hover(bool over)
                {
                    var scale = over ? 1.04 : 1;
                    Tween(zoom, ScaleTransform.ScaleXProperty, scale, 140);
                    Tween(zoom, ScaleTransform.ScaleYProperty, scale, 140);
                    Tween(shift, TranslateTransform.XProperty, over ? 3 : 0, 180);
                    StyleMenuItems();
                    if (!over || _sidebarExpanded || _menuHidden || !Animated) return;
                    Bounce(zoom, 1.04, 1.22, false);
                    if (container.IsSelected) Bounce(_drop, 1, 1.22, false);
                    title.BeginAnimation(OpacityProperty, new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(300)) { FillBehavior = FillBehavior.Stop });
                }
                tile.MouseEnter += (_,_) => Hover(true);
                tile.MouseLeave += (_,_) => Hover(false);
            }
            if (tile.Child is not StackPanel content) continue;
            var icon = (System.Windows.Shapes.Path)content.Children[0];
            icon.Width = icon.Height = active ? 26 : 24;
            icon.Fill = new SolidColorBrush(Color.FromArgb(46,accent.R,accent.G,accent.B));
            content.HorizontalAlignment = open ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            title.Text = parts[^1];
            title.Margin = new Thickness(8,0,0,0);
            title.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            title.FontSize = active ? 16 : 13;
            title.MaxWidth = popped ? 150 : active ? 118 : 106;
            title.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSidebarTextBrush");
            tile.Padding = open ? new Thickness(active ? 14 : 10,0,4,0) : new Thickness(0);
            var surface = (_menuPanel.Background as SolidColorBrush)?.Color ?? (dark ? Colors.Black : Colors.White);
            byte Mix(byte a, byte s) => (byte)(s + (a-s)*(active ? .45 : .3));
            var tint = popped ? Color.FromArgb(235,Mix(accent.R,surface.R),Mix(accent.G,surface.G),Mix(accent.B,surface.B)) :
                Color.FromArgb((byte)(active ? (dark ? 164 : 66) : tile.IsMouseOver ? 70 : (dark ? 55 : 23)),accent.R,accent.G,accent.B);
            tile.Background = active ? Brushes.Transparent : new SolidColorBrush(tint);
            var margin = popped ? new Thickness(3,0,2,0) : !_sidebarExpanded ? new Thickness(3,0,161,0) : active ? new Thickness(0) : new Thickness(10,0,10,0);
            var height = active && open ? 58d : 48d;
            ResizeTile(tile, margin, height, popped);
            if (!active) continue;
            ResizeTile(_pill, new Thickness(margin.Left,(MenuStep-height)/2,margin.Right - (_sidebarExpanded ? 0 : 160),0),height,popped);
            byte Light(byte c) => (byte)(c + (255-c)*.4);
            _pill.Background = new LinearGradientBrush(Color.FromArgb(tint.A, Light(tint.R),Light(tint.G),Light(tint.B)),tint,90);
            _pill.BorderThickness = new Thickness(1);
            _pill.BorderBrush = new LinearGradientBrush(Color.FromArgb(210,255,255,255),Color.FromArgb(60,255,255,255),90);
            _pill.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = accent, BlurRadius = 16, ShadowDepth = 0, Opacity = .28 };
            Tween(_hover, ScaleTransform.ScaleXProperty, tile.IsMouseOver ? 1.04 : 1, 140);
            Tween(_hover, ScaleTransform.ScaleYProperty, tile.IsMouseOver ? 1.04 : 1, 140);
            if (i == _lastMenuIndex) continue;
            var old = _lastMenuIndex;
            _lastMenuIndex = i;
            double from = _slide.Y;
            _slide.BeginAnimation(TranslateTransform.YProperty,null);
            _slide.Y = MenuStep * i;
            if (old < 0 || !Animated) continue;
            _slide.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(from,_slide.Y,SpringTime)
                { EasingFunction = new SpringCurve { EasingMode = EasingMode.EaseIn }, FillBehavior = FillBehavior.Stop });
            Bounce(_drop,1,1+Math.Min(.6, Math.Abs(i-old)*.25),true);
        }
    }

    private void UpdateThemeToggleContent()
    {
        _switchTheme.Content = MenuIcon(_themeManager?.IsDarkTheme == true ? "M8,12 A4,4 0 1 0 16,12 A4,4 0 1 0 8,12 M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M5,19 L6.5,17.5 M17.5,6.5 L19,5" : "M12,3 C10,8 14,14 21,12 C20,24 3,23 3,12 C3,7 7,3 12,3 Z");
        if (_menuPanel != null) Dispatcher.InvokeAsync(StyleMenuItems, DispatcherPriority.Background);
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
