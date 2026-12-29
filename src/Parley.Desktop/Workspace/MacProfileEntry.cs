using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Parley.Desktop.Workspace;

internal sealed class MacProfileEntry : IDisposable
{
    private const int ReadWrite = 2;
    private const int NoFollow = 0x100;
    private const int NonBlocking = 0x4;
    private const int CloseOnExec = 0x1000000;
    private const int DirectoryFlag = 0x100000;
    private const int Missing = 2;
    private const int ExtendedAcl = 0x100;
    private const ushort DirectoryType = 0x4000;
    private const ushort FileType = 0x8000;
    private readonly string _path;
    private readonly DarwinStatus _identity;
    private readonly ushort _type;
    private readonly uint _owner;
    private readonly ushort? _mode;

    internal SafeFileHandle Handle { get; }

    private MacProfileEntry(string path, SafeFileHandle handle, DarwinStatus identity, ushort type, uint owner, ushort? mode)
    {
        _path = path;
        Handle = handle;
        _identity = identity;
        _type = type;
        _owner = owner;
        _mode = mode;
    }

    internal static MacProfileEntry Owned(string path, bool directory, ushort? exactMode = null) =>
        Open(path, directory ? DirectoryType : FileType, GetUserId(), exactMode, false);

    internal static MacProfileEntry StickyTemporaryDirectory(string path) =>
        Open(path, DirectoryType, 0, 0x3ff, false);

    internal static bool Exists(string path) => ReadPath(path) is not null;

    [SupportedOSPlatform("macos")]
    internal static MacProfileEntry AcquireLock(string path)
    {
        if (ReadPath(path) is null)
        {
            try
            {
                var options = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.ReadWrite,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                };
                using var created = new FileStream(path, options);
                RequireSafe(ReadHandle(created.SafeFileHandle), FileType, GetUserId(), 0x180);
                RequireNoAcl(created.SafeFileHandle);
            }
            catch (IOException) when (ReadPath(path) is not null)
            {
                // Exclusive create may lose to a concurrent launcher; verified open below owns the actual descriptor.
            }
        }
        var entry = Open(path, FileType, GetUserId(), 0x180, true);
        try
        {
            if (Flock(entry.Handle, 2 | 4) != 0)
                throw new IOException("The live test profile is already open or could not be locked.");
            entry.RequireSame();
            return entry;
        }
        catch
        {
            entry.Dispose();
            throw;
        }
    }

    internal void RequireSame()
    {
        var opened = ReadHandle(Handle);
        RequireSafe(opened, _type, _owner, _mode);
        RequireNoAcl(Handle);
        var current = ReadPath(_path);
        if (current is not { } status || !Same(_identity, opened) || !Same(opened, status))
            throw new IOException("The live test profile identity changed.");
        RequireSafe(status, _type, _owner, _mode);
    }

    public void Dispose() => Handle.Dispose();

    private static MacProfileEntry Open(string path, ushort type, uint owner, ushort? mode, bool writable)
    {
        var flags = NoFollow | NonBlocking | CloseOnExec | (type == DirectoryType ? DirectoryFlag : 0) | (writable ? ReadWrite : 0);
        var descriptor = OpenNative(path, flags);
        if (descriptor < 0)
            throw new IOException("The live test profile entry could not be opened safely.");
        var handle = new SafeFileHandle(descriptor, ownsHandle: true);
        try
        {
            var status = ReadHandle(handle);
            var entry = new MacProfileEntry(path, handle, status, type, owner, mode);
            entry.RequireSame();
            return entry;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static void RequireSafe(DarwinStatus status, ushort type, uint owner, ushort? mode)
    {
        if ((status.Mode & 0xf000) != type || status.Owner != owner ||
            (mode is { } exact ? (status.Mode & 0xfff) != exact : (status.Mode & 0x12) != 0) ||
            (type == FileType && status.Links != 1))
            throw new IOException("The live test profile contains an unsafe or unowned entry.");
    }

    private static bool Same(DarwinStatus first, DarwinStatus second) =>
        first.Device == second.Device && first.Inode == second.Inode && first.Owner == second.Owner;

    private static DarwinStatus? ReadPath(string path)
    {
        var result = RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? LStatInode64(path, out var status) : LStat(path, out status);
        if (result == 0)
            return status;
        if (Marshal.GetLastPInvokeError() == Missing)
            return null;
        throw new IOException("The live test profile path could not be verified.");
    }

    private static DarwinStatus ReadHandle(SafeFileHandle handle)
    {
        var result = RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? FStatInode64(handle, out var status) : FStat(handle, out status);
        if (result != 0)
            throw new IOException("The live test profile descriptor could not be verified.");
        return status;
    }

    private static void RequireNoAcl(SafeFileHandle handle)
    {
        var acl = GetAcl(handle, ExtendedAcl);
        if (acl == IntPtr.Zero)
        {
            if (Marshal.GetLastPInvokeError() == Missing)
                return;
            throw new IOException("The live test profile ACL could not be verified.");
        }
        try { throw new IOException("The live test profile must not have an extended ACL."); }
        finally { FreeAcl(acl); }
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenNative([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
    private static extern int LStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out DarwinStatus status);

    [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)]
    private static extern int LStatInode64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out DarwinStatus status);

    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    private static extern int FStat(SafeFileHandle handle, out DarwinStatus status);

    [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
    private static extern int FStatInode64(SafeFileHandle handle, out DarwinStatus status);

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetUserId();

    [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
    private static extern int Flock(SafeFileHandle handle, int operation);

    [DllImport("libc", EntryPoint = "acl_get_fd_np", SetLastError = true)]
    private static extern IntPtr GetAcl(SafeFileHandle handle, int type);

    [DllImport("libc", EntryPoint = "acl_free")]
    private static extern int FreeAcl(IntPtr acl);

    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct DarwinStatus
    {
        [FieldOffset(0)] internal int Device;
        [FieldOffset(4)] internal ushort Mode;
        [FieldOffset(6)] internal ushort Links;
        [FieldOffset(8)] internal ulong Inode;
        [FieldOffset(16)] internal uint Owner;
    }
}
