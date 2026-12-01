using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal sealed record CreditsDay(DateTimeOffset First, DateTimeOffset Last, decimal LastBalance,
    decimal Estimate, bool HasEstimate)
{
    public static CreditsDay Observe(CreditsDay? previous, DateTimeOffset at, decimal balance)
    {
        if (previous is null || previous.Last.Date != at.Date)
            return new(at, at, balance, 0m, false);
        if (at <= previous.Last) return previous;
        var decrease = balance < previous.LastBalance ? previous.LastBalance - balance : 0m;
        return previous with { Last = at, LastBalance = balance,
            Estimate = previous.Estimate + decrease, HasEstimate = true };
    }

    public static decimal? ParseBalance(string? value) =>
        decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var balance) ? balance : null;

    public static string? PoolKey(JsonElement account)
    {
        if (StringValue("type") != "chatgpt") return null;
        var email = StringValue("email");
        var plan = StringValue("planType");
        // The public account response identifies the personal account by email.
        // Organization plans can have multiple workspaces and expose no workspace ID.
        if (string.IsNullOrWhiteSpace(email) || plan is not ("free" or "go" or "plus" or "pro")) return null;
        var identity = Encoding.UTF8.GetBytes("codex-personal:" + email.Trim().ToUpperInvariant());
        return Convert.ToHexString(SHA256.HashData(identity));

        string? StringValue(string name) => account.TryGetProperty(name, out var field) &&
            field.ValueKind == JsonValueKind.String ? field.GetString() : null;
    }
}
