using System.Text.Json;

namespace Parley.Desktop.Chat.Lead;

internal sealed record LeadReview(string Decision, string Feedback)
{
    internal static LeadReview Parse(string content)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, MaxDepth = 8 };
        var result = JsonSerializer.Deserialize<LeadReview>(LeadPlan.Unwrap(content), options);
        if (result is null || result.Decision is not ("accepted" or "revise" or "blocked") ||
            string.IsNullOrWhiteSpace(result.Feedback) || result.Feedback.Length > 16000)
        {
            throw new InvalidDataException("The reviewer returned an invalid decision.");
        }
        return result;
    }
}
