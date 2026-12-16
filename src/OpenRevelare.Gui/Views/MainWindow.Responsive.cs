using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private (int Mode, bool Rail)? _workspaceLayout;
    private bool _compactFilmRail;

    private void UpdateInspectorTabGeometry()
    {
        var reference = CreateRollButton.Bounds.Size;
        double stripWidth = InspectorTabs.Bounds.Width;
        if (reference.Width <= 0 || reference.Height <= 0 || stripWidth <= 0 || InspectorTabs.Items.Count == 0)
            return;

        double scale = stripWidth / InspectorTabs.Items.Count / reference.Width;
        double radius = CreateRollButton.CornerRadius.TopLeft * scale;
        InspectorTabs.Height = reference.Height * scale;
        InspectorTabs.CornerRadius = new CornerRadius(radius);
        InspectorTabsTrack.IndicatorCornerRadius = InspectorTabs.CornerRadius;
        InspectorTabsTrack.CornerRadius = new CornerRadius(radius + InspectorTabsTrack.Padding.Left);
    }

    private void OnNavigationToolbarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!OperatingSystem.IsMacOS() || WindowState == WindowState.FullScreen ||
            e.Source != NavigationToolbar || e.GetCurrentPoint(NavigationToolbar).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
            return;

        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            BeginMoveDrag(e);
        e.Handled = true;
    }

    private void OnCompactFilmRailClick(object? sender, RoutedEventArgs e)
    {
        _compactFilmRail = CompactFilmRailButton.IsChecked == true;
        UpdateWorkspaceLayout();
    }

    private void UpdatePreviewToolbarLayout()
    {
        // Only one tool expands at a time. Reserve space for the other tool's clear button too.
        double toolWidth = 288 + Math.Max(CropToolbarExpandedWidth, SplitToolbarExpandedWidth)
            + ToolbarToolAppliedWidth + 34 + (CompactFilmRailButton.IsVisible ? 90 : 0);
        double available = PreviewWorkspace.Bounds.Width - PreviewToolbar.Padding.Left - PreviewToolbar.Padding.Right;
        bool wrapCrop = available < toolWidth;
        PreviewToolArea.ColumnDefinitions[0].Width = wrapCrop ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Grid.SetColumn(CropSyncTools, wrapCrop ? 0 : 1);
        Grid.SetRow(CropSyncTools, wrapCrop ? 1 : 0);
        CropSyncTools.Margin = wrapCrop ? new Thickness(0, 2, 0, 0) : default;

    }

    private void UpdateWorkspaceLayout()
    {
        double width = Bounds.Width > 0 ? Bounds.Width : Width;
        bool shortWindow = (Bounds.Height > 0 ? Bounds.Height : Height) < 650;
        AnalysisPlotViewport.Height = shortWindow ? 112 : 188;
        int mode = width < 1000 ? 0 : width < 1240 ? 1 : 2;
        bool rail = mode != 0 || _compactFilmRail;
        CompactFilmRailButton.IsVisible = mode == 0;
        CompactFilmRailButton.IsChecked = _compactFilmRail;
        UpdatePreviewToolbarLayout();
        FilmRail.IsVisible = rail && Vm?.HasImage == true;
        FilmRailSplitter.IsVisible = rail;
        if (_workspaceLayout == (mode, rail)) return;
        _workspaceLayout = (mode, rail);
        bool compactMac = mode == 0 && OperatingSystem.IsMacOS();
        bool wrapNavigation = mode == 0 && !compactMac;
        NavigationBar.ColumnDefinitions = new ColumnDefinitions(mode == 0 ? "*,Auto" : "*,Auto,*");
        NavigationBar.RowDefinitions = new RowDefinitions(wrapNavigation ? "Auto,Auto" : "Auto");
        Grid.SetColumn(WorkspaceSwitcher, compactMac ? 0 : 1);
        WorkspaceSwitcher.Margin = compactMac ? new Thickness(76, 0, 0, 0) : default;
        Grid.SetRow(NavigationActions, wrapNavigation ? 1 : 0);
        Grid.SetColumn(NavigationActions, mode == 0 ? (compactMac ? 1 : 0) : 2);
        Grid.SetColumnSpan(NavigationActions, wrapNavigation ? 2 : 1);
        WorkspaceGrid.ColumnDefinitions = new ColumnDefinitions(mode switch
        {
            2 => "140,Auto,*,Auto,410",
            1 => "120,Auto,*,Auto,340",
            _ when rail => "120,Auto,*,Auto,320",
            _ => "0,0,*,Auto,320",
        });
        WorkspaceGrid.RowDefinitions = new RowDefinitions("*,Auto");
        WorkspaceGrid.ColumnDefinitions[0].MinWidth = rail ? 120 : 0;
        WorkspaceGrid.ColumnDefinitions[0].MaxWidth = rail ? 220 : 0;
        WorkspaceGrid.ColumnDefinitions[2].MinWidth = mode == 0 ? 260 : 400;
        WorkspaceGrid.ColumnDefinitions[4].MinWidth = mode == 2 ? 360 : 320;
        WorkspaceGrid.ColumnDefinitions[4].MaxWidth = mode == 2 ? 520 : 400;
        Grid.SetRow(InspectorWorkspace, 0);
        Grid.SetColumn(InspectorWorkspace, 4);
        Grid.SetRowSpan(FilmRail, 1);
        Grid.SetRowSpan(FilmRailSplitter, 1);
        InspectorWorkspace.Height = double.NaN;
        PreviewWorkspace.Height = double.NaN;
        FilmRail.Height = double.NaN;
        PreviewWorkspace.VerticalAlignment = VerticalAlignment.Stretch;
        InspectorWorkspace.VerticalAlignment = VerticalAlignment.Stretch;
        FilmRail.VerticalAlignment = VerticalAlignment.Stretch;
        InspectorSplitter.IsVisible = mode != 0;
        WorkspaceScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        WorkspaceScroll.Offset = default;
    }
}
