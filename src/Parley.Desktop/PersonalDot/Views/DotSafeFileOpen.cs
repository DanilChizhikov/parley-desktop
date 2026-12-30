using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.PersonalDot.Views;

internal static class DotSafeFileOpen
{
    internal static FileStream Open(string path)
    {
        var absolute = RegularPath.Check(path, directory: false);
        var handle = OperatingSystem.IsWindows() ? OpenWindows(absolute) : OpenUnix(absolute);
        try
        {
            DotContextFileStamp.Read(handle);
            return new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static SafeFileHandle OpenUnix(string path)
    {
        var (directory, file) = UnixFlags();
        var components = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (components.Length == 0)
            throw new IOException("Choose a regular project file.");
        using var root = Handle(OpenPath("/", directory));
        SafeFileHandle parent = root;
        try
        {
            for (var index = 0; index < components.Length - 1; index++)
            {
                var next = Handle(OpenAt(parent, components[index], directory));
                if (!ReferenceEquals(parent, root))
                    parent.Dispose();
                parent = next;
            }
            return Handle(OpenAt(parent, components[^1], file));
        }
        finally
        {
            if (!ReferenceEquals(parent, root))
                parent.Dispose();
        }
    }

    private static (int Directory, int File) UnixFlags()
    {
        if (OperatingSystem.IsMacOS())
        {
            const int macSafe = 0x4 | 0x100 | 0x1000000;
            return (macSafe | 0x100000, macSafe);
        }
        if (!OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException("Safe project file reads are unavailable.");
        const int nonblockClose = 0x800 | 0x80000;
        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 or Architecture.X86 => (nonblockClose | 0x20000 | 0x10000, nonblockClose | 0x20000),
            Architecture.Arm64 or Architecture.Arm => (nonblockClose | 0x8000 | 0x4000, nonblockClose | 0x8000),
            _ => throw new PlatformNotSupportedException("Safe project file reads are unavailable."),
        };
    }

    private static SafeFileHandle Handle(int descriptor)
    {
        if (descriptor < 0)
            throw new IOException("The selected project file could not be opened safely.");
        return new SafeFileHandle(descriptor, ownsHandle: true);
    }

    private static SafeFileHandle OpenWindows(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.Length < 3 || path[1] != ':')
            throw new IOException("Choose a local project file.");
        var handle = CreateFile(path, 0x80000000, 7, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        try
        {
            if (handle.IsInvalid || GetFileType(handle) != 1)
                throw new IOException("The selected project file is not a normal disk file.");
            var buffer = new StringBuilder(32768);
            var length = FinalPath(handle, buffer, (uint)buffer.Capacity, 0);
            var final = buffer.ToString();
            if (length == 0 || length >= buffer.Capacity || !final.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                !string.Equals(final[4..], path, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The selected file path changed or could not be verified.");
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenPath([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    private static extern int OpenAt(SafeFileHandle directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint sharing, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetFileType(SafeFileHandle file);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint FinalPath(SafeFileHandle file, StringBuilder path, uint capacity, uint flags);
}
