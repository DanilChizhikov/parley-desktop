using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Parley.Desktop.Shell;

internal static class MacDockIcon
{
    private const string ObjectiveCLibrary = "/usr/lib/libobjc.A.dylib";
    private const string IconPath = "avares://Parley.Desktop/Assets/Brand/AppIcon.png";

    internal static void Apply(Window window)
    {
        if (!OperatingSystem.IsMacOS() || window.TryGetPlatformHandle() is not { Handle: var handle, HandleDescriptor: "NSWindow" } ||
            handle == IntPtr.Zero)
        {
            return;
        }

        var bytes = ReadIcon();
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        var image = IntPtr.Zero;
        try
        {
            var dataClass = objc_getClass("NSData");
            var dataSelector = sel_registerName("dataWithBytes:length:");
            var address = pinned.AddrOfPinnedObject();
            var length = (nuint)bytes.Length;
            var data = SendWithBytes(dataClass, dataSelector, address, length);
            var imageClass = objc_getClass("NSImage");
            var allocSelector = sel_registerName("alloc");
            var allocated = Send(imageClass, allocSelector);
            var initSelector = sel_registerName("initWithData:");
            image = SendWithArgument(allocated, initSelector, data);
            if (image == IntPtr.Zero)
            {
                throw new InvalidOperationException("The application icon could not be decoded.");
            }
            var applicationClass = objc_getClass("NSApplication");
            var sharedSelector = sel_registerName("sharedApplication");
            var application = Send(applicationClass, sharedSelector);
            var iconSelector = sel_registerName("setApplicationIconImage:");
            SendWithArgument(application, iconSelector, image);
            var miniwindowSelector = sel_registerName("setMiniwindowImage:");
            SendWithArgument(handle, miniwindowSelector, image);
        }
        finally
        {
            if (image != IntPtr.Zero)
            {
                var release = sel_registerName("release");
                Send(image, release);
            }
            pinned.Free();
        }
    }

    private static byte[] ReadIcon()
    {
        var uri = new Uri(IconPath);
        using var stream = AssetLoader.Open(uri);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    [DllImport(ObjectiveCLibrary)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(ObjectiveCLibrary)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendWithArgument(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendWithBytes(IntPtr receiver, IntPtr selector, IntPtr bytes, nuint length);
}
