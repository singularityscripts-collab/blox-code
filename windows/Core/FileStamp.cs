using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BloxCode.Core;

/// <summary>
/// Whether a file is still the copy made of another, without reading either: a folder of textures takes from ten
/// seconds to a minute to read, at every launch. Size and date aren't enough, as packs unzipped one over the other can
/// have both the same; the moment Windows last saw the file change, which no program shows or sets, tells those apart.
/// </summary>
internal static class FileStamp
{
    /// <summary>Marks a fresh copy with the dates of what it was copied from. Best effort: without them it is read once more.</summary>
    public static void Give(string source, string copy)
    {
        if (Read(source) is not { Changed: not 0 } from)
            return;
        const uint writeAttributes = 0x100;
        using var file = Open(copy, writeAttributes);
        var info = new BasicInfo { Written = from.Written, Changed = from.Changed };   // The ones at 0 stay as they are.
        if (!file.IsInvalid)
            SetFileInformationByHandle(file, 0, ref info, Marshal.SizeOf<BasicInfo>());
    }

    public static bool IsCopy(string source, string target) => Read(source) is { Changed: not 0 } from && from == Read(target);

    /// <summary>Null when it isn't there or can't be asked. Some disks (FAT) have no <c>Changed</c>: it is 0.</summary>
    private static (long Size, long Written, long Changed)? Read(string path)
    {
        // Access 0 asks only about the file, so one that is open somewhere answers as well.
        using var file = Open(path, 0);
        if (file.IsInvalid || !GetFileInformationByHandleEx(file, 0, out BasicInfo info, Marshal.SizeOf<BasicInfo>()) || !GetFileSizeEx(file, out long size))
            return null;
        return (size, info.Written, info.Changed);
    }

    private static SafeFileHandle Open(string path, uint access) =>
        CreateFile(path, access, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long Created, Accessed, Written, Changed;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out BasicInfo info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, ref BasicInfo info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileSizeEx(SafeFileHandle file, out long size);
}
