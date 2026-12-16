using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenRevelare.Core;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

/// <summary>
/// Collect source files and film type before the first render and automatic analysis.
/// </summary>
public partial class RollImportPanel : UserControl
{
    /// <summary>Scanner output — the inputs that may hold several negatives in one file and so
    /// go through the split pre-pass. Camera RAW is one frame per file and skips it.</summary>
    private static readonly HashSet<string> ScanExt = new(StringComparer.OrdinalIgnoreCase)
    { ".tif", ".tiff" };

    /// <summary>
    /// True when <paramref name="path"/> is scanner output rather than a camera RAW — i.e. a file
    /// that may hold a whole strip and so earns the split pre-pass.
    ///
    /// Extension settles it for TIFF, but <c>.fff</c> is written by BOTH a Flextight scanner and
    /// an Imacon digital back, and only one of those can hold several frames. That is the same
    /// split <see cref="RawDecode.IsRawExtension"/> already resolves by reading the file's
    /// photometric tag, so the answer is taken from there rather than decided a second time:
    /// whatever is NOT routed to LibRaw is, by definition, the scanner raster.
    /// </summary>
    public static bool IsScan(string path)
    {
        if (ScanExt.Contains(System.IO.Path.GetExtension(path))) return true;
        // A RAW extension that content-sniffing rejected as RAW is a scanner export (today only
        // .fff and Epson VueScan .dng reach this). Anything the decoder still claims is one frame per file.
        return RawDecode.HasRawExtension(path) && !RawDecode.IsRawExtension(path);
    }

    public ObservableCollection<string> Files { get; } = new();
    public bool AddToCurrent => CurrentRollChoice.IsChecked == true;
    internal bool CanImport => Files.Count > 0 && (AddToCurrent || !_rgbLight || _calValid);
    internal event Action? StateChanged;
    private Window Owner => (Window)TopLevel.GetTopLevel(this)!;

    private bool _calValid;
    private bool _rgbLight;

    public RollImportPanel() : this([], false) { }

    public RollImportPanel(IEnumerable<string> initialPaths, bool canAddToCurrent)
    {
        InitializeComponent();
        FolderPickerButton.IsVisible = !ImportSourcePicker.AllowsMixedSelection;
        RawFormatsHint.Text = string.Join(" · ", RawDecode.RawExtensions
            .OrderBy(extension => extension, StringComparer.Ordinal)
            .Select(extension => extension.ToUpperInvariant()));
        SetUpLensDetection();
        Files.CollectionChanged += (_, _) => NotifyStateChanged();
        DestinationRow.IsVisible = canAddToCurrent;
        foreach (string path in initialPaths.Distinct(OperatingSystem.IsWindows()
                     ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)) Files.Add(path);
    }

    internal void EnableDrop(Window window)
    {
        DragDrop.SetAllowDrop(window, true);
        window.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = IsEffectivelyEnabled && e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
            ImportFileHeader.Opacity = e.DragEffects == DragDropEffects.Copy ? 0.65 : 1;
            e.Handled = true;
        });
        window.AddHandler(DragDrop.DragLeaveEvent, (_, _) => ImportFileHeader.Opacity = 1);
        window.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            e.Handled = true;
            ImportFileHeader.Opacity = 1;
            if (!IsEffectivelyEnabled) return;
            var paths = e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() ?? Array.Empty<string>();
            await AddPathsAsync(paths);
        });
    }

    private void OnDestinationChanged(object? sender, RoutedEventArgs e)
    {
        if (CaptureLightOptions is null) return;
        CaptureLightOptions.IsVisible = !AddToCurrent;
        NotifyStateChanged();
        QueueLensDetection();
    }

    private async Task AddPathsAsync(IEnumerable<string> paths, bool replace = false)
    {
        var selection = await Task.Run(() => ImportFiles.Collect(paths));
        if (_lensClosed) return;
        if (replace && selection.Images.Length > 0) Files.Clear();
        var existing = new HashSet<string>(Files, OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string path in selection.Images)
            if (existing.Add(path)) Files.Add(path);
        if (selection.Rejected.Length + selection.Projects.Length > 0)
            await new InfoDialog(Loc.T("部分文件未加入"),
                Loc.T("支持相机 RAW、TIFF、FFF 和兼容的扫描 DNG。请从主窗口打开工程。") + "\n\n" +
                string.Join("\n", selection.Rejected.Concat(selection.Projects).Select(System.IO.Path.GetFileName)))
                .ShowDialog(Owner);
        else if (replace && selection.Images.Length == 0)
            await new InfoDialog(Loc.T("未找到可导入的底片"), Loc.T("支持相机 RAW、TIFF、FFF 和兼容的扫描 DNG。"))
                .ShowDialog(Owner);
    }

    private async void OnAddFiles(object? sender, RoutedEventArgs e)
    {
        if (ImportSourcePicker.AllowsMixedSelection)
        {
            ChooseFilesButton.IsEnabled = false;
            try
            {
                var paths = await ImportSourcePicker.PickAsync(Owner, Loc.T("选择底片文件或文件夹"));
                if (_lensClosed) return;
                if (paths is null)
                    await new InfoDialog(Loc.T("无法打开文件选择窗口"), Loc.T("也可以将底片文件或文件夹拖入此窗口。"))
                        .ShowDialog(Owner);
                else if (paths.Length > 0)
                    await AddPathsAsync(paths, replace: true);
            }
            finally { ChooseFilesButton.IsEnabled = true; }
            return;
        }

        var picked = await Owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("添加底片文件"),
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(Loc.T("支持的底片文件")) { Patterns = ImageIo.OpenPatterns },
                new FilePickerFileType(Loc.T("所有文件")) { Patterns = new[] { "*" } },
            },
        });
        if (picked.Count > 0)
            await AddPathsAsync(picked.Select(f => f.TryGetLocalPath()).OfType<string>(), replace: true);
    }

    private async void OnAddFolder(object? sender, RoutedEventArgs e)
    {
        var picked = await Owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Loc.T("选择文件夹…"),
        });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } folder)
            await AddPathsAsync(new[] { folder }, replace: true);
    }

    private void NotifyStateChanged() => StateChanged?.Invoke();

    private void OnSourceChanged(object? sender, RoutedEventArgs e)
    {
        _rgbLight = ReferenceEquals(sender, RgbLightButton);
        WhiteLightButton.Classes.Set("selected", !_rgbLight);
        RgbLightButton.Classes.Set("selected", _rgbLight);
        CalRow.IsVisible = _rgbLight;
        NotifyStateChanged();
    }

    private async void OnPickCal(object? sender, RoutedEventArgs e)
    {
        var dirs = await Owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("选择 RGB 校正图文件夹") });
        if (dirs.FirstOrDefault()?.TryGetLocalPath() is not { } dir) return;
        CalEdit.Text = dir;
        CalDetect.Text = Loc.T("识别中 …");
        CalDetect.IsVisible = true;
        _calValid = false;
        NotifyStateChanged();
        try
        {
            var r = await Task.Run(() => DecoupleCalibration.AutoIdentifyRgbFiles(dir));
            _calValid = true;
            CalDetect.Text = Loc.F($"识别到  R: {Path.GetFileName(r.R)}   G: {Path.GetFileName(r.G)}   B: {Path.GetFileName(r.B)}");
        }
        catch (Exception ex) { CalDetect.Text = Loc.T("识别失败：") + ex.Message; }
        finally { NotifyStateChanged(); }
    }

    internal async Task<ImportConfig?> CollectAsync(RollNotes notes)
    {
        if (!CanImport) return null;
        var paths = Files.ToArray();
        bool addToCurrent = AddToCurrent;
        // Scans and camera RAW take different routes through the pipeline — a scan may hold a
        // whole strip and gets the split pre-pass, a RAW is one frame and does not — and a roll
        // mixing them would be half-processed either way. Rejecting the mix here is clearer than
        // silently treating one kind as the other.
        int scans = paths.Count(IsScan);
        if (scans > 0 && scans < paths.Length)
        {
            await new InfoDialog(Loc.T("不能混合扫描件和 RAW"),
                    Loc.T("请将扫描件和相机 RAW 分卷导入。"))
                .ShowDialog(Owner);
            return null;
        }

        // Complete only the same first-file metadata read already started in the background.
        // An early click must not silently import without the default automatic correction.
        var lensDetection = await FinishLensDetectionAsync();
        if (!lensDetection.Current || AddToCurrent != addToCurrent || !paths.SequenceEqual(Files) || !CanImport) return null;
        string? filmType = notes.Canister?.FilmType;
        bool positive = filmType is "color-positive" or "mono-positive";
        var cfg = new ImportConfig
        {
            Notes = notes,
            PathA = !addToCurrent && _rgbLight,
            CalDir = !addToCurrent && _rgbLight ? CalEdit.Text : null,
            IsPositiveFilm = positive,
            Monochrome = filmType is "mono-negative" or "mono-positive",
            Lensfun = lensDetection.Calibration,
            LensfunEnabled = lensDetection.Calibration is not null,
            AutoInvert = !positive && Settings.Current.AutoInvertOnImport,
            SplitStrips = Settings.Current.SplitStripsOnImport,
            // Left at Unspecified on purpose: that is now "detect", not "unanswered".
        };
        cfg.Paths.AddRange(paths);
        return cfg;
    }
}
