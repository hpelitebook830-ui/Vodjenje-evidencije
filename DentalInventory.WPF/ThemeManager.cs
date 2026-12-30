using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DentalInventory.Infrastructure.Json;

namespace DentalInventory.WPF;

public sealed class ThemeManager
{
    private static readonly ConditionalWeakTable<Window, ThemeManager> Managers = new();
    static ThemeManager() => EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
        new RoutedEventHandler(FrameworkElement_Loaded), true);
    private readonly Window _window;
    private readonly Action? _updateToggleContent;
    private readonly string _themeFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DentalInventory", "theme.txt");
    private bool _isDarkTheme;
    public bool IsDarkTheme => _isDarkTheme;

    public ThemeManager(Window window, Action? updateToggleContent = null)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _updateToggleContent = updateToggleContent;
        _isDarkTheme = File.Exists(_themeFile) && File.ReadAllText(_themeFile).Trim().Equals("dark", StringComparison.OrdinalIgnoreCase);
        Managers.Remove(window);
        Managers.Add(window, this);
    }

    private static void FrameworkElement_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && !IsThemeExcluded(element)
            && Window.GetWindow(element) is Window window && Managers.TryGetValue(window, out var manager))
            manager.ApplyThemeElement(element);
    }

    private static bool IsThemeExcluded(DependencyObject node)
    {
        DependencyObject? current = node;
        while (current != null)
        {
            if (current is CheckBox || current is FrameworkElement { Tag: "NoTheme" }) return true;
            if (current is Visual || current is System.Windows.Media.Media3D.Visual3D) current = VisualTreeHelper.GetParent(current);
            else current = LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    public void Toggle()
    {
        _isDarkTheme = !_isDarkTheme;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_themeFile)!);
            File.WriteAllText(_themeFile, _isDarkTheme ? "dark" : "light");
        }
        catch (Exception ex) { AppLogger.Log("Theme preference", ex); }
        ApplyThemeToTree();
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

    public void ApplyThemeToTree()
    {
        if (!_window.IsLoaded) return;

        _window.Background = Brush(_isDarkTheme ? "#0B1424" : "#F3F7FC");
        _window.Resources["ThemeSurfaceBrush"] = Brush(_isDarkTheme ? "#15263C" : "#FFFFFF");
        _window.Resources["ThemeFieldBrush"] = Brush(_isDarkTheme ? "#20334C" : "#F5F8FC");
        _window.Resources["ThemeTextBrush"] = Brush(_isDarkTheme ? "#E8EEF8" : "#172D47");
        _window.Resources["ThemeBorderBrush"] = Brush(_isDarkTheme ? "#344B68" : "#D8E2EF");
        _window.Resources["ThemeSelectionBrush"] = Brush(_isDarkTheme ? "#38BDF8" : "#1769C2");
        _window.Resources["ThemeSidebarBrush"] = Brush(_isDarkTheme ? "#101F33" : "#FFFFFF");
        _window.Resources["ThemeSidebarTileBrush"] = Brush(_isDarkTheme ? "#1B304A" : "#EEF4FC");
        _window.Resources["ThemeSidebarTextBrush"] = Brush(_isDarkTheme ? "#DCE8F8" : "#18314F");
        _window.Resources["ThemeFooterBrush"] = Brush(_isDarkTheme ? "#0C1B30" : "#183B63");
        _window.Resources["ThemeSelectedCellBrush"] = Brush(_isDarkTheme ? "#236B45" : "#D6F5D6");
        _window.Resources["ThemeSelectedCellBorderBrush"] = Brush(_isDarkTheme ? "#65D995" : "#7FBF7F");
        _window.Resources["ThemeMatrixAlternateCellBrush"] = Brush(_isDarkTheme ? "#22334B" : "#F9F9F9");
        _window.Resources["ThemeMatrixCellBorderBrush"] = Brush(_isDarkTheme ? "#3C506B" : "#E0E0E0");
        _window.Resources["ThemeTableAlternateBrush"] = Brush(_isDarkTheme ? "#233B55" : "#E8F1FA");
        _window.Resources["ThemeGlassBorderBrush"] = Brush(_isDarkTheme ? "#587795" : "#B8CDE2");
        _window.Resources["GlassBlueBrush"] = GlassGradient(_isDarkTheme ? "#29435F" : "#F8FBFF", _isDarkTheme ? "#1C3048" : "#DFECFA");
        _window.Resources["GlassGreenBrush"] = GlassGradient(_isDarkTheme ? "#24483B" : "#F7FCF8", _isDarkTheme ? "#1A342C" : "#DDEFE3");
        _window.Resources["GlassOrangeBrush"] = GlassGradient(_isDarkTheme ? "#4B3928" : "#FFFBF5", _isDarkTheme ? "#382A1E" : "#F8E7D2");
        _window.Resources["GlassRedBrush"] = GlassGradient(_isDarkTheme ? "#4A2D35" : "#FFF8F8", _isDarkTheme ? "#382129" : "#F2DDDF");
        _window.Resources["GlassPurpleBrush"] = GlassGradient(_isDarkTheme ? "#403451" : "#FCFAFF", _isDarkTheme ? "#30263F" : "#EAE1F5");
        _window.Resources["GlassNeutralBrush"] = GlassGradient(_isDarkTheme ? "#1C3048" : "#FFFFFF", _isDarkTheme ? "#14253A" : "#EAF1F8");

        _updateToggleContent?.Invoke();

        ApplyThemeRecursive(_window);
    }

    private void ApplyThemeRecursive(DependencyObject node)
    {
        ApplyThemeRecursive(node, new HashSet<DependencyObject>());
    }

    private void ApplyThemeRecursive(DependencyObject node, HashSet<DependencyObject> visited)
    {
        // CheckBox templates and explicitly self-themed controls (sidebar) own their
        // visual state. Dynamic resource colors still update when the theme changes.
        if (IsThemeExcluded(node)) return;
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
            && ReferenceEquals(bestPriceBorder.Style, _window.TryFindResource("BestPriceCell")))
            return;

        if (element is Border glassBorder && glassBorder.Tag is string glassTag
            && glassTag.StartsWith("Glass", StringComparison.Ordinal))
        {
            glassBorder.SetResourceReference(Border.BackgroundProperty, glassTag + "Brush");
            glassBorder.SetResourceReference(Border.BorderBrushProperty, "ThemeGlassBorderBrush");
            return;
        }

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
            // Keep stripes on the row layer so selection and cell highlights retain priority.
            dataGrid.AlternationCount = 2;
            dataGrid.SetResourceReference(DataGrid.RowBackgroundProperty, "ThemeSurfaceBrush");
            dataGrid.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, "ThemeTableAlternateBrush");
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

    private static LinearGradientBrush GlassGradient(string top, string bottom)
    {
        var brush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(top),
            (Color)ColorConverter.ConvertFromString(bottom),
            new Point(0, 0),
            new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Brush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }


}
