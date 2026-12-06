using System.Globalization;

namespace Parley.Desktop.Chat.Usage;

internal static class CostText
{
    internal static string Format(decimal cost, bool estimated)
    {
        var culture = CultureInfo.InvariantCulture;
        var amount = cost switch
        {
            0m => "$0",
            < 0.01m => "<$0.01",
            < 10m => "$" + cost.ToString("0.00", culture),
            _ => "$" + cost.ToString("0.0", culture),
        };
        return estimated && cost > 0 ? "≈" + amount : amount;
    }
}
