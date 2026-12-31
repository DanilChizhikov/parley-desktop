namespace Parley.Desktop.Chat;

internal sealed class Proposal
{
    public required string Title { get; init; }
    public required string Why { get; init; }
    public required string A { get; init; }
    public required string B { get; init; }
    public required string C { get; init; }
    internal char? Choice { get; set; }
    internal bool Valid => !string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(Why) &&
        !string.IsNullOrWhiteSpace(A) && !string.IsNullOrWhiteSpace(B) && !string.IsNullOrWhiteSpace(C);

    internal string Option(char choice) => choice switch { 'B' => B, 'C' => C, _ => A };
}
