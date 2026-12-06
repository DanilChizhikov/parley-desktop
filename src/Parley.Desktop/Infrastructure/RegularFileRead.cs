using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Parley.Desktop.Infrastructure;

internal static class RegularFileRead
{
    internal static async Task<byte[]?> ReadAsync(string path, int limit, CancellationToken token)
    {
        await using var input = Open(path);
        if (input.Length > limit)
        {
            return null;
        }

        using var output = new MemoryStream((int)input.Length);
        var buffer = new byte[8192];
        while (output.Length <= limit)
        {
            var count = (int)Math.Min(buffer.Length, limit + 1L - output.Length);
            var read = await input.ReadAsync(buffer.AsMemory(0, count), token);
            if (read == 0)
            {
                return output.ToArray();
            }

            output.Write(buffer, 0, read);
        }

        return null;
    }

    internal static FileStream Open(string path)
    {
        var absolute = RegularPath.Check(path, directory: false);
        if (OperatingSystem.IsWindows())
        {
            return new FileStream(absolute, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 8192, useAsync: true);
        }

        var flags = UnixOpenFlags();
        var descriptor = OpenUnix(absolute, flags);
        if (descriptor < 0)
        {
            throw new IOException("The regular file could not be opened.");
        }

        var handle = new SafeFileHandle(descriptor, ownsHandle: true);
        try
        {
            const int typeMask = 0xF000;
            const int regular = 0x8000;
            if (ReadStatus(handle, out var status) != 0 || (status.Mode & typeMask) != regular)
            {
                throw new IOException("The entry is not a regular file.");
            }

            return new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static int UnixOpenFlags()
    {
        if (OperatingSystem.IsMacOS())
        {
            return 0x004 | 0x100 | 0x1000000;
        }

        const int linuxNonBlockingCloseOnExec = 0x800 | 0x80000;
        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 or Architecture.X86 => linuxNonBlockingCloseOnExec | 0x20000,
            Architecture.Arm64 or Architecture.Arm => linuxNonBlockingCloseOnExec | 0x8000,
            _ => throw new PlatformNotSupportedException("Safe file reads are unavailable on this architecture.")
        };
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenUnix([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("System.Native", EntryPoint = "SystemNative_FStat", SetLastError = true)]
    private static extern int ReadStatus(SafeFileHandle handle, out FileStatus status);

    [StructLayout(LayoutKind.Explicit, Size = 128)]
    private struct FileStatus
    {
        [FieldOffset(4)]
        public int Mode;
    }
}
