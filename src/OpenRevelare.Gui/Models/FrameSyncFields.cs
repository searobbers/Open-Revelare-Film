using FrameParams = OpenRevelare.Core.FrameParams;
using static OpenRevelare.Gui.Models.FrameSyncFields;

namespace OpenRevelare.Gui.Models;

[Flags]
internal enum FrameSyncFields
{
    None = 0,
    FilmBase = 1 << 0,
    DMin = 1 << 1,
    DMax = 1 << 2,
    AutoCalibrate = 1 << 3,
    Sprocket = 1 << 4,
    Orientation = 1 << 5,
    Crop = 1 << 6,
    Split = 1 << 7,
    Lens = 1 << 8,
    LensSliders = 1 << 9,
    WhiteBalance = 1 << 10,
    Exposure = 1 << 11,
    Tone = 1 << 12,
    Curves = 1 << 13,
    PureNeg = 1 << 14,
    AutoSplit = 1 << 15,
}

internal static class FrameSyncDefaults
{
    internal static FrameSyncFields For(RollFrame frame, FrameParams p, bool defaultMask)
    {
        static bool Changed(double value, double neutral = 0) => Math.Abs(value - neutral) > 1e-6;
        var fields = None;
        bool min = p.DMinPerChannel.Any(v => Changed(v));
        bool max = p.DMaxPerChannel.Any(v => Changed(v, 2));
        if (frame.MatchesAutoDensity(p)) fields |= AutoCalibrate;
        else if ((min && max) || p.TBase.Any(v => Changed(v, 1)) || p.PositiveCalibrated ||
                 p.PositiveWhiteReferenceSet || p.PositiveBlackReferenceSet) fields |= FilmBase;
        else if (min) fields |= DMin;
        else if (max) fields |= DMax;
        if (p.SprocketEnabled != defaultMask || Changed(p.SprocketThreshold ?? .9, frame.InitialSprocketThreshold))
            fields |= Sprocket;
        if (p.QuarterTurns != 0 || p.FlipH || p.FlipV || Changed(p.Rotation)) fields |= Orientation;
        if (p.ManualSplit is not null) fields |= frame.AutomaticallySplit ? AutoSplit : Split;
        // A split cell is already represented by the split option.
        if (p.CropRect is { } crop &&
            (p.ManualSplitParentId is null || ViewModels.MainViewModel.OrientRect(p.SplitCell, p) is not { } cell ||
             Changed(crop.X, cell.X) || Changed(crop.Y, cell.Y) || Changed(crop.W, cell.W) || Changed(crop.H, cell.H)))
            fields |= Crop;
        if (p.LensfunEnabled || p.LccFlatField is not null) fields |= Lens;
        else if (Changed(p.DistortionK1) || Changed(p.VignetteAmount) || Changed(p.VignetteFalloff, 2.5))
            fields |= LensSliders;
        if (p.WbGains.Any(v => Changed(v, 1))) fields |= WhiteBalance;
        if (Changed(p.ExposureEv)) fields |= Exposure;
        if (Changed(p.BlackPoint) || Changed(p.WhitePoint, 1) || Changed(p.Contrast) ||
            Changed(p.Highlights) || Changed(p.Shadows) || Changed(p.Saturation)) fields |= Tone;
        if (p.CurvePointsM.Count + p.CurvePointsR.Count + p.CurvePointsG.Count + p.CurvePointsB.Count > 0 ||
            p.CurvePreserveHue) fields |= FrameSyncFields.Curves;
        if (p.AutomaticDustMask is not null || frame.PureNegProgress >= 100) fields |= PureNeg;
        return fields;
    }
}
