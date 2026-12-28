using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Parley.Desktop.Chat.UnityDiagnostics;

internal static class UnityCliFileIdentity
{
    internal static UnityCliFileStamp Read(FileStream file)
    {
        if (OperatingSystem.IsWindows())
        {
            var handle = file.SafeFileHandle;
            if (!ReadBasic(handle, 0, out var basic, (uint)Marshal.SizeOf<WindowsBasic>()) ||
                !ReadId(handle, 18, out var id, (uint)Marshal.SizeOf<WindowsId>()) || basic.ChangeTime == 0)
            {
                throw new IOException("Could not establish the executable file identity.");
            }

            return new UnityCliFileStamp(file.Length, basic.LastWriteTime, 0, basic.ChangeTime, 0,
                id.Volume, id.Low, id.High);
        }

        if (ReadUnix(file.SafeFileHandle, out var status) != 0 || (status.Mode & 0xF000) != 0x8000 || status.ChangeTime == 0)
        {
            throw new IOException("Could not establish the executable file identity.");
        }

        return new UnityCliFileStamp(status.Size, status.Modified, status.ModifiedFraction,
            status.ChangeTime, status.ChangeFraction, status.Device, status.Inode, 0);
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
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct WindowsId
    {
        [FieldOffset(0)] internal ulong Volume;
        [FieldOffset(8)] internal ulong Low;
        [FieldOffset(16)] internal ulong High;
    }
}
