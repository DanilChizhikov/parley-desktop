using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.PersonalDot.Relay;

internal static class RelayLiveTestConnect
{
    internal const string Option = "--test-relay-connect-stdin";

    internal static string RequireArguments(string[] args, LiveTestProfile? profile, bool redirected)
    {
        if (profile is null || !redirected || args.Length != 4 || args[0] != LiveTestProfile.Argument || args[2] != Option ||
            !Path.IsPathFullyQualified(args[1]) || !WorkspacePaths.Equal(WorkspacePaths.Normalize(args[1]), profile.DirectoryPath) ||
            !RelayWorkspaceService.ValidEndpoint(args[3]))
            throw new ArgumentException("An empty isolated profile, HTTPS relay and redirected credential input are required.");
        profile.RequireSame();
        foreach (var path in Directory.EnumerateFileSystemEntries(profile.DirectoryPath))
        {
            var name = Path.GetFileName(path);
            if (name != LiveTestProfile.MarkerName && name != ".parley-live-test.lock")
                throw new IOException("Relay test provisioning requires a fresh isolated profile.");
        }
        return args[3];
    }

    internal static async Task RunAsync(string[] args, LiveTestProfile? profile, bool redirected, TextReader input, CancellationToken token)
    {
        var endpoint = RequireArguments(args, profile, redirected);
        // Read only from the redirected stream, never arguments, environment or profile files.
        var chars = new char[4099];
        string credential;
        try
        {
            var count = 0;
            while (count < chars.Length)
            {
                var read = await input.ReadAsync(chars.AsMemory(count), token).ConfigureAwait(false);
                if (read == 0) break;
                count += read;
            }
            if (count > 0 && chars[count - 1] == '\n') count--;
            if (count > 0 && chars[count - 1] == '\r') count--;
            if (count is < 1 or > 4096) throw new ArgumentException("The redirected relay credential is invalid.");
            for (var i = 0; i < count; i++) if (!IsBearerCharacter(chars[i])) throw new ArgumentException("The redirected relay credential is invalid.");
            credential = new string(chars, 0, count);
        }
        finally { Array.Clear(chars); }
        profile!.RequireSame();
        using var store = new RelayWorkspaceStore(profile.DirectoryPath, new OperatingSystemSessionFileLocks(), profile.RequireSame);
        var secrets = new ProfileSecretStore(OsSecretStore.Create(new DesktopProcessRunner()), profile.CredentialPrefix, profile.RequireSame);
        using var service = RelayWorkspaceService.CreateLive(store, secrets);
        var reference = "personal-dot-relay:" + Guid.NewGuid().ToString("N");
        var settings = new DotConnectionSettings { Enabled = true, RelayEndpoint = endpoint, RelaySiteAuthorization = true, CredentialReference = reference };
        var saved = await service.SaveSettingsAsync(settings, async actual => await secrets.SetAsync(reference, credential, actual), token).ConfigureAwait(false);
        var result = await service.TestConnectionAsync(DotWorkspaceRules.DraftIdentity(saved), token).ConfigureAwait(false);
        if (!result.Connected) throw new IOException("The isolated relay could not be verified.");
    }

    private static bool IsBearerCharacter(char value) => value is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.' or '_' or '~' or '+' or '/' or '=';
}
