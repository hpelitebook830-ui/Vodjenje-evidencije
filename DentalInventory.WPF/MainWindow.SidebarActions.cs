using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IconPath = System.Windows.Shapes.Path;
using DentalInventory.WPF.Controls;

namespace DentalInventory.WPF;

public partial class MainWindow
{
    private sealed record SidebarActionVisual(Button Button, FrameworkElement Icon, TextBlock Label,
        StackPanel Content, bool IsPin, bool IsRestore);

    private SidebarActionVisual[] _sidebarActions = [];
    private SidebarActionVisual _pinAction = null!;
    private SidebarActionVisual _themeAction = null!;
    private SidebarActionVisual _hideAction = null!;
    private SidebarActionVisual _restoreAction = null!;

    private string _restoreDirection = "›";
    internal string SidebarToggleDirection => _restoreDirection;

    private void InitializeSidebarActions()
    {
        _pinAction = CreateSidebarAction(_pinMenu, MenuIcon("M17,6 L11,12 17,18 M11,6 L5,12 11,18"), isPin: true);
        _themeAction = CreateSidebarAction(_switchTheme, MenuIcon("M3,12 H21"));
        _hideAction = CreateSidebarAction(_hideMenu, MenuIcon("M3,4 H21 V20 H3 Z M9,4 V20 M16,9 L13,12 16,15"));
        _sidebarActions = [_pinAction, _themeAction, _hideAction];

        // Restore is a matching circle, not the former narrow rectangular grip.
        Grid.SetColumnSpan(SidebarToggleButton, 2);
        Panel.SetZIndex(SidebarToggleButton, 6);
        _restoreAction = CreateSidebarAction(SidebarToggleButton, MenuIcon("M9,6 L15,12 9,18"), isRestore: true);
    }

    private SidebarActionVisual CreateSidebarAction(Button button, FrameworkElement icon,
        bool isPin = false, bool isRestore = false)
    {
        button.Tag = "NoTheme";
        button.Template = (ControlTemplate)FindResource("SidebarCapsule");
        button.Height = SidebarSize;
        button.BorderThickness = new Thickness(0);
        button.SetResourceReference(Control.ForegroundProperty, "ThemeSidebarTextBrush");
        var label = new TextBlock
        {
            Tag = "NoTheme",
            Visibility = Visibility.Collapsed,
            FontSize = 13,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSidebarTextBrush");

        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(icon);
        content.Children.Add(label);
        button.Content = content;

        var action = new SidebarActionVisual(button, icon, label, content, isPin, isRestore);
        SidebarHoverMotion.Attach(button, icon, label, () => Animated,
            () => isRestore ? _menuHidden : !_sidebarExpanded && !_menuHidden,
            StyleSidebarActions, listenToMouse: !PreviewUiCheck);
        return action;
    }

    private void SetRestoreDirection(string direction)
    {
        _restoreDirection = direction;
        ((IconPath)_restoreAction.Icon).Data = Geometry.Parse(direction == "›" ? "M9,6 L15,12 9,18" : "M15,6 L9,12 15,18");
    }

    private void StyleSidebarActions()
    {
        if (_sidebarActions.Length == 0 || _restoreAction == null) return;

        var dark = _themeManager.IsDarkTheme;
        ((IconPath)_pinAction.Icon).Data = Geometry.Parse(_sidebarExpanded
            ? "M17,6 L11,12 17,18 M11,6 L5,12 11,18"
            : "M7,6 L13,12 7,18 M13,6 L19,12 13,18");

        ((IconPath)_themeAction.Icon).Data = Geometry.Parse(dark
            ? "M8,12 A4,4 0 1 0 16,12 A4,4 0 1 0 8,12 M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M5,19 L6.5,17.5 M17.5,6.5 L19,5"
            : "M12,3 C10,8 14,14 21,12 C20,24 3,23 3,12 C3,7 7,3 12,3 Z");

        _pinAction.Label.Text = _sidebarExpanded ? "Inventar" : "Zakači meni";
        _themeAction.Label.Text = dark ? "Svetla tema" : "Tamna tema";
        _hideAction.Label.Text = "Sakrij meni";
        _restoreAction.Label.Text = "Prikaži bočni meni";

        foreach (var action in _sidebarActions)
            StyleSidebarAction(action);
        StyleSidebarAction(_restoreAction);
    }

    private void StyleSidebarAction(SidebarActionVisual action)
    {
        var button = action.Button;
        var motion = SidebarHoverMotion.For(button)!;
        var popped = motion.IsPopped;
        var pinnedLabel = action.IsPin && _sidebarExpanded && !_menuHidden;
        action.Label.Visibility = popped || pinnedLabel ? Visibility.Visible : Visibility.Collapsed;
        action.Label.FontSize = pinnedLabel ? 16 : 13;
        action.Label.Margin = new Thickness(pinnedLabel ? 10 : 8, 0, 0, 0);
        ToolTipService.SetIsEnabled(button, !popped);
        button.HorizontalContentAlignment = popped ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        action.Content.Margin = new Thickness(popped ? 12 : 0, 0, 0, 0);

        if (action.IsRestore)
        {
            var width = popped ? SidebarOpenedWidth : SidebarSize;
            if (!Animated || !Equals(button.GetAnimationBaseValue(WidthProperty), width))
                SidebarHoverMotion.AnimateDouble(button, WidthProperty, width,
                    SidebarHoverMotion.CloseMilliseconds, Animated, spring: popped);
        }
        else
        {
            // The compact dock has a 60 px content column; 6 px insets yield
            // a 48 px circle. Only the trailing inset moves during the hover.
            var top = action.IsPin ? 0 : 3;
            var bottom = action.IsPin ? 12 : 5;
            var side = _sidebarExpanded ? 0 : SidebarInset;
            button.HorizontalAlignment = _sidebarExpanded && !action.IsPin
                ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            button.Width = _sidebarExpanded && !action.IsPin ? SidebarSize : double.NaN;
            var margin = new Thickness(side, top, side - (popped ? SidebarExtension : 0), bottom);
            SidebarHoverMotion.AnimateMargin(button, margin, popped, Animated);
        }

        if (popped)
        {
            var surface = (_menuPanel.Background as SolidColorBrush)?.Color
                ?? (_themeManager.IsDarkTheme ? Colors.Black : Colors.White);
            var accent = Color.FromRgb(79, 111, 168);
            byte Mix(byte a, byte s) => (byte)(s + (a - s) * .3);
            button.Background = new SolidColorBrush(Color.FromArgb(235,
                Mix(accent.R, surface.R), Mix(accent.G, surface.G), Mix(accent.B, surface.B)));
        }
        else button.SetResourceReference(BackgroundProperty, "ThemeSidebarTileBrush");
    }

    // Exercised from the existing --catalog-check Windows integration path.
    // Real mouse events are disabled there; the same production state transition
    // is invoked deterministically with motion disabled, without changing data.
    private void VerifySidebarMotion(bool expanded)
    {
        StyleMenuItems();
        var surfaces = new List<(FrameworkElement Surface, FrameworkElement Label, bool PinnedLabel)>();
        for (int i = 0; i < SidebarNavigationList.Items.Count; i++)
        {
            if (SidebarNavigationList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container ||
                FindVisualChild<Border>(container, "NavTile") is not Border tile ||
                FindVisualChild<TextBlock>(container, "NavTitleText") is not TextBlock label)
                throw new InvalidDataException("Sidebar tile not generated");
            surfaces.Add((tile, label, true));
        }
        surfaces.AddRange(_sidebarActions.Select(action =>
            ((FrameworkElement)action.Button, (FrameworkElement)action.Label, action.IsPin)));

        var width = SidebarColumn.ActualWidth;
        foreach (var current in surfaces)
        {
            var motion = SidebarHoverMotion.For(current.Surface)
                ?? throw new InvalidDataException("Missing shared sidebar motion");
            var restWidth = current.Surface.ActualWidth;
            if (!expanded && (Math.Abs(restWidth - SidebarSize) > .5 ||
                Math.Abs(current.Surface.ActualHeight - SidebarSize) > .5))
                throw new InvalidDataException($"Compact sidebar geometry: {restWidth}x{current.Surface.ActualHeight}");
            var otherWidths = surfaces.ToDictionary(item => item.Surface, item => item.Surface.ActualWidth);
            motion.SetHovered(true);
            UpdateLayout();
            if (!expanded && (Math.Abs(current.Surface.ActualWidth - SidebarOpenedWidth) > .5 || Math.Abs(current.Surface.ActualHeight - SidebarSize) > .5))
                throw new InvalidDataException("Compact sidebar surface did not extend");
            if (!motion.MatchesImmediateState(true) || motion.IsPopped == expanded)
                throw new InvalidDataException("Sidebar hover or reduced-motion state");
            if (Math.Abs(width - SidebarColumn.ActualWidth) > .5)
                throw new InvalidDataException("Hover changed sidebar width");
            foreach (var other in surfaces)
            {
                var expected = expanded ? other.PinnedLabel : ReferenceEquals(other.Surface, current.Surface);
                if ((other.Label.Visibility == Visibility.Visible) != expected)
                    throw new InvalidDataException("Sidebar label visibility");
                if (!ReferenceEquals(other.Surface, current.Surface) &&
                    (SidebarHoverMotion.For(other.Surface)?.IsHovered != false ||
                    Math.Abs(other.Surface.ActualWidth - otherWidths[other.Surface]) > .5))
                    throw new InvalidDataException("Another sidebar item was expanded");
            }
            motion.SetHovered(false);
            UpdateLayout();
            if (!motion.MatchesImmediateState(false) || motion.IsPopped ||
                Math.Abs(current.Surface.ActualWidth - restWidth) > .5 ||
                (current.Label.Visibility == Visibility.Visible) != (expanded && current.PinnedLabel))
                throw new InvalidDataException("Sidebar hover did not reset");
        }
    }

    private void VerifyRestoreMotion()
    {
        var motion = SidebarHoverMotion.For(SidebarToggleButton)
            ?? throw new InvalidDataException("Missing restore motion");
        motion.SetHovered(true);
        UpdateLayout();
        if (!motion.MatchesImmediateState(true) || !motion.IsPopped ||
            Math.Abs(SidebarToggleButton.ActualWidth - SidebarOpenedWidth) > .5 || Math.Abs(SidebarToggleButton.ActualHeight - SidebarSize) > .5 || _restoreAction.Label.Visibility != Visibility.Visible ||
            SidebarColumn.ActualWidth > .5)
            throw new InvalidDataException("Hidden sidebar hover");
        motion.SetHovered(false);
        UpdateLayout();
        if (!motion.MatchesImmediateState(false) || SidebarToggleButton.Width != SidebarSize || SidebarToggleButton.Height != SidebarSize ||
            _restoreAction.Label.Visibility != Visibility.Collapsed)
            throw new InvalidDataException("Hidden sidebar hover did not reset");
    }
}
