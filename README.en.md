# Open-Revelare-Film 1.1.0

[中文首页](README.md) · [Illustrated handbook in Chinese](docs/handbook/README.md) · [Releases](https://github.com/searobbers/Open-Revelare-Film/releases) · [Build instructions](README.zh-CN.md#从源码构建)

Open-Revelare-Film is a digital darkroom for camera-scanned RAW files and scanner TIFFs. Organize 35 mm and 120 film by roll, split scans into individual frames, and work on the color of an entire roll or a single frame. Edits live in a local `.ncproj` project alongside your original photographs.

![Film library](docs/handbook/images/wall.png)

## A first roll

1. Choose **New roll**, select files or a folder, and set the film format, stock and light source.
2. Check orientation and framing. Split multi-frame scans, review the red discard mask, then confirm. Cropping or splitting clears the shared calibration region. Run calibration again to use the current framing.
3. Exclude film edges and sprocket holes from the calibration region. Start with roll calibration for consistent scans. Use single-frame calibration for unusual exposures.
4. Check the histogram, waveform with 5% and 95% guides, RGB and luminance parade, or 2× vectorscope. Adjust white balance, exposure, contrast, saturation and curves.
5. Run optional PURENeg dust removal in the background. Sync selected adjustments or recompute each target frame independently. Export a proof before processing the full roll.

| Negative | Positive |
| --- | --- |
| ![Negative preview](docs/handbook/images/negative.png) | ![Positive preview](docs/handbook/images/hidden.png) |

Output includes JPEG, TIFF, HEIC, linear DNG and roll contact sheets. HDR playback depends on the display and viewer. Back up your original scans, project, LUTs and correction references together.

## Updates and credits

Automatic and manual update checks use only stable GitHub Releases from [searobbers/Open-Revelare-Film](https://github.com/searobbers/Open-Revelare-Film/releases) tagged `film-vX.Y.Z`. Upstream tags, drafts and prereleases are ignored.

Based on [Toshihiko-Lin/Open-Revelare](https://github.com/Toshihiko-Lin/Open-Revelare). See the [GPL-3.0-only license](LICENSE) and [third-party notices](THIRD_PARTY_NOTICES.txt).
