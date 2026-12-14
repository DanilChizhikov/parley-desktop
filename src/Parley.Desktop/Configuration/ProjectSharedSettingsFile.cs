using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Configuration;

internal static class ProjectSharedSettingsFile
{
    private const int MaximumSize = 256 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, PropertyNameCaseInsensitive = true
    };

    internal static string PathFor(string root) => Path.Combine(root, ".parley", "settings.json");

    internal static (ProjectSharedSettings Settings, string Fingerprint)? Read(string root)
    {
        var path = PathFor(root);
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > MaximumSize)
            {
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            var settings = JsonSerializer.Deserialize<ProjectSharedSettings>(bytes, Options);
            return settings is null ? null : (settings, Fingerprint(bytes));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static string Write(string root, ProjectSharedSettings settings)
    {
        var path = PathFor(root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, Options);
        DesktopFileSystem.Instance.ReplaceFileAtomically(path, bytes);
        return Fingerprint(bytes);
    }

    internal static string Fingerprint(byte[] content) => Convert.ToHexString(SHA256.HashData(content));

    internal static string Fingerprint(string content) => Fingerprint(Encoding.UTF8.GetBytes(content));
}
