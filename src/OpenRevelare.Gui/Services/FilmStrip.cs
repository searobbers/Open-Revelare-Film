using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace OpenRevelare.Gui.Services;

/// <summary>One roll in physical units, drawn as separate images in the compositor.</summary>
public sealed class FilmStrip : IDisposable
{
    private readonly Bitmap? _artwork;
    internal double SeamX { get; }
    internal Action<DrawingContext> DrawCanister { get; }
    internal Action<DrawingContext> DrawFilm { get; }
    internal Bitmap?[] Frames { get; }
    public Size Size { get; }
    internal bool Provisional { get; set; }
    internal event Action? Changed;

    internal FilmStrip(Bitmap?[] frames, Bitmap? artwork, Size size, double seamX,
                       Action<DrawingContext> drawCanister, Action<DrawingContext> drawFilm)
    {
        Frames = frames;
        _artwork = artwork;
        Size = size;
        SeamX = seamX;
        DrawCanister = drawCanister;
        DrawFilm = drawFilm;
    }

    internal void Update(int index, Bitmap thumbnail)
    {
        if (!Provisional || (uint)index >= Frames.Length) return;
        // The editor retires its own bitmaps independently when switching rolls.
        var old = Frames[index];
        if (thumbnail is WriteableBitmap writable)
        {
            using var pixels = writable.Lock();
            Frames[index] = new Bitmap(pixels.Format, writable.AlphaFormat ?? AlphaFormat.Opaque,
                pixels.Address, pixels.Size, pixels.Dpi, pixels.RowBytes);
        }
        else Frames[index] = thumbnail.CreateScaledBitmap(thumbnail.PixelSize);
        old?.Dispose();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _artwork?.Dispose();
        foreach (var frame in Frames) frame?.Dispose();
    }
}
