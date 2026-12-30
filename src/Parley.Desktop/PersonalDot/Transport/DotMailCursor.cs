using System.Globalization;

namespace Parley.Desktop.PersonalDot.Transport;

internal readonly record struct DotMailCursor(uint Validity, uint LastUid)
{
    internal const uint PageUids = 8;
    internal const uint InitialUids = 128;

    internal static DotMailCursor Start(string? value, uint validity, uint nextUid)
    {
        var parts = value?.Split(':');
        if (parts is { Length: 2 } && uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var previous) &&
            uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var last) && previous == validity && last < nextUid)
        {
            return new DotMailCursor(validity, last);
        }

        var start = nextUid > InitialUids ? nextUid - InitialUids - 1 : 0;
        return new DotMailCursor(validity, start);
    }

    internal uint End(uint nextUid) => (uint)Math.Min((ulong)LastUid + PageUids, nextUid - 1UL);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Validity}:{LastUid}");
}
