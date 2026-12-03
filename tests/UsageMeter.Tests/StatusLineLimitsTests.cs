using System.Text;
using NUnit.Framework;
using UsageMeter.Usage;

namespace UsageMeter.Tests;

[TestFixture]
public sealed class StatusLineLimitsTests
{
	private static ReadOnlyMemory<byte> Bytes(string json) => Encoding.UTF8.GetBytes(json);

	[Test]
	public void Parse_ReadsBothWindows()
	{
		var snapshot = StatusLineLimitsParser.Parse(Bytes(
			"""{"ts":1796322342,"five_hour":{"used_percentage":29,"resets_at":1796334600},"seven_day":{"used_percentage":33.5,"resets_at":1796839200}}"""));

		Assert.That(snapshot, Is.Not.Null);
		Assert.That(snapshot!.Source, Is.EqualTo(UsageSource.StatusLine));
		Assert.That(snapshot.FiveHour!.Percent, Is.EqualTo(29));
		Assert.That(snapshot.SevenDay!.Percent, Is.EqualTo(33.5));
		Assert.That(snapshot.FiveHour.ResetsAt, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(1796334600)));
		Assert.That(snapshot.FetchedAt, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(1796322342)));
	}

	[TestCase("")]
	[TestCase("{")]
	[TestCase("""{"ts":1,"five_hour":{},"seven_day":{}}""")]
	[TestCase("""{"five_hour":{"used_percentage":5}}""")]
	public void Parse_ReturnsNullForUnusableInput(string json)
	{
		Assert.That(StatusLineLimitsParser.Parse(Bytes(json)), Is.Null);
	}

	[Test]
	public void FromRateLimitStream_ConvertsTheEventToTheFileFormat()
	{
		var stream = """
			{"type":"system"}
			{"type":"rate_limit_event","rate_limit_info":{"unifiedWindows":{"five_hour":{"utilization":0.32,"resetsAt":1796334600},"seven_day":{"utilization":0.34,"resetsAt":1796839200}}}}
			""";

		var json = StatusLineLimitsParser.FromRateLimitStream(stream, DateTimeOffset.FromUnixTimeSeconds(1796323829));
		var snapshot = StatusLineLimitsParser.Parse(Bytes(json!));

		Assert.That(snapshot!.FiveHour!.Percent, Is.EqualTo(32));
		Assert.That(snapshot.SevenDay!.Percent, Is.EqualTo(34));
		Assert.That(snapshot.SevenDay.ResetsAt, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(1796839200)));
	}

	[Test]
	public void FromRateLimitStream_ReturnsNullWithoutTheEvent()
	{
		Assert.That(StatusLineLimitsParser.FromRateLimitStream("{\"type\":\"result\"}", DateTimeOffset.UtcNow), Is.Null);
	}
}
