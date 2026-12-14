using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Parley.Desktop.Appearance;

internal static class MotionPreference
{
    private const string ObjectiveCLibrary = "/usr/lib/libobjc.A.dylib";
    private const uint GetClientAreaAnimation = 0x1042;

    internal static bool Read()
    {
        if (OperatingSystem.IsMacOS())
        {
            var type = objc_getClass("NSWorkspace");
            var shared = sel_registerName("sharedWorkspace");
            var workspace = Send(type, shared);
            var reduceMotion = sel_registerName("accessibilityDisplayShouldReduceMotion");
            return SendBoolean(workspace, reduceMotion);
        }

        if (OperatingSystem.IsWindows())
        {
            return SystemParametersInfo(GetClientAreaAnimation, 0, out var enabled, 0) && enabled == 0;
        }

        return OperatingSystem.IsLinux() && ReadLinuxPreference();
    }

    private static bool ReadLinuxPreference()
    {
        try
        {
            var start = new ProcessStartInfo("gsettings")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "get", "org.gnome.desktop.interface", "enable-animations" }
            };
            using var process = Process.Start(start);
            if (process is null)
            {
                return false;
            }

            if (!process.WaitForExit(200))
            {
                process.Kill();
                return false;
            }

            return process.ExitCode == 0 && process.StandardOutput.ReadToEnd().Trim() == "false";
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    [DllImport(ObjectiveCLibrary)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(ObjectiveCLibrary)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SendBoolean(IntPtr receiver, IntPtr selector);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
}
