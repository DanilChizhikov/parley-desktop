using System.Text;

namespace Parley.Desktop.Files;

internal sealed record FileFormat(Encoding Encoding, string? NewLine);
