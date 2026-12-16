using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OpenRevelare.Gui.Controls;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    public const double CropToolbarExpandedWidth = 144;
    private const double ToolbarToolAppliedWidth = 54;

    private readonly Transitions _cropToolbarTransitions = CreateToolbarWidthTransition();

    private static Transitions CreateToolbarWidthTransition() =>
    [
        new DoubleTransition
        {
            Property = WidthProperty,
            Duration = TimeSpan.FromMilliseconds(220),
            Easing = new CubicEaseOut(),
        },
    ];

    private bool HasAppliedCrop => Vm is { HasImage: true, CurrentCrop: not null };

    private void UpdateCropToolbar()
    {
        bool editing = _mode == SampleMode.Crop;
        CropToolbarControl.Transitions = SegmentedTrack.ReduceMotion() ? null : _cropToolbarTransitions;
        CropToolbarControl.Width = editing ? CropToolbarExpandedWidth : HasAppliedCrop ? ToolbarToolAppliedWidth : CropBtn.Width;
        CropPresetCombo.IsHitTestVisible = CropPresetCombo.Focusable = editing;
        UpdateCropToolbarContents();
    }

    private void UpdateCropToolbarContents()
    {
        bool editing = _mode == SampleMode.Crop;
        bool showRatio = editing || CropToolbarControl.Bounds.Width > ToolbarToolAppliedWidth + 0.5;
        bool applied = !showRatio && HasAppliedCrop;
        CropToolbarControl.Classes.Set("toolEditing", showRatio);
        CropToolbarControl.Classes.Set("toolApplied", applied);
        CropBtn.Classes.Set("active", showRatio || applied);
        CropPresetCombo.IsVisible = showRatio;
        ClearToolbarCropButton.IsVisible = applied;
    }

    private void OnClearCropClick(object? sender, RoutedEventArgs e)
    {
        if (_mode == SampleMode.Crop) ExitMode();
        if (Vm is not { CanAutoCrop: true } vm || vm.CurrentCrop is null) return;
        vm.ClearCrop();
        SyncCropPreset(vm);
        ResetZoom();
    }

    private void OnCropPresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingCropPreset || _mode != SampleMode.Crop || sender is not ComboBox combo) return;
        int index = combo.SelectedIndex;
        if (index < 0 || index >= CropAspects.Length) return;
        _cropAspect = CropAspects[index];
        if (_cropAspect.HasValue) ReseedCropDraftFromCurrent();
        else RenderCropFrame();
    }

    private void OnCropPresetClosed(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (_mode == SampleMode.Crop && !CropPresetCombo.IsDropDownOpen) Overlay.Focus();
    });
}
