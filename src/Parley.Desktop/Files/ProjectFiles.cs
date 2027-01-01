using System.Text;
using System.Security.Cryptography;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Files;

internal sealed class ProjectFiles(string root, IReadOnlyList<ProjectFolder>? folders = null)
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
    internal IReadOnlyList<ProjectFolder> Folders { get; } = folders ?? [];

    internal string RelativePath(string path)
    {
        if (Folders.Count == 0)
            return Path.GetRelativePath(root, path);

        for (var i = 0; i < Folders.Count; i++)
        {
            var folder = Folders[i];
            var relative = Path.GetRelativePath(folder.Path, path);
            if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return Path.Combine(folder.Alias, relative);
        }
        throw new IOException("The path is outside the selected folders.");
    }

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
        var path = ResolveRelativePath(relative);
        return RegularPath.Check(path, directory);
    }

    internal Task<FileRevision> ReadRevisionAsync(string relative, CancellationToken token)
    {
        var path = ResolveRelativePath(relative);
        return ReadFileRevisionAsync(path, token);
    }

    internal async Task<(bool Saved, FileRevision Current)> SaveAsync(
        string relative, (string Text, FileFormat Format, FileRevision Expected) edit, CancellationToken token)
    {
        var path = ResolveRelativePath(relative);
        var directory = Path.GetDirectoryName(path) ?? throw new IOException("The file has no parent directory.");
        RegularPath.Check(directory, directory: true);
        var current = await ReadFileRevisionAsync(path, token);
        if (current != edit.Expected)
        {
            return (false, current);
        }

        var encoding = edit.Format.Encoding;
        var text = edit.Format.NewLine is { } newLine
            ? edit.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", newLine, StringComparison.Ordinal)
            : edit.Text;
        var bytes = new byte[encoding.Preamble.Length + encoding.GetByteCount(text)];
        encoding.Preamble.CopyTo(bytes);
        encoding.GetBytes(text, bytes.AsSpan(encoding.Preamble.Length));

        var name = $".parley-save-{Guid.NewGuid():N}.tmp";
        var temporary = Path.Combine(directory, name);
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 8192, useAsync: true))
            {
                await output.WriteAsync(bytes, token);
                output.Flush(flushToDisk: true);
            }

            if (current.Exists && !OperatingSystem.IsWindows())
            {
                try
                {
                    var mode = File.GetUnixFileMode(path);
                    File.SetUnixFileMode(temporary, mode);
                }
                catch (FileNotFoundException)
                {
                    return (false, default);
                }
            }

            RegularPath.Check(directory, directory: true);
            current = await ReadFileRevisionAsync(path, token);
            if (current != edit.Expected)
            {
                return (false, current);
            }

            token.ThrowIfCancellationRequested();
            try
            {
                if (current.Exists)
                {
                    File.Replace(temporary, path, destinationBackupFileName: null);
                }
                else
                {
                    File.Move(temporary, path);
                }
            }
            catch (IOException)
            {
                var updated = await ReadFileRevisionAsync(path, token);
                if (updated != current)
                {
                    return (false, updated);
                }

                throw;
            }

            return (true, FileRevision.FromBytes(bytes));
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private string ResolveRelativePath(string relative)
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
            if (part == ".." || IsMetadata(part) ||
                OperatingSystem.IsWindows() && (part.Contains(':') || part.EndsWith(' ') || part.EndsWith('.')))
            {
                throw new IOException("The file entry leaves the project or uses an internal path.");
            }
        }

        if (Folders.Count > 0)
        {
            var folder = Folders.FirstOrDefault(item => WorkspacePaths.Equal(item.Alias, parts[0]));
            if (folder is null)
                throw new IOException("Select a connected project folder.");
            var directory = RegularPath.Check(folder.Path, true);
            return parts.Length == 1 ? directory : Path.Combine(directory, Path.Combine(parts[1..]));
        }
        var basePath = Path.GetFullPath(root);
        return relative.Length == 0 ? basePath : Path.GetFullPath(relative, basePath);
    }

    private static async Task<FileRevision> ReadFileRevisionAsync(string path, CancellationToken token)
    {
        try
        {
            await using var input = RegularFileRead.Open(path);
            var digest = await SHA256.HashDataAsync(input, token);
            return new FileRevision(Convert.ToHexString(digest));
        }
        catch (FileNotFoundException)
        {
            return default;
        }
    }

    private ProjectFileEntry[] List(string relative, CancellationToken token)
    {
        if (Folders.Count > 0 && relative.Length == 0)
            return Folders.Select(folder => new ProjectFileEntry(folder.Alias, folder.Alias, true)).ToArray();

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

            var newLine = UniformNewLine(text);
            return new FilePreview(FilePreviewState.Text, text)
            {
                Format = new FileFormat(encoding, newLine),
                Revision = FileRevision.FromBytes(bytes)
            };
        }
        catch (DecoderFallbackException)
        {
            return new FilePreview(FilePreviewState.Binary);
        }
    }

    private static string? UniformNewLine(string text)
    {
        string? lineBreak = null;
        for (var i = 0; i < text.Length; i++)
        {
            var character = text[i];
            if (character is not ('\r' or '\n'))
            {
                continue;
            }

            var current = character == '\n' ? "\n" : "\r";
            if (character == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                current = "\r\n";
                i++;
            }

            if (lineBreak is not null && lineBreak != current)
            {
                return null;
            }

            lineBreak = current;
        }

        return lineBreak;
    }

    private static bool IsMetadata(string name) =>
        name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
        name.Equals(".parley", StringComparison.OrdinalIgnoreCase);
}
