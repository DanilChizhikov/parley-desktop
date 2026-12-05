using System.Text;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Files;

internal sealed class ProjectFiles(string root)
{
    internal const int MaximumPreviewBytes = 2 * 1024 * 1024;

    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding[] Encodings =
    [
        new UTF32Encoding(false, true, true),
        new UTF32Encoding(true, true, true),
        new UTF8Encoding(true, true),
        new UnicodeEncoding(false, true, true),
        new UnicodeEncoding(true, true, true)
    ];

    internal string Root => root;

    internal Task<ProjectFileEntry[]> ListAsync(string relative, CancellationToken token) =>
        Task.Run(() => List(relative, token), token);

    internal async Task<FilePreview> ReadAsync(string relative, CancellationToken token)
    {
        var path = Resolve(relative, directory: false);
        await using var input = RegularFileRead.Open(path);
        var length = input.Length;
        if (length > MaximumPreviewBytes)
        {
            return new FilePreview(FilePreviewState.TooLarge);
        }

        using var output = new MemoryStream((int)length);
        var buffer = new byte[8192];
        while (output.Length <= MaximumPreviewBytes)
        {
            var count = (int)Math.Min(buffer.Length, MaximumPreviewBytes + 1L - output.Length);
            var target = buffer.AsMemory(0, count);
            var read = await input.ReadAsync(target, token);
            if (read == 0)
            {
                var bytes = output.GetBuffer().AsSpan(0, (int)output.Length);
                return Decode(bytes);
            }

            output.Write(buffer, 0, read);
        }

        return new FilePreview(FilePreviewState.TooLarge);
    }

    internal string Resolve(string relative, bool directory)
    {
        if (Path.IsPathRooted(relative))
        {
            throw new IOException("A file entry must be relative to its project.");
        }

        var separators = Path.DirectorySeparatorChar == Path.AltDirectorySeparatorChar
            ? new[] { Path.DirectorySeparatorChar }
            : new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
        var parts = relative.Split(separators);
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part == ".." || IsMetadata(part) || OperatingSystem.IsWindows() && part.Contains(':'))
            {
                throw new IOException("The file entry leaves the project or uses an internal path.");
            }
        }

        var basePath = Path.GetFullPath(root);
        var path = Path.GetFullPath(relative, basePath);
        return RegularPath.Check(path, directory);
    }

    private ProjectFileEntry[] List(string relative, CancellationToken token)
    {
        var directory = Resolve(relative, directory: true);
        var entries = new List<ProjectFileEntry>();
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (IsMetadata(name))
            {
                continue;
            }

            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(path);
            }
            catch (FileNotFoundException)
            {
                continue;
            }

            if ((attributes & FileAttributes.ReparsePoint) == 0)
            {
                var child = Path.Combine(relative, name);
                var folder = (attributes & FileAttributes.Directory) != 0;
                entries.Add(new ProjectFileEntry(name, child, folder));
            }
        }

        return entries.OrderByDescending(entry => entry.IsDirectory)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal).ToArray();
    }

    private static FilePreview Decode(ReadOnlySpan<byte> bytes)
    {
        var encoding = Utf8;
        for (var i = 0; i < Encodings.Length; i++)
        {
            var candidate = Encodings[i];
            if (bytes.StartsWith(candidate.Preamble))
            {
                encoding = candidate;
                break;
            }
        }

        try
        {
            var text = encoding.GetString(bytes[encoding.Preamble.Length..]);
            for (var i = 0; i < text.Length; i++)
            {
                var character = text[i];
                if (char.IsControl(character) && character is not ('\t' or '\r' or '\n' or '\f'))
                {
                    return new FilePreview(FilePreviewState.Binary);
                }
            }

            return new FilePreview(FilePreviewState.Text, text);
        }
        catch (DecoderFallbackException)
        {
            return new FilePreview(FilePreviewState.Binary);
        }
    }

    private static bool IsMetadata(string name) =>
        name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
        name.Equals(".parley", StringComparison.OrdinalIgnoreCase);
}
