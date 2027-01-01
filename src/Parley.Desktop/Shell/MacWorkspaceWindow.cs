using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Parley.Desktop.Shell;

internal static class MacWorkspaceWindow
{
    private const string ObjectiveCLibrary = "/usr/lib/libobjc.A.dylib";
    private const nuint Primary = 1u << 16;
    private const nuint Auxiliary = 1u << 17;
    private const nuint CanJoinAllApplications = 1u << 18;

    internal static void Configure(MainWindow window)
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(13) ||
            window.TryGetPlatformHandle() is not { Handle: var handle, HandleDescriptor: "NSWindow" } ||
            handle == IntPtr.Zero)
        {
            return;
        }

        var getSelector = sel_registerName("collectionBehavior");
        var current = GetCollectionBehavior(handle, getSelector);
        var desired = WithPrimaryRole(current);
        if (desired != current)
        {
            var setSelector = sel_registerName("setCollectionBehavior:");
            SetCollectionBehavior(handle, setSelector, desired);
        }
    }

    internal static nuint WithPrimaryRole(nuint current) => (current & ~(Auxiliary | CanJoinAllApplications)) | Primary;

    [DllImport(ObjectiveCLibrary)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    private static extern nuint GetCollectionBehavior(IntPtr receiver, IntPtr selector);

    [DllImport(ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SetCollectionBehavior(IntPtr receiver, IntPtr selector, nuint behavior);
}
