using System.Runtime.InteropServices;
using System.Text.Json;
using OpenRevelare.Presentation.MacOS.Native;

namespace OpenRevelare.Presentation.MacOS;

public static class MacOSImportPicker
{
    public static Task<string[]?> PickAsync(nint owner, bool ownerIsView, string title)
    {
        if (!OperatingSystem.IsMacOS()) return Task.FromResult<string[]?>(null);
        MacOSNativeLibraryResolver.Install();
        var result = new TaskCompletionSource<string[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        GCHandle context = GCHandle.Alloc(result);
        try
        {
            BeginPick(owner, ownerIsView ? 1 : 0, title, GCHandle.ToIntPtr(context), Complete);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            context.Free();
            result.TrySetResult(null);
        }
        return result.Task;
    }

    private static readonly PickCompletion Complete = (context, json) =>
    {
        GCHandle handle = GCHandle.FromIntPtr(context);
        var result = (TaskCompletionSource<string[]?>)handle.Target!;
        handle.Free();
        try
        {
            string? paths = Marshal.PtrToStringUTF8(json);
            result.TrySetResult(paths is null ? null : JsonSerializer.Deserialize<string[]>(paths));
        }
        catch (JsonException) { result.TrySetResult(null); }
    };

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PickCompletion(nint context, nint pathsJson);

    [DllImport(MacOSNativeLibraryResolver.LibraryName, EntryPoint = "orwm_pick_import_sources", ExactSpelling = true)]
    private static extern void BeginPick(nint owner, int ownerIsView, [MarshalAs(UnmanagedType.LPUTF8Str)] string title,
        nint context, PickCompletion complete);
}
