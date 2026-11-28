using System.Text.Json;

using var reply = JsonDocument.Parse("""
{"rateLimits":{"limitId":"codex","primary":{"usedPercent":82,"windowDurationMins":300,"resetsAt":1795610000},"credits":{"balance":"0","hasCredits":false}}}
""");
var account = AccountUsage.Parse(reply.RootElement);
if (account.Credits != "0" || account.Windows.Single().Remaining != 18)
    throw new Exception("A reported zero and the remaining quota must be preserved.");
using var missing = JsonDocument.Parse("""{"rateLimits":{"limitId":"codex"}}""");
if (AccountUsage.Parse(missing.RootElement).Credits is not null)
    throw new Exception("Missing credit balance must remain unknown.");
using var multiple = JsonDocument.Parse("""
{"rateLimits":{"limitId":"codex","primary":{"usedPercent":99}},"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":45}},"special":{"secondary":{"usedPercent":75}}}}
""");
if (!AccountUsage.Parse(multiple.RootElement).Windows.Select(w => w.Remaining).SequenceEqual([55, 25]))
    throw new Exception("The compatibility bucket must not duplicate the newer multi-bucket view.");

var directory = Directory.CreateTempSubdirectory();
try
{
    var sessions = Directory.CreateDirectory(Path.Combine(directory.FullName, "sessions"));
    var archive = Directory.CreateDirectory(Path.Combine(directory.FullName, "archived_sessions"));
    File.WriteAllLines(Path.Combine(sessions.FullName, "rollout-example.jsonl"),
    [
        Event("2026-11-24T23:59:00Z", 100, 20, 10),
        Event("2026-11-25T00:01:00Z", 160, 50, 25),
        Event("2026-11-25T00:01:00Z", 160, 50, 25),
        """{"timestamp":"2026-11-25T00:02:00Z","payload":{"type":"token_count","info":{"model_context_window":5000,"total_token_usage":{"input_tokens":0,"cached_input_tokens":0,"output_tokens":0,"total_tokens":5000}}}}""",
        Event("2026-11-25T00:03:00Z", 15, 5, 4),
        "{"
    ]);
    File.Copy(Path.Combine(sessions.FullName, "rollout-example.jsonl"),
        Path.Combine(archive.FullName, "rollout-example.jsonl"));
    File.WriteAllLines(Path.Combine(archive.FullName, "rollout-other.jsonl"),
        [Event("2026-11-25T00:04:00Z", 5, 1, 1)]);
    var tokens = TokenUsage.Read(directory.FullName, new DateOnly(2026, 11, 25), TimeZoneInfo.Utc);
    if (tokens.Input != 80 || tokens.Cached != 36 || tokens.Output != 20 || tokens.Total != 100)
        throw new Exception("Daily deltas must handle duplicates, archived sessions and context-limit events.");

    var damaged = Directory.CreateDirectory(Path.Combine(directory.FullName, "damaged", "sessions"));
    File.WriteAllLines(Path.Combine(damaged.FullName, "rollout-malformed.jsonl"),
        ["""{"payload":{"type":"token_count","info":{}}}"""]);
    var unknown = TokenUsage.Read(damaged.Parent!.FullName, new DateOnly(2026, 11, 25), TimeZoneInfo.Utc);
    if (unknown.Available || !unknown.Partial)
        throw new Exception("Damaged-only usage must not be displayed as zero.");
}
finally { directory.Delete(true); }
if (args.Contains("--check-installed-codex"))
{
    Environment.SetEnvironmentVariable("PATH", string.Join(Path.PathSeparator,
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine),
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User)));
    if (!File.Exists(CodexClient.ResolveExecutable()))
        throw new Exception("Codex must resolve from the standard Windows launch environment.");
    Console.WriteLine("Codex resolves from the standard Windows launch environment.");
}
Console.WriteLine("Usage checks passed.");

static string Event(string timestamp, int input, int cached, int output) => JsonSerializer.Serialize(new
{
    timestamp,
    type = "event_msg",
    payload = new
    {
        type = "token_count",
        info = new
        {
            total_token_usage = new { input_tokens = input, cached_input_tokens = cached, output_tokens = output },
            last_token_usage = new { input_tokens = input, cached_input_tokens = cached, output_tokens = output }
        }
    }
});
