using System.Text.Json;

internal record QuotaWindow(string Bucket, string Slot, int Minutes, int Remaining, DateTimeOffset? Reset)
{
    public bool IsLow => Remaining <= 20;
}

internal record AccountUsage(List<QuotaWindow> Windows, string? Credits)
{
    public bool HasLowQuota => Windows.Any(window => window.IsLow);

    public static AccountUsage Parse(JsonElement reply)
    {
        var windows = new List<QuotaWindow>();
        string? credits = null;
        if (reply.TryGetProperty("rateLimits", out var primary))
            credits = ReadCredits(primary);
        if (reply.TryGetProperty("rateLimitsByLimitId", out var buckets) &&
            buckets.ValueKind == JsonValueKind.Object && buckets.EnumerateObject().Any())
        {
            foreach (var bucket in buckets.EnumerateObject().OrderBy(x => x.Name != "codex"))
            {
                Add(bucket.Name, bucket.Value);
                if (bucket.Name == "codex")
                    credits ??= ReadCredits(bucket.Value);
            }
        }
        else if (primary.ValueKind == JsonValueKind.Object)
        {
            Add(primary.TryGetProperty("limitId", out var id) ? id.GetString() ?? "codex" : "codex", primary);
        }
        return new(windows, credits);

        void Add(string key, JsonElement bucket)
        {
            foreach (var slot in new[] { "primary", "secondary" })
            {
                if (!bucket.TryGetProperty(slot, out var window) || window.ValueKind != JsonValueKind.Object ||
                    !window.TryGetProperty("usedPercent", out var used) || used.ValueKind != JsonValueKind.Number)
                    continue;
                var reset = window.TryGetProperty("resetsAt", out var time) && time.ValueKind == JsonValueKind.Number
                    ? DateTimeOffset.FromUnixTimeSeconds(time.GetInt64()) : (DateTimeOffset?)null;
                var minutes = window.TryGetProperty("windowDurationMins", out var duration) && duration.ValueKind == JsonValueKind.Number
                    ? duration.GetInt32() : 0;
                windows.Add(new(key, slot, minutes, 100 - Math.Clamp((int)Math.Round(used.GetDouble()), 0, 100), reset));
            }
        }
    }

    private static string? ReadCredits(JsonElement bucket)
    {
        if (bucket.ValueKind != JsonValueKind.Object ||
            !bucket.TryGetProperty("credits", out var credits) || credits.ValueKind != JsonValueKind.Object)
            return null;
        if (credits.TryGetProperty("unlimited", out var unlimited) && unlimited.ValueKind == JsonValueKind.True)
            return "不限额";
        return credits.TryGetProperty("balance", out var balance) ? balance.GetString() : null;
    }
}

internal record TokenUsage(long Input, long Cached, long Output, bool Partial = false, bool Available = true)
{
    public long Total => Input + Output;

    public static TokenUsage Read(string home, DateOnly day, TimeZoneInfo zone)
    {
        var total = new Counts();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var partial = false;
        var available = false;
        var foundDirectory = false;
        foreach (var folder in new[] { "sessions", "archived_sessions" })
        {
            var path = Path.Combine(home, folder);
            var pending = new Stack<string>();
            pending.Push(path);
            while (pending.TryPop(out var directory))
            {
                string[] files;
                try
                {
                    files = Directory.GetFiles(directory, "rollout-*.jsonl");
                    foundDirectory = true;
                }
                catch (DirectoryNotFoundException) when (directory == path) { continue; }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    partial = true;
                    continue;
                }
                try
                {
                    foreach (var child in Directory.EnumerateDirectories(directory, "*", new EnumerationOptions
                    {
                        AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
                    }))
                        pending.Push(child);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    partial = true;
                }
                foreach (var file in files)
                {
                    var name = Path.GetFileName(file);
                    if (seen.Contains(name))
                        continue;
                    try
                    {
                        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var reader = new StreamReader(stream);
                        var previous = new Counts();
                        var filePartial = false;
                        var validUsage = false;
                        while (reader.ReadLine() is { } line)
                        {
                            if (!line.Contains("\"token_count\"", StringComparison.Ordinal))
                                continue;
                            try
                            {
                                using var document = JsonDocument.Parse(line);
                                var root = document.RootElement;
                                if (!root.TryGetProperty("payload", out var payload) ||
                                    !payload.TryGetProperty("type", out var type) || type.GetString() != "token_count")
                                    continue;
                                if (payload.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Null)
                                    continue;
                                if (info.ValueKind != JsonValueKind.Object ||
                                    !info.TryGetProperty("total_token_usage", out var cumulative) ||
                                    !root.TryGetProperty("timestamp", out var timestamp) || !timestamp.TryGetDateTimeOffset(out var time))
                                {
                                    filePartial = true;
                                    continue;
                                }
                                var current = Counts.Parse(cumulative);
                                validUsage = true;
                                if (current == default &&
                                    info.TryGetProperty("model_context_window", out var context) &&
                                    context.ValueKind == JsonValueKind.Number &&
                                    cumulative.TryGetProperty("total_tokens", out var contextTotal) &&
                                    contextTotal.ValueKind == JsonValueKind.Number &&
                                    context.GetInt64() == contextTotal.GetInt64())
                                {
                                    previous = default;
                                    continue;
                                }
                                var delta = current - previous;
                                if (delta.Input < 0 || delta.Cached < 0 || delta.Output < 0)
                                    continue;
                                previous = current;
                                if (DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, zone).DateTime) == day)
                                    total += delta;
                            }
                            catch (JsonException)
                            {
                                filePartial |= !reader.EndOfStream || EndsWithNewline(stream);
                            }
                            catch (Exception error) when (error is InvalidOperationException or KeyNotFoundException or FormatException)
                            {
                                filePartial = true;
                            }
                        }
                        partial |= filePartial;
                        available |= !filePartial || validUsage;
                        if (!filePartial || validUsage) seen.Add(name);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        partial = true;
                    }
                }
            }
        }
        return new(total.Input, total.Cached, total.Output, partial, available || foundDirectory && !partial);
    }

    private static bool EndsWithNewline(FileStream stream)
    {
        Span<byte> tail = stackalloc byte[1];
        var length = stream.Length;
        return length > 0 && RandomAccess.Read(stream.SafeFileHandle, tail, length - 1) == 1 && tail[0] == (byte)'\n';
    }

    private readonly record struct Counts(long Input, long Cached, long Output)
    {
        public static Counts Parse(JsonElement value) => new(
            value.GetProperty("input_tokens").GetInt64(),
            value.GetProperty("cached_input_tokens").GetInt64(),
            value.GetProperty("output_tokens").GetInt64());
        public static Counts operator +(Counts a, Counts b) => new(a.Input + b.Input, a.Cached + b.Cached, a.Output + b.Output);
        public static Counts operator -(Counts a, Counts b) => new(a.Input - b.Input, a.Cached - b.Cached, a.Output - b.Output);
    }
}
