namespace Parley.Desktop.Settings;

internal enum ProviderAccountAction : byte
{
    None = 0,
    Login = 1,
    DeviceLogin = 2,
    Logout = 3,
    SetupToken = 4,
    Status = 5,
}
