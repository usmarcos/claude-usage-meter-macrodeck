using System.Text.Json;

namespace UsageMeter.Usage;

/// <summary>
/// Reads <c>~/.claude/rate_limits.json</c>, which a Claude Code <c>statusLine</c> command writes from the
/// <c>rate_limits</c> object Claude Code passes it: <c>{ "ts": seconds, "five_hour": { "used_percentage", "resets_at" }, "seven_day": {...} }</c>.
/// Newer Claude Code versions no longer fill <c>cachedUsageUtilization</c>, so this is the limits source for them.
/// </summary>
public static class StatusLineLimitsParser
{
	public static string FilePath()
	{
		var configDirectory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
		var directory = string.IsNullOrWhiteSpace(configDirectory)
			? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude")
			: configDirectory;
		return System.IO.Path.Combine(directory, "rate_limits.json");
	}

	public static UsageSnapshot? Parse(ReadOnlyMemory<byte> json)
	{
		try
		{
			using var document = JsonDocument.Parse(json);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("ts", out var tsElement)
				|| !tsElement.TryGetInt64(out var ts))
			{
				return null;
			}

			var fiveHour = ParseWindow(root, "five_hour");
			var sevenDay = ParseWindow(root, "seven_day");
			if (fiveHour is null && sevenDay is null)
			{
				return null;
			}

			return new UsageSnapshot(fiveHour, sevenDay, DateTimeOffset.FromUnixTimeSeconds(ts), UsageSource.StatusLine);
		}
		catch (Exception ex) when (ex is JsonException or ArgumentOutOfRangeException)
		{
			return null;
		}
	}

	private static UsageWindow? ParseWindow(JsonElement root, string name)
	{
		if (!root.TryGetProperty(name, out var window)
			|| window.ValueKind != JsonValueKind.Object
			|| !window.TryGetProperty("used_percentage", out var percent)
			|| !percent.TryGetDouble(out var value)
			|| double.IsNaN(value))
		{
			return null;
		}

		DateTimeOffset? resetsAt = null;
		if (window.TryGetProperty("resets_at", out var resets) && resets.TryGetInt64(out var seconds))
		{
			resetsAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
		}

		return new UsageWindow(value, resetsAt);
	}
}
