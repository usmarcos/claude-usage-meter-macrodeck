namespace UsageMeter.Usage;

/// <summary>One usage limit window as reported by Claude Code.</summary>
/// <param name="Percent">Used share of the window, 0 to 100.</param>
/// <param name="ResetsAt">When the window resets, if known.</param>
public sealed record UsageWindow(double Percent, DateTimeOffset? ResetsAt)
{
	public bool HasResetBy(DateTimeOffset now) => ResetsAt is { } resetsAt && resetsAt <= now;

	/// <summary>
	/// The share to show at <paramref name="now"/>. After the reset time the stored value belongs to the
	/// previous window, so the only honest number is 0 until fresh data arrives.
	/// </summary>
	public double PercentAt(DateTimeOffset now) => HasResetBy(now) ? 0 : Math.Clamp(Percent, 0, 100);

	public TimeSpan? TimeUntilReset(DateTimeOffset now) =>
		ResetsAt is { } resetsAt ? (resetsAt > now ? resetsAt - now : TimeSpan.Zero) : null;
}

/// <summary>The latest Claude Code conversation, as its transcript last recorded it.</summary>
public sealed record SessionInfo(string? Model, string? Project, long? ContextTokens);

public enum UsageSource
{
	ClaudeCodeCache,
	Transcript,
	StatusLine,
}

/// <summary>A reading of the Claude usage limits at one moment.</summary>
public sealed record UsageSnapshot(
	UsageWindow? FiveHour,
	UsageWindow? SevenDay,
	DateTimeOffset FetchedAt,
	UsageSource Source,
	SessionInfo? Session = null)
{
	public bool HasLimits => FiveHour is not null || SevenDay is not null;

	public TimeSpan AgeAt(DateTimeOffset now) => now > FetchedAt ? now - FetchedAt : TimeSpan.Zero;

	public bool IsStaleAt(DateTimeOffset now, TimeSpan maxAge) => AgeAt(now) > maxAge;
}
