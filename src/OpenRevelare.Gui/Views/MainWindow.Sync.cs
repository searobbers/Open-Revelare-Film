using Avalonia.Interactivity;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;
using static OpenRevelare.Gui.Models.FrameSyncFields;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private async void OnFrameSyncClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || vm.SnapshotFrameSync() is not { } snapshot) return;
        var (frame, p, targets) = snapshot;
        var eligible = targets.Any(target => !target.Params.DensitySyncLocked);
        string density = eligible ? $"{p.DMinPerChannel.Average():0.000} / {p.DMaxPerChannel.Average():0.000}"
            : Loc.T("目标帧密度已锁定");
        var defaults = FrameSyncDefaults.For(frame, p, Settings.Current.EnableSprocketMaskOnImport);
        bool canSplit = _mode != SampleMode.ManualSplit && vm.CanSyncManualSplit;
        bool canDust = CanQueuePureNegBatch && PureNegCategories().Length > 0;
        bool lensReady = !vm.IsReadingLensCorrection;
        string title = vm.HasFrameSelection ? Loc.F($"应用到勾选的 {targets.Length} 帧") : Loc.F($"应用到其余 {targets.Length} 帧");
        if (vm.CurrentRoll is { Title.Length: > 0 } roll) title += " · " + roll.Title;
        var dialog = new SyncDialog(title, Loc.F($"来源：{frame.Label}"),
        [
            new(Loc.T("底片校准"),
            [
                new(FilmBase, "片基与两端点（含色偏）", density, available: eligible),
                new(DMin, "仅 D_min", $"{p.DMinPerChannel.Average():0.000}", available: eligible),
                new(DMax, "仅 D_max", $"{p.DMaxPerChannel.Average():0.000}", available: eligible),
                new(AutoCalibrate, "自动（单张）", Loc.T("逐帧重新校准"), available: vm.CanAutoCalibrateSync(targets)),
                new(Sprocket, "齿孔遮罩", p.SprocketEnabled ? $"{p.SprocketThreshold:0.000}" : Loc.T("关闭"), available: !p.IsPositiveFilm),
            ]),
            new(Loc.T("构图"),
            [
                new(Orientation, "旋转 / 翻转 / 拉直", $"{p.QuarterTurns * 90 + p.Rotation:0.##}°" +
                    (p.FlipH ? " · " + Loc.T("水平翻转") : "") + (p.FlipV ? " · " + Loc.T("竖直翻转") : "")),
                new(Crop, "裁切", p.CropRect is { } crop ? $"{crop.W:P0} × {crop.H:P0}" : Loc.T("未设置"), available: p.CropRect is not null),
                new(Split, "切分", canSplit ? Loc.T("替换目标帧的切分") : Loc.T("暂无可同步切分"), available: canSplit),
                new(AutoSplit, "自动切分", Loc.T("逐帧切分至无更多切分线"), available: vm.CanAutoSplitSync(targets)),
                new(Lens, "镜头畸变 / 暗角 / LCC", Loc.T(p.LensfunEnabled ? "已启用 Lensfun" : "包含校正设置"), available: lensReady),
                new(LensSliders, "仅镜头滑块", $"{p.DistortionK1:0.00} / {p.VignetteAmount:0.00} / {p.VignetteFalloff:0.00}", available: lensReady),
            ]),
            new(Loc.T("成片调整"),
            [
                new(WhiteBalance, "白平衡（色温 / 色调）", $"{vm.Temp:0} / {vm.Tint:0}"),
                new(Exposure, "曝光", $"{p.ExposureEv:+0.00;-0.00;0.00} EV"),
                new(Tone, "影调（黑白场 / 反差 / 高光阴影 / 饱和度）", $"{p.Contrast:0.00} / {p.Saturation:0.00}"),
                new(FrameSyncFields.Curves, "色调曲线", Loc.F($"{p.CurvePointsM.Count + p.CurvePointsR.Count + p.CurvePointsG.Count + p.CurvePointsB.Count} 个控制点")),
            ]),
            new(Loc.T("除尘"),
            [
                new(PureNeg, "PURENeg 自动除尘", canDust ? Loc.T("在目标帧分别检测并修复") : Loc.T("当前不可用"), available: canDust),
            ]),
        ], defaults);
        var fields = await dialog.ShowDialog<FrameSyncFields>(this);
        if (fields == None || !ReferenceEquals(Vm, vm)) return;
        if (fields.HasFlag(Crop) && _mode == SampleMode.Crop) CommitCrop();
        if (fields.HasFlag(AutoSplit) && _mode == SampleMode.ManualSplit) ExitMode();
        var applied = await vm.ApplyFrameSyncAsync(frame, targets, fields);
        if (applied is not null && ReferenceEquals(Vm, vm) && fields.HasFlag(PureNeg)) QueuePureNeg(applied);
    }
}
