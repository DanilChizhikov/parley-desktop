using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Parley.Desktop.PersonalDot.Views;

internal readonly record struct DotContextFileStamp(long Size, long Modified, long ModifiedFraction, long Changed, long ChangedFraction,
    ulong Device, ulong InodeLow, ulong InodeHigh)
{
    internal static DotContextFileStamp Read(SafeFileHandle handle)
    {
        RequireSingleLink(handle);
        if (OperatingSystem.IsWindows())
        {
            if (!ReadBasic(handle, 0, out var basic, (uint)Marshal.SizeOf<WindowsBasic>()) ||
                (basic.Attributes & (0x10 | 0x40 | 0x400)) != 0 ||
                !ReadId(handle, 18, out var id, (uint)Marshal.SizeOf<WindowsId>()) || basic.ChangeTime == 0)
                throw new IOException("The selected file identity could not be established.");
            var length = RandomAccess.GetLength(handle);
            return new DotContextFileStamp(length, basic.LastWriteTime, 0, basic.ChangeTime, 0, id.Volume, id.Low, id.High);
        }
        if (ReadUnix(handle, out var status) != 0 || (status.Mode & 0xF000) != 0x8000 || status.ChangeTime == 0)
            throw new IOException("The selected entry is not a regular file.");
        return new DotContextFileStamp(status.Size, status.Modified, status.ModifiedFraction,
            status.ChangeTime, status.ChangeFraction, status.Device, status.Inode, 0);
    }

    private static void RequireSingleLink(SafeFileHandle handle)
    {
        bool single;
        if (OperatingSystem.IsWindows())
            single = ReadWindowsLinks(handle, out var info) && info.Links == 1;
        else if (OperatingSystem.IsMacOS())
        {
            var code = RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? ReadDarwinLinksInode64(handle, out var status) : ReadDarwinLinks(handle, out status);
            single = code == 0 && status.Links == 1;
        }
        else if (OperatingSystem.IsLinux())
        {
            try
            {
                var code = ReadLinuxLinks(handle, "", 0x1000 | 0x100, 4, out var status);
                single = code == 0 && (status.Mask & 4) != 0 && status.Links == 1;
            }
            catch (EntryPointNotFoundException) { single = false; }
        }
        else
            single = false;
        if (!single)
            throw new IOException("The file is multiply linked or its link count could not be verified.");
    }

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadWindowsLinks(SafeFileHandle handle, out WindowsLinks info);

    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    private static extern int ReadDarwinLinks(SafeFileHandle handle, out DarwinLinks status);

    [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
    private static extern int ReadDarwinLinksInode64(SafeFileHandle handle, out DarwinLinks status);

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int ReadLinuxLinks(SafeFileHandle handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, uint mask, out LinuxLinks status);

    [StructLayout(LayoutKind.Explicit, Size = 52)]
    private struct WindowsLinks
    {
        [FieldOffset(40)] internal uint Links;
    }

    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct DarwinLinks
    {
        [FieldOffset(6)] internal ushort Links;
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxLinks
    {
        [FieldOffset(0)] internal uint Mask;
        [FieldOffset(16)] internal uint Links;
    }

    [DllImport("System.Native", EntryPoint = "SystemNative_FStat", SetLastError = true)]
    private static extern int ReadUnix(SafeFileHandle handle, out UnixStatus status);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadBasic(SafeFileHandle handle, int kind, out WindowsBasic basic, uint size);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadId(SafeFileHandle handle, int kind, out WindowsId id, uint size);

    [StructLayout(LayoutKind.Explicit, Size = 128)]
    private struct UnixStatus
    {
        [FieldOffset(4)] internal int Mode;
        [FieldOffset(16)] internal long Size;
        [FieldOffset(40)] internal long Modified;
        [FieldOffset(48)] internal long ModifiedFraction;
        [FieldOffset(56)] internal long ChangeTime;
        [FieldOffset(64)] internal long ChangeFraction;
        [FieldOffset(88)] internal ulong Device;
        [FieldOffset(104)] internal ulong Inode;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct WindowsBasic
    {
        [FieldOffset(16)] internal long LastWriteTime;
        [FieldOffset(24)] internal long ChangeTime;
        [FieldOffset(32)] internal uint Attributes;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct WindowsId
    {
        [FieldOffset(0)] internal ulong Volume;
        [FieldOffset(8)] internal ulong Low;
        [FieldOffset(16)] internal ulong High;
    }
}
