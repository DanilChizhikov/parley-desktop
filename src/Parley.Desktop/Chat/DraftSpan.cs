namespace Parley.Desktop.Chat;

internal sealed record DraftSpan(int Start, int End)
{
    internal int Prefix { get; init; }
    internal int Suffix { get; init; }
    internal bool Bold { get; init; }
    internal bool Italic { get; init; }
    internal bool Heading { get; init; }
    internal bool Code { get; init; }
    internal bool Link { get; init; }
    internal bool Bullet { get; init; }
    internal int ContentStart => Start + Prefix;
    internal int ContentEnd => End - Suffix;

    internal bool Editing(int offset) => offset >= Start && offset < (Heading ? ContentStart : End);
}
