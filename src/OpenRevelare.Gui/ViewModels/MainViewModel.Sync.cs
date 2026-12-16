using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenRevelare.Core;
using OpenRevelare.Gui.Interop;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.ViewModels;

/// <summary>
/// <see cref="MainViewModel"/> —— 参数广播 / 复制粘贴（按 <see cref="Models.SyncOptions"/> 过滤字段）。
/// </summary>
public partial class MainViewModel
{
    // ── Broadcast / copy-paste (fields gated by SyncOptions) ────────────────────
    public SyncOptions Sync { get; } = new();
    private FrameParams? _calClipboard, _sceneClipboard;
    [ObservableProperty] private bool _hasCalClipboard;
    [ObservableProperty] private bool _hasSceneClipboard;
    [ObservableProperty] private bool _densitySyncLocked;

    public bool CanEditDensitySync => HasImage && !IsBusy && !HasLongTask && CurrentFrame is not null;
    public bool CanSyncDensity => CanEditDensitySync && HasOtherFrames;

    [RelayCommand]
    private void ToggleDensitySyncLock()
    {
        if (!CanEditDensitySync || !_paramsLoaded || IsLibraryMode) return;
        CommitUndo();
        DensitySyncLocked = !DensitySyncLocked;
        MarkEdit();
        CommitUndo();
    }

    [RelayCommand]
    private void SyncDMin() => SyncDensityEndpoint(highlight: false);

    [RelayCommand]
    private void SyncDMax() => SyncDensityEndpoint(highlight: true);

    internal (RollFrame Source, FrameParams Params, RollFrame[] Targets)? SnapshotFrameSync()
    {
        if (!CanApplyContextTargets || !CanEditDensitySync || !_paramsLoaded || IsLibraryMode || CurrentFrame is not { } source)
            return null;
        var targets = FrameScope.OtherFrames(Frames, source, HasFrameSelection).Where(f => !f.IsSourceMissing).ToArray();
        if (targets.Length == 0) return null;
        var live = CurrentParamsForStorage();
        live.ManualSplit = source.Params.ManualSplit;
        live.ManualSplitParentId = source.Params.ManualSplitParentId;
        return (source, live, targets);
    }

    internal async Task<RollFrame[]?> ApplyFrameSyncAsync(RollFrame source, RollFrame[] requestedTargets, FrameSyncFields fields)
    {
        if (fields.HasFlag(FrameSyncFields.AutoCalibrate))
        {
            if (!CanAutoCalibrateSync(requestedTargets)) return null;
            fields &= ~(FrameSyncFields.FilmBase | FrameSyncFields.DMin | FrameSyncFields.DMax);
        }
        if (fields.HasFlag(FrameSyncFields.AutoSplit))
        {
            if (!CanAutoSplitSync(requestedTargets)) return null;
            fields &= ~FrameSyncFields.Split;
        }
        var targets = ApplyFrameSync(source, requestedTargets, fields);
        if (targets is null) return null;

        // Finish composition first so each final piece is metered using its own crop.
        string? splitSummary = null;
        if (fields.HasFlag(FrameSyncFields.AutoSplit))
        {
            targets = await AutoSplitFramesAsync(targets);
            if (targets is null) return null;
            splitSummary = StatusText;
        }
        if (fields.HasFlag(FrameSyncFields.AutoCalibrate))
        {
            bool calibrated = await AutoInvertFramesAsync(targets);
            if (splitSummary is not null) StatusText = splitSummary + " · " + StatusText;
            if (!calibrated) return null;
        }
        if ((fields & (FrameSyncFields.AutoSplit | FrameSyncFields.AutoCalibrate)) != 0 && HasFrameSelection)
            ClearStripSelection();
        return targets;
    }

    internal RollFrame[]? ApplyFrameSync(RollFrame sourceFrame, IReadOnlyList<RollFrame> requestedTargets,
        FrameSyncFields fields)
    {
        if (fields == FrameSyncFields.None || !CanEditDensitySync || !_paramsLoaded || IsLibraryMode ||
            !ReferenceEquals(sourceFrame, CurrentFrame) || requestedTargets.Count == 0 ||
            requestedTargets.Any(frame => !Frames.Contains(frame))) return null;

        FrameParams source = CurrentParamsForStorage();
        var splits = fields.HasFlag(FrameSyncFields.Split) ? PrepareManualSplitSync(requestedTargets) : [];
        var replaced = splits.SelectMany(update => update.OldPieces.Prepend(update.Source)).ToHashSet();
        var pieces = splits.SelectMany(update => update.Pieces).ToHashSet();
        RollFrame[] targets = requestedTargets.Where(frame => !replaced.Contains(frame)).Concat(pieces).ToArray();
        var parameters = fields & ~(FrameSyncFields.Split | FrameSyncFields.PureNeg | FrameSyncFields.AutoCalibrate | FrameSyncFields.AutoSplit);
        int densitySkipped = 0, lensSkipped = 0;
        IReadOnlyList<(RollFrame Frame, FrameParams Params)> prepared;
        try
        {
            prepared = parameters == FrameSyncFields.None ? [] : BatchParameterEdit.Prepare(targets, target =>
            {
                var beforeCrop = target.CropRect;
                var calibration = CalibrationRegionInFile(target.CalibrationRegion, beforeCrop);
                if ((fields & (FrameSyncFields.FilmBase | FrameSyncFields.DMin | FrameSyncFields.DMax)) != 0 &&
                    !CopyDensityForSync(source, target, fields)) densitySkipped++;
                if (fields.HasFlag(FrameSyncFields.Lens)) CopyLens(source, target);
                else if (fields.HasFlag(FrameSyncFields.LensSliders))
                {
                    if (HasLensSliderConflict(source, target)) lensSkipped++;
                    else CopyLensSliders(source, target);
                }
                if (fields.HasFlag(FrameSyncFields.Sprocket)) CopySprocket(source, target);
                if (fields.HasFlag(FrameSyncFields.Orientation))
                {
                    var rawCrop = UnorientRect(beforeCrop, target);
                    var rawCalibration = UnorientRect(calibration, target);
                    CopyOrientation(source, target);
                    target.CropRect = OrientRect(rawCrop, target);
                    target.CalibrationRegion = OrientRect(rawCalibration, target);
                }
                if (fields.HasFlag(FrameSyncFields.Crop))
                {
                    target.CropRect = RebaseCrop(source, target);
                    target.CalibrationRegion = null;
                }
                if (fields.HasFlag(FrameSyncFields.WhiteBalance)) target.WbGains = (double[])source.WbGains.Clone();
                if (fields.HasFlag(FrameSyncFields.Exposure)) target.ExposureEv = source.ExposureEv;
                if (fields.HasFlag(FrameSyncFields.Tone)) CopyTone(source, target);
                if (fields.HasFlag(FrameSyncFields.Curves)) CopyCurves(source, target);
            }, sourceFrame);
        }
        catch (Exception ex)
        {
            StatusText = Loc.F($"批量操作未应用：{ex.Message}");
            return null;
        }

        void PublishParameters()
        {
            foreach (var (frame, next) in prepared)
            {
                frame.Params = next;
                if (!pieces.Contains(frame)) SetThumbnail(frame, null);
            }
        }
        if (splits.Count > 0) ApplySplitReplacements(splits, PublishParameters);
        else if (prepared.Count > 0)
        {
            CancelRollAnalysis();
            CommitUndo();
            PublishParameters();
            if (fields.HasFlag(FrameSyncFields.Crop)) UseComposedFrameForCalibration();
            MarkEdit();
            CommitUndo();
            RestartThumbnails();
        }
        if (prepared.Count > 0 || splits.Count > 0)
        {
            if (HasFrameSelection) ClearStripSelection();
            StatusText = Loc.F($"已应用同步设置到 {targets.Length} 帧");
            if (densitySkipped > 0) StatusText += " · " + Loc.F($"密度跳过 {densitySkipped} 帧");
            if (lensSkipped > 0) StatusText += " · " + Loc.F($"镜头滑块跳过 {lensSkipped} 帧");
        }
        return targets;
    }

    private static bool CopyDensityForSync(FrameParams source, FrameParams target, FrameSyncFields fields)
    {
        var full = fields.HasFlag(FrameSyncFields.FilmBase);
        bool min = full || fields.HasFlag(FrameSyncFields.DMin);
        bool max = full || fields.HasFlag(FrameSyncFields.DMax);
        if (target.DensitySyncLocked || !(max ? source : target).DMaxPerChannel
            .Zip((min ? source : target).DMinPerChannel, (high, low) => high > low).All(valid => valid)) return false;
        if (min) target.DMinPerChannel = (double[])source.DMinPerChannel.Clone();
        if (max) target.DMaxPerChannel = (double[])source.DMaxPerChannel.Clone();
        if (full)
        {
            target.TBase = (double[])source.TBase.Clone();
            target.PositiveCalibrated = source.PositiveCalibrated;
            target.PositiveWhiteReferenceSet = source.PositiveWhiteReferenceSet;
            target.PositiveBlackReferenceSet = source.PositiveBlackReferenceSet;
        }
        return true;
    }

    private void SyncDensityEndpoint(bool highlight)
    {
        if (!CanSyncDensity || !_paramsLoaded || IsLibraryMode || CurrentFrame is not { } current) return;
        double[] density = highlight ? DMaxPerChannel : DMinPerChannel;
        var others = FrameScope.OtherFrames(Frames, current, selectedOnly: false);
        var targets = others.Where(frame => !frame.Params.DensitySyncLocked && !frame.IsSourceMissing).ToArray();
        var compatible = targets.Where(frame => highlight
            ? density.Zip(frame.Params.DMinPerChannel, (max, min) => max > min).All(valid => valid)
            : density.Zip(frame.Params.DMaxPerChannel, (min, max) => max > min).All(valid => valid)).ToArray();
        if (compatible.Length != 0)
        {
            CancelRollAnalysis();
            if (!TryApplyBatch(compatible, target =>
            {
                if (highlight) target.DMaxPerChannel = (double[])density.Clone();
                else target.DMinPerChannel = (double[])density.Clone();
            }, current)) return;
            RestartThumbnails();
        }
        string name = highlight ? "D_max" : "D_min";
        StatusText = Loc.F($"已同步 {name} 到 {compatible.Length} 帧，跳过 {others.Count - compatible.Length} 帧。");
        if (targets.Length != compatible.Length)
            StatusText += " " + Loc.T("逐通道 D_max 必须大于 D_min。");
    }

    /// <summary>Context for roll-wide actions, shown before the user applies either one.</summary>
    private string RollBroadcastHint => CurrentFrame is { } source
        ? HasFrameSelection
            ? Loc.F($"来自 {source.FileName} → 勾选 {ContextTargetCount} 帧 · 可撤销")
            : Loc.F($"来自 {source.FileName} → 其余 {ContextTargetCount} 帧 · 可撤销")
        : "";
    public string CalibrationBroadcastHint => RollBroadcastHint.Length == 0 ? "" :
        RollBroadcastHint + "\n" + Loc.T("同步：") + string.Join("、", new[]
        {
            Sync.CalFilmBase ? Loc.T("片基与端点") : "",
            Sync.CalChroma ? Loc.T("色度") : "",
            Sync.CalLens ? Loc.T("镜头与平场") : "",
            Loc.T("整卷输出意图"),
        }.Where(s => s.Length > 0));
    public string SceneBroadcastHint => RollBroadcastHint.Length == 0 ? "" :
        RollBroadcastHint + "\n" + Loc.T("同步：") + (string.Join("、", new[]
        {
            Sync.SceneWb ? Loc.T("白平衡") : "",
            Sync.SceneExposure ? Loc.T("曝光") : "",
            Sync.SceneTone ? Loc.T("影调") : "",
            Sync.SceneCurves ? Loc.T("曲线") : "",
        }.Where(s => s.Length > 0)) is { Length: > 0 } selected ? selected : Loc.T("未选择同步项"));

    private void NotifyRollBroadcastHints()
    {
        OnPropertyChanged(nameof(CalibrationBroadcastHint));
        OnPropertyChanged(nameof(SceneBroadcastHint));
        foreach (string property in new[] { nameof(CurrentFrameIdentity), nameof(CurrentFramePosition),
            nameof(SelectedFrameCount), nameof(HasFrameSelection), nameof(SelectionContext), nameof(FrameSelectionSummary),
            nameof(HasOtherFrames), nameof(CanApplySceneToRoll), nameof(CanEditDensitySync), nameof(CanSyncDensity), nameof(ContextTargetCount),
            nameof(CanApplyContextTargets), nameof(CanOpenFrameSync), nameof(BroadcastSourceText), nameof(BroadcastTargetText),
            nameof(CalibrationApplyLabel), nameof(SceneApplyLabel), nameof(CompositionTargetLabel),
            nameof(CropBatchDetectionLabel), nameof(CanSyncReferenceCrop), nameof(CropSyncLabel), nameof(GeometrySyncLabel), nameof(SprocketSyncLabel),
            nameof(CanManualSplit), nameof(CanSyncManualSplit), nameof(ManualSplitSyncLabel) }) OnPropertyChanged(property);
    }
    private bool HasSceneSyncGroups => Sync.SceneWb || Sync.SceneExposure || Sync.SceneTone || Sync.SceneCurves;
    private bool CheckSceneSyncGroups(bool scene)
    {
        if (!scene || HasSceneSyncGroups) return true;
        StatusText = Loc.T("未选择成片调整同步项，请在编辑菜单中选择。");
        return false;
    }

    /// <summary>Copy Stage-1 calibration (per SyncOptions) from the current frame to every other frame.</summary>
    public void ApplyCalibrationToRoll() => Broadcast(cal: true, scene: false, onlySelected: false, Loc.T("标定"));

    /// <summary>Copy Stage-2 scene adjustments (per SyncOptions) from the current frame to every other frame.</summary>
    public void ApplySceneToRoll() => Broadcast(cal: false, scene: true, onlySelected: false, Loc.T("场景"));

    /// <summary>The visible inspector footer follows the explicit checked-frame context; the
    /// File/Edit menu's “整卷” commands above remain truly roll-wide.</summary>
    public void ApplyCalibrationToTargets() =>
        Broadcast(cal: true, scene: false, onlySelected: HasFrameSelection, Loc.T("标定"));

    public void ApplySceneToTargets() =>
        Broadcast(cal: false, scene: true, onlySelected: HasFrameSelection, Loc.T("场景"));

    /// <summary>Explicit mask broadcast; never part of Cineon or Display copy/paste.</summary>
    public void ApplySprocketToFrames()
    {
        if (CurrentFrame is null) return;
        bool hadSelection = Frames.Any(f => f.IsSelected);
        FrameParams source = CurrentParamsForStorage();
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, hadSelection);
        if (!TryApplyBatch(targets, d =>
        {
            CopySprocket(source, d);
        }, CurrentFrame)) return;
        if (hadSelection) ClearStripSelection();
        StatusText = hadSelection
            ? Loc.F($"已把齿孔遮罩应用到勾选的 {targets.Count} 帧")
            : Loc.F($"已把齿孔遮罩应用到整卷（{targets.Count} 帧）");
        RestartThumbnails();
    }

    public void CopyCalibration() { _calClipboard = CurrentParamsForStorage(); HasCalClipboard = true; StatusText = Loc.T("已复制底片校准"); }
    public void CopyScene() { _sceneClipboard = CurrentParamsForStorage(); HasSceneClipboard = true; StatusText = Loc.T("已复制成片调整"); }

    /// <summary>Paste the copied calibration onto the ticked frames.</summary>
    public void PasteCalibrationToSelected() => Paste(_calClipboard, cal: true, scene: false, Loc.T("标定"));
    public void PasteSceneToSelected() => Paste(_sceneClipboard, cal: false, scene: true, Loc.T("场景"));

    /// <summary>
    /// Paste onto the CURRENT frame only — the one-to-one case the roll-wide broadcasts could not
    /// express. Matching one frame to another is a matter of ticking it in the strip and pasting
    /// to "selected"; successful batch actions clear their one-shot selection themselves.
    /// </summary>
    public void PasteCalibrationToCurrent() => PasteToCurrent(_calClipboard, cal: true, scene: false, Loc.T("标定"));
    public void PasteSceneToCurrent() => PasteToCurrent(_sceneClipboard, cal: false, scene: true, Loc.T("场景"));

    private void PasteToCurrent(FrameParams? clip, bool cal, bool scene, string what)
    {
        if (CurrentFrame is null) return;
        if (clip is null) { StatusText = Loc.F($"尚未复制{what}"); return; }
        if (!CheckSceneSyncGroups(scene)) return;
        CommitUndo();   // close the previous edit as its own undo step

        // Through the live controls, not the stored params: the live values are the truth for
        // the frame on screen, and pasting must not silently discard an uncommitted tweak to a
        // group the paste does not cover. Restore render-only suppressions before storing.
        FrameParams target = CurrentParamsForStorage();
        CopyGroups(clip, target, cal, scene, respectDensityLock: false);
        CurrentFrame.Params = target;
        LoadParams(target);          // push the result back into the controls
        SetThumbnail(CurrentFrame, null);
        StatusText = Loc.F($"已粘贴{what}到当前帧");
        MarkEdit();
        ScheduleRender();
        RestartThumbnails();
    }

    /// <summary>
    /// Snapshot the current controls for a parameter operation that writes a frame or clipboard.
    /// The crop tool deliberately suppresses the crop in render params so its frame can be placed
    /// over the excluded pixels; that suppression must never leak into copy/paste storage.
    /// </summary>
    private FrameParams CurrentParamsForStorage()
        => LiveParams.ForStorage(BuildParams(), _cropEditing, _cropRect);

    /// <summary>
    /// The 几何 panel's own broadcast: the current frame's orientation and straighten angle onto
    /// the ticked frames, or the whole roll when none are ticked. Deliberately ignores the 同步项
    /// geometry ticks — those default to off; this button IS the request.
    ///
    /// The crop is NOT carried: a crop is a composition drawn on one picture, and a roll that was
    /// shot sideways needs the turn on every frame but the framing on none of them. Crops travel
    /// through 同步项 → 裁切 with the paste commands, where asking for it is explicit.
    /// </summary>
    public void ApplyGeometryToFrames()
    {
        if (CurrentFrame is null) return;
        bool hadSelection = Frames.Any(f => f.IsSelected);
        // Through ForStorage: with the crop tool open BuildParams suppresses the crop for the
        // render, and stored (here, and on every target) that null would erase it.
        FrameParams src = LiveParams.ForStorage(BuildParams(), _cropEditing, _cropRect);
        bool onlySelected = hadSelection;
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, onlySelected);
        if (!TryApplyBatch(targets, d =>
        {
            CopyOrientation(src, d);
        }, CurrentFrame)) return;
        int n = targets.Count;
        StatusText = onlySelected
            ? Loc.F($"已把旋转 / 翻转和拉直应用到勾选的 {n} 帧")
            : Loc.F($"已把旋转 / 翻转和拉直应用到整卷（{n} 帧）");
        if (hadSelection) ClearStripSelection();
        RestartThumbnails();
    }

    /// <summary>Broadcast the current crop as an explicit framing operation.</summary>
    public void ApplyCropToFrames()
    {
        if (CurrentFrame is null || IsBusy || !_paramsLoaded) return;
        if (CurrentCrop is null)
        {
            StatusText = Loc.T("请先拖框设定本帧裁切，再同步参考框。");
            return;
        }
        bool hadSelection = Frames.Any(f => f.IsSelected);
        FrameParams source = LiveParams.ForStorage(BuildParams(), _cropEditing, _cropRect);
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, hadSelection);
        if (!TryApplyBatch(targets, d => d.CropRect = RebaseCrop(source, d), CurrentFrame)) return;
        if (targets.Count > 0) UseComposedFrameForCalibration();
        if (hadSelection) ClearStripSelection();
        StatusText = hadSelection
            ? Loc.F($"已把裁切应用到勾选的 {targets.Count} 帧")
            : Loc.F($"已把裁切应用到整卷（{targets.Count} 帧）");
        RestartThumbnails();
    }

    private void Broadcast(bool cal, bool scene, bool onlySelected, string what)
    {
        if (CurrentFrame is null) return;
        if (!CheckSceneSyncGroups(scene)) return;
        FrameParams src = LiveParams.ForStorage(BuildParams(), _cropEditing, _cropRect);   // never store a suppressed crop
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, onlySelected);
        if (!TryApplyBatch(targets, d => CopyGroups(src, d, cal, scene), CurrentFrame)) return;
        int n = targets.Count;
        StatusText = onlySelected ? Loc.F($"已把{what}应用到选中 {n} 帧") : Loc.F($"已应用{what}到整卷（{n} 帧）");
        RestartThumbnails();
    }

    private void Paste(FrameParams? clip, bool cal, bool scene, string what)
    {
        if (clip is null) { StatusText = Loc.F($"尚未复制{what}"); return; }
        if (!CheckSceneSyncGroups(scene)) return;
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, selectedOnly: true);
        if (!TryApplyBatch(targets, d => CopyGroups(clip, d, cal, scene))) return;
        int n = targets.Count;
        StatusText = n == 0 ? Loc.F($"没有选中的目标帧（在胶片条勾选帧）") : Loc.F($"已把{what}粘贴到 {n} 帧");
        if (n > 0) ClearStripSelection();
        RestartThumbnails();
    }

    private bool TryApplyBatch(IReadOnlyList<RollFrame> targets, Action<FrameParams> edit,
        RollFrame? source = null)
    {
        if (targets.Count == 0)
        {
            StatusText = Loc.T("没有选中的目标帧（在胶片条勾选帧）");
            return false;
        }
        IReadOnlyList<(RollFrame Frame, FrameParams Params)> prepared;
        try { prepared = BatchParameterEdit.Prepare(targets, edit, source); }
        catch (Exception ex)
        {
            StatusText = Loc.F($"批量操作未应用：{ex.Message}");
            return false;
        }

        // Preparation has no side effects. Publish only on this UI-thread turn, after all
        // targets succeeded; commit both boundaries so the next slider edit is a separate undo.
        CommitUndo();
        foreach (var (frame, next) in prepared)
        {
            if (frame.Params.CropRect != next.CropRect)
                next.CalibrationRegion = CalibrationRegionInFile(frame.Params.CalibrationRegion, frame.Params.CropRect);
            frame.Params = next;
            SetThumbnail(frame, null);
        }
        MarkEdit();
        CommitUndo();
        return true;
    }

    /// <summary>Copy the SyncOptions-enabled field groups from s into d.</summary>
    private void CopyGroups(FrameParams s, FrameParams d, bool cal, bool scene, bool respectDensityLock = true)
    {
        if (cal)
        {
            // 片基与两端一起走，没有单独的「白平衡」开关。两端端点就是白平衡（通道间差即
            // 色偏），而它们又是相对片基测的密度——分成两个开关就必然出现「只勾一个」的
            // 半套标定：换了片基却不换端点，等于让目标帧拿一把新尺子去量旧刻度。
            if (Sync.CalFilmBase && (!respectDensityLock || !d.DensitySyncLocked))
            {
                d.TBase = (double[])s.TBase.Clone();
                d.DMinPerChannel = (double[])s.DMinPerChannel.Clone();
                d.DMaxPerChannel = (double[])s.DMaxPerChannel.Clone();
                d.PositiveCalibrated = s.PositiveCalibrated;
                d.PositiveWhiteReferenceSet = s.PositiveWhiteReferenceSet;
                d.PositiveBlackReferenceSet = s.PositiveBlackReferenceSet;
            }
            if (Sync.CalChroma) CopyChroma(s, d);
            if (Sync.CalLens) CopyLens(s, d);
            d.OutputIntent = s.OutputIntent;   // intent is roll-uniform
        }
        if (scene)
        {
            if (Sync.SceneWb) d.WbGains = (double[])s.WbGains.Clone();
            if (Sync.SceneExposure) d.ExposureEv = s.ExposureEv;
            if (Sync.SceneTone) CopyTone(s, d);
            if (Sync.SceneCurves) CopyCurves(s, d);
        }
    }

    private static void CopyChroma(FrameParams source, FrameParams target) =>
        target.ChromaChannelScale = (double[])source.ChromaChannelScale.Clone();

    private static void CopySprocket(FrameParams source, FrameParams target)
    {
        target.SprocketEnabled = source.SprocketEnabled;
        target.SprocketThreshold = source.SprocketThreshold;
    }

    private static void CopyOrientation(FrameParams source, FrameParams target)
    {
        target.QuarterTurns = source.QuarterTurns;
        target.FlipH = source.FlipH;
        target.FlipV = source.FlipV;
        target.Rotation = source.Rotation;
    }

    private static void CopyLens(FrameParams source, FrameParams target)
    {
        target.LensCorrectionDiagnostic = source.LensCorrectionDiagnostic;
        target.EmbeddedLens = source.EmbeddedLens?.Copy();
        target.LensCorrectionOrigin = source.LensCorrectionOrigin;
        target.LensCorrectionHasVignette = source.LensCorrectionHasVignette;
        target.DistortionK1 = source.DistortionK1;
        target.VignetteAmount = source.VignetteAmount;
        target.VignetteFalloff = source.VignetteFalloff;
        target.LccFlatField = source.LccFlatField;
        target.Lensfun = source.Lensfun;
        target.LensfunEnabled = source.LensfunEnabled;
    }

    private static void CopyTone(FrameParams source, FrameParams target)
    {
        target.BlackPoint = source.BlackPoint;
        target.WhitePoint = source.WhitePoint;
        target.Contrast = source.Contrast;
        target.Highlights = source.Highlights;
        target.Shadows = source.Shadows;
        target.Saturation = source.Saturation;
    }

    private static void CopyCurves(FrameParams source, FrameParams target)
    {
        target.CurvePointsM = new(source.CurvePointsM);
        target.CurvePointsR = new(source.CurvePointsR);
        target.CurvePointsG = new(source.CurvePointsG);
        target.CurvePointsB = new(source.CurvePointsB);
        target.CurvePreserveHue = source.CurvePreserveHue;
        // The flag defines how to interpret the cloned points.
        target.CurveHasEndpoints = source.CurveHasEndpoints;
    }

    /// <summary>
    /// The source frame's crop, expressed against the TARGET frame's own negative.
    ///
    /// The algebra is <see cref="CropRebase"/>'s; what this adds is the orientation round trip.
    /// The cells are FILE-space rects while the crop is stored ORIENTED, so this takes the same
    /// three steps <see cref="ForRegion"/> does: down to file space, across, back out to the
    /// TARGET's orientation — which may differ from the source's, and by this point in
    /// <see cref="CopyGroups"/> is already whatever the sync left it.
    /// </summary>
    private static (double X, double Y, double W, double H)? RebaseCrop(FrameParams s, FrameParams d)
    {
        if (s.CropRect is not { } rect) return null;   // "no crop" travels as-is
        return OrientRect(CropRebase.Rebase(UnorientRect(rect, s)!.Value, s.SplitCell, d.SplitCell), d);
    }

}
