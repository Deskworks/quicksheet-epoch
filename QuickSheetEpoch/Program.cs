using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuickSheetEpoch;

class Program
{
    static async Task Main(string[] args)
    {
        await foreach (var line in ReadLines(Console.In))
        {
            JsonNode? msg;
            try { msg = JsonNode.Parse(line); }
            catch { continue; }

            var type = msg?["type"]?.GetValue<string>();
            var id = msg?["id"]?.GetValue<string>() ?? "";

            if (type == "init")
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    type = "register",
                    prefix = "epoch",
                    description = "Unix timestamp converter: epoch: now | epoch: <unix> | epoch: <date> | epoch: diff <t1> <t2> | epoch: add <unix> <duration>",
                    version = "1.0.0"
                }));
                continue;
            }

            if (type == "activate")
            {
                var cellValue = msg?["value"]?.GetValue<string>()?.Trim() ?? "";
                var query = cellValue.StartsWith("epoch:", StringComparison.OrdinalIgnoreCase)
                    ? cellValue["epoch:".Length..].Trim()
                    : cellValue.Trim();

                var rows = Resolve(query);

                var cells = rows.Select((text, i) => new { r = i, c = 0, v = text }).ToArray();
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    type = "write",
                    id,
                    cells
                }));
                continue;
            }
        }
    }

    static List<string> Resolve(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Equals("now", StringComparison.OrdinalIgnoreCase))
            return NowOutput();

        if (query.StartsWith("diff ", StringComparison.OrdinalIgnoreCase))
            return DiffOutput(query["diff ".Length..].Trim());

        if (query.StartsWith("add ", StringComparison.OrdinalIgnoreCase))
            return AddOutput(query["add ".Length..].Trim());

        // Try parse as unix timestamp (integer)
        if (long.TryParse(query, out long epoch))
            return EpochToDate(epoch);

        // Try parse as date string
        if (TryParseDate(query, out DateTimeOffset dto))
            return DateToEpoch(dto);

        return new List<string> { $"❓ Unknown: '{query}'", "Usage: epoch: now | epoch: <unix> | epoch: <ISO-date>", "       epoch: diff <t1> <t2> | epoch: add <unix> <duration>" };
    }

    static List<string> NowOutput()
    {
        var now = DateTimeOffset.UtcNow;
        var local = DateTimeOffset.Now;
        return new List<string>
        {
            $"🕐 Now",
            $"Unix:  {now.ToUnixTimeSeconds()}",
            $"Ms:    {now.ToUnixTimeMilliseconds()}",
            $"UTC:   {now:yyyy-MM-dd HH:mm:ss} UTC",
            $"Local: {local:yyyy-MM-dd HH:mm:ss zzz}",
            $"ISO:   {now:O}"
        };
    }

    static List<string> EpochToDate(long epoch)
    {
        // Auto-detect milliseconds (13-digit) vs seconds (10-digit)
        DateTimeOffset dto;
        bool isMs = epoch > 1_000_000_000_000L;
        try
        {
            dto = isMs
                ? DateTimeOffset.FromUnixTimeMilliseconds(epoch)
                : DateTimeOffset.FromUnixTimeSeconds(epoch);
        }
        catch
        {
            return new List<string> { $"❌ Out of range: {epoch}" };
        }

        var local = dto.ToLocalTime();
        var age = DateTimeOffset.UtcNow - dto;
        var ageStr = FormatAge(age);
        return new List<string>
        {
            $"🔢 Epoch → Date ({(isMs ? "ms" : "s")})",
            $"Input: {epoch}",
            $"UTC:   {dto:yyyy-MM-dd HH:mm:ss} UTC",
            $"Local: {local:yyyy-MM-dd HH:mm:ss zzz}",
            $"ISO:   {dto:O}",
            $"Age:   {ageStr}"
        };
    }

    static List<string> DateToEpoch(DateTimeOffset dto)
    {
        var seconds = dto.ToUnixTimeSeconds();
        var ms = dto.ToUnixTimeMilliseconds();
        var age = DateTimeOffset.UtcNow - dto;
        var ageStr = FormatAge(age);
        return new List<string>
        {
            $"📅 Date → Epoch",
            $"Input: {dto:yyyy-MM-dd HH:mm:ss zzz}",
            $"Unix:  {seconds}",
            $"Ms:    {ms}",
            $"Age:   {ageStr}"
        };
    }

    static List<string> DiffOutput(string args)
    {
        var parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return new List<string> { "Usage: epoch: diff <t1> <t2>", "t1/t2 = unix epoch (s or ms) or ISO date" };

        var t1 = ParseEpochOrDate(parts[0]);
        var t2 = ParseEpochOrDate(parts[1]);
        if (t1 == null) return new List<string> { $"❌ Cannot parse: {parts[0]}" };
        if (t2 == null) return new List<string> { $"❌ Cannot parse: {parts[1]}" };

        var diff = t2.Value - t1.Value;
        var absDiff = diff < TimeSpan.Zero ? -diff : diff;
        var sign = diff < TimeSpan.Zero ? "before" : "after";

        return new List<string>
        {
            $"⏱ Time Diff",
            $"T1:    {t1.Value:yyyy-MM-dd HH:mm:ss} UTC",
            $"T2:    {t2.Value:yyyy-MM-dd HH:mm:ss} UTC",
            $"Diff:  {FormatSpan(absDiff)} ({sign})",
            $"Days:  {absDiff.TotalDays:F2}",
            $"Hrs:   {absDiff.TotalHours:F2}",
            $"Secs:  {(long)absDiff.TotalSeconds}"
        };
    }

    static List<string> AddOutput(string args)
    {
        var parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return new List<string> { "Usage: epoch: add <unix-or-date> <duration>", "duration: 30d, 4h, 15m, 1y, -7d" };

        var base_ = ParseEpochOrDate(parts[0]);
        if (base_ == null) return new List<string> { $"❌ Cannot parse base: {parts[0]}" };

        if (!TryParseDuration(parts[1], out TimeSpan span))
            return new List<string> { $"❌ Cannot parse duration: {parts[1]}", "Examples: 30d, 4h, 15m, 1y, -7d" };

        var result = base_.Value + span;
        var label = span < TimeSpan.Zero ? "subtract" : "add";
        return new List<string>
        {
            $"➕ Epoch Add",
            $"Base:   {base_.Value:yyyy-MM-dd HH:mm:ss} UTC",
            $"Add:    {parts[1]} ({label})",
            $"Result: {result:yyyy-MM-dd HH:mm:ss} UTC",
            $"Unix:   {result.ToUnixTimeSeconds()}",
            $"ISO:    {result:O}"
        };
    }

    static DateTimeOffset? ParseEpochOrDate(string s)
    {
        if (long.TryParse(s, out long ep))
        {
            try
            {
                return ep > 1_000_000_000_000L
                    ? DateTimeOffset.FromUnixTimeMilliseconds(ep)
                    : DateTimeOffset.FromUnixTimeSeconds(ep);
            }
            catch { return null; }
        }
        if (TryParseDate(s, out DateTimeOffset dto)) return dto;
        return null;
    }

    static bool TryParseDate(string s, out DateTimeOffset dto)
    {
        var formats = new[]
        {
            "yyyy-MM-dd",
            "yyyy-MM-ddTHH:mm:ss",
            "yyyy-MM-ddTHH:mm:ssZ",
            "yyyy-MM-ddTHH:mm:sszzz",
            "yyyy-MM-dd HH:mm:ss",
            "MM/dd/yyyy",
            "dd-MM-yyyy"
        };
        foreach (var fmt in formats)
        {
            if (DateTimeOffset.TryParseExact(s, fmt, null,
                System.Globalization.DateTimeStyles.AssumeUniversal, out dto))
                return true;
        }
        return DateTimeOffset.TryParse(s, out dto);
    }

    static bool TryParseDuration(string s, out TimeSpan span)
    {
        span = default;
        if (string.IsNullOrWhiteSpace(s)) return false;

        var neg = s.StartsWith('-');
        var raw = neg ? s[1..] : s;

        if (raw.EndsWith('y') && int.TryParse(raw[..^1], out int years))
        {
            span = TimeSpan.FromDays(365 * years) * (neg ? -1 : 1);
            return true;
        }
        if (raw.EndsWith('d') && double.TryParse(raw[..^1], out double days))
        {
            span = TimeSpan.FromDays(days) * (neg ? -1 : 1);
            return true;
        }
        if (raw.EndsWith('h') && double.TryParse(raw[..^1], out double hours))
        {
            span = TimeSpan.FromHours(hours) * (neg ? -1 : 1);
            return true;
        }
        if (raw.EndsWith('m') && double.TryParse(raw[..^1], out double minutes))
        {
            span = TimeSpan.FromMinutes(minutes) * (neg ? -1 : 1);
            return true;
        }
        if (raw.EndsWith('s') && double.TryParse(raw[..^1], out double secs))
        {
            span = TimeSpan.FromSeconds(secs) * (neg ? -1 : 1);
            return true;
        }
        return false;
    }

    static string FormatAge(TimeSpan age)
    {
        var abs = age < TimeSpan.Zero ? -age : age;
        var suffix = age < TimeSpan.Zero ? "in the future" : "ago";
        return $"{FormatSpan(abs)} {suffix}";
    }

    static string FormatSpan(TimeSpan t)
    {
        if (t.TotalSeconds < 60) return $"{(int)t.TotalSeconds}s";
        if (t.TotalMinutes < 60) return $"{(int)t.TotalMinutes}m {t.Seconds}s";
        if (t.TotalHours < 24) return $"{(int)t.TotalHours}h {t.Minutes}m";
        if (t.TotalDays < 365) return $"{(int)t.TotalDays}d {t.Hours}h";
        var years = (int)(t.TotalDays / 365);
        var rem = (int)(t.TotalDays % 365);
        return $"{years}y {rem}d";
    }

    static async IAsyncEnumerable<string> ReadLines(TextReader reader)
    {
        string? line;
        while ((line = await reader.ReadLineAsync()) != null)
            yield return line;
    }
}
