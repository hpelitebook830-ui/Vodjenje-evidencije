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
        StackPanel Content, Thickness RestMargin, bool IsPin, bool IsRestore);

    private SidebarActionVisual[] _sidebarActions = [];
    private SidebarActionVisual _pinAction = null!;
    private SidebarActionVisual _themeAction = null!;
    private SidebarActionVisual _hideAction = null!;
    private SidebarActionVisual _restoreAction = null!;

    // The existing direction glyph is intentionally retained.
    internal string SidebarToggleDirection => (_restoreAction.Icon as TextBlock)?.Text ?? "";

    private void InitializeSidebarActions()
    {
        _pinAction = CreateSidebarAction(_pinMenu, MenuIcon("M17,6 L11,12 17,18 M11,6 L5,12 11,18"), isPin: true);
        _themeAction = CreateSidebarAction(_switchTheme, MenuIcon("M3,12 H21"));
        _hideAction = CreateSidebarAction(_hideMenu, MenuIcon("M3,4 H21 V20 H3 Z M9,4 V20 M16,9 L13,12 16,15"));
        _sidebarActions = [_pinAction, _themeAction, _hideAction];

        // Keep the collapsed grip's existing 22x40 size and visual direction.
        // Anchor it at the same left edge; only the hovered width overlaps content.
        Grid.SetColumnSpan(SidebarToggleButton, 2);
        Panel.SetZIndex(SidebarToggleButton, 6);
        SidebarToggleButton.HorizontalAlignment = HorizontalAlignment.Left;
        SidebarToggleButton.Margin = new Thickness(6, 12, 2, 0);

        var glyph = new TextBlock
        {
            Text = "›",
            FontSize = SidebarToggleButton.FontSize,
            FontWeight = SidebarToggleButton.FontWeight,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = "NoTheme"
        };
        glyph.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Control.Foreground))
            { Source = SidebarToggleButton });
        _restoreAction = CreateSidebarAction(SidebarToggleButton, glyph, isRestore: true);
    }

    private SidebarActionVisual CreateSidebarAction(Button button, FrameworkElement icon,
        bool isPin = false, bool isRestore = false)
    {
        button.Tag = "NoTheme";
        var label = new TextBlock
        {
            Tag = "NoTheme",
            Visibility = Visibility.Collapsed,
            FontSize = 13,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        if (isRestore)
            label.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Control.Foreground))
                { Source = button });
        else
            label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSidebarTextBrush");

        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(icon);
        content.Children.Add(label);
        button.Content = content;

        var action = new SidebarActionVisual(button, icon, label, content, button.Margin, isPin, isRestore);
        SidebarHoverMotion.Attach(button, icon, label, () => Animated,
            () => isRestore ? _menuHidden : !_sidebarExpanded && !_menuHidden,
            StyleSidebarActions, listenToMouse: !PreviewUiCheck);
        return action;
    }

    private void SetRestoreDirection(string direction)
    {
        ((TextBlock)_restoreAction.Icon).Text = direction;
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
        action.Content.Margin = new Thickness(popped ? action.IsRestore ? 6 : action.IsPin ? 18 : 14 : 0, 0, 0, 0);

        if (action.IsRestore)
        {
            const double expandedWidth = 180;
            var width = popped ? expandedWidth : 22d;
            if (!Animated || !Equals(button.GetAnimationBaseValue(WidthProperty), width))
                SidebarHoverMotion.AnimateDouble(button, WidthProperty, width,
                    SidebarHoverMotion.CloseMilliseconds, Animated, spring: popped);
            return;
        }

        // The dock/UniformGrid retains its established width and row sizes.
        // Negative trailing margin allows just this button to extend over content.
        var rest = action.RestMargin;
        var margin = popped ? new Thickness(rest.Left, rest.Top, rest.Right - 160, rest.Bottom) : rest;
        SidebarHoverMotion.AnimateMargin(button, margin, popped, Animated);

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
            var otherWidths = surfaces.ToDictionary(item => item.Surface, item => item.Surface.ActualWidth);
            motion.SetHovered(true);
            UpdateLayout();
            if (!expanded && current.Surface.ActualWidth <= restWidth + 80)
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
            SidebarToggleButton.ActualWidth <= 22 || _restoreAction.Label.Visibility != Visibility.Visible ||
            SidebarColumn.ActualWidth > .5)
            throw new InvalidDataException("Hidden sidebar hover");
        motion.SetHovered(false);
        UpdateLayout();
        if (!motion.MatchesImmediateState(false) || SidebarToggleButton.Width != 22 ||
            _restoreAction.Label.Visibility != Visibility.Collapsed)
            throw new InvalidDataException("Hidden sidebar hover did not reset");
    }
}
