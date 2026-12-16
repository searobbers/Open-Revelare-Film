using System.Runtime.InteropServices;
using Avalonia.Controls;
using OpenRevelare.Presentation.MacOS;

namespace OpenRevelare.Gui.Services;

internal static class ImportSourcePicker
{
    internal static bool AllowsMixedSelection => OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();

    // Null means unavailable, while an empty array means the user cancelled the picker.
    internal static Task<string[]?> PickAsync(Window owner, string title)
    {
        var handle = owner.TryGetPlatformHandle();
        if (handle is null || handle.Handle == 0) return Task.FromResult<string[]?>(null);
        if (OperatingSystem.IsMacOS() && handle.HandleDescriptor is "NSWindow" or "NSView")
            return MacOSImportPicker.PickAsync(handle.Handle, handle.HandleDescriptor == "NSView", title);
        return Task.FromResult(OperatingSystem.IsWindows() ? PickWindows(handle.Handle, title) : null);
    }

    private static unsafe string[]? PickWindows(nint owner, string title)
    {
        // The Explorer shell picker accepts either a filesystem folder or a file when
        // BIF_BROWSEINCLUDEFILES is used without BIF_RETURNONLYFSDIRS.
        const uint editBox = 0x10, newDialogStyle = 0x40, noNewFolder = 0x200, includeFiles = 0x4000;
        char* displayName = stackalloc char[260];
        var options = new BrowseInfo
        {
            Owner = owner,
            DisplayName = (nint)displayName,
            Title = title,
            Flags = editBox | newDialogStyle | noNewFolder | includeFiles,
        };
        nint selection = BrowseForFolder(ref options);
        if (selection == 0) return [];
        try
        {
            const int pathCapacity = 32768;
            char* path = stackalloc char[pathCapacity];
            return GetPathFromIdList(selection, path, pathCapacity, 0) ? [new string(path)] : null;
        }
        finally { Marshal.FreeCoTaskMem(selection); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BrowseInfo
    {
        internal nint Owner, Root, DisplayName;
        internal string Title;
        internal uint Flags;
        internal nint Callback, CallbackData;
        internal int Image;
    }

    [DllImport("shell32.dll", EntryPoint = "SHBrowseForFolderW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint BrowseForFolder(ref BrowseInfo options);

    [DllImport("shell32.dll", EntryPoint = "SHGetPathFromIDListEx", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool GetPathFromIdList(nint selection, char* path, uint capacity, uint options);
}
