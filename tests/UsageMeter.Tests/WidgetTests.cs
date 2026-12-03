using System.Text.Json;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using NUnit.Framework;
using UsageMeter.Usage;
using UsageMeter.Widgets;

namespace UsageMeter.Tests;

[TestFixture]
public sealed class WidgetTests
{
	private static void BuildTree(UiSurface surface, MacroDeck.Ui.Dsl.UiElement root)
	{
		using var view = new UiView(surface, root);
		Assert.That(view.Tree, Is.Not.Null);
	}

	private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

	[Test]
	public void New_tiles_start_with_refresh_as_a_visible_short_press_action()
	{
		var data = Json(UsageWidgetSettings.BuildDefaultData("local.claude-usage-meter-statusline"));

		var flow = data.GetProperty("flows")[0];
		var block = flow.GetProperty("children")[0];

		Assert.That(flow.GetProperty("triggerType").GetString(), Is.EqualTo("onShortPress"));
		Assert.That(block.GetProperty("blockType").GetString(), Is.EqualTo("local.claude-usage-meter-statusline.refresh-usage"));
		Assert.That(block.GetProperty("actionId").GetString(), Is.EqualTo(RefreshUsageAction.ActionId));
	}

	[Test]
	public void Text_styles_and_elements_fall_back_to_defaults_and_read_stored_values()
	{
		var settings = UsageWidgetSettings.Read(Json("""
			{"fiveHourPercentSize": 150, "fiveHourPercentColor": "#112233", "fiveHourTitleFont": "", "showDetails": false}
			"""));

		Assert.That(settings.Text(TileText.FiveHourPercent).Scale, Is.EqualTo(1.5));
		Assert.That(settings.Text(TileText.FiveHourPercent).Color, Is.EqualTo("#112233"));
		Assert.That(settings.Text(TileText.FiveHourTitle).FontFaceId, Is.Null);
		Assert.That(settings.Text(TileText.SevenDayTitle), Is.EqualTo(TextStyle.Default));
		Assert.That(settings.Shows(TileElement.Details), Is.False);
		Assert.That(settings.Shows(TileElement.Titles), Is.True);
	}

	[Test]
	public void A_tile_with_every_meter_off_still_shows_the_five_hour_meter()
	{
		var settings = UsageWidgetSettings.Read(Json("""{"showFiveHour":false,"showSevenDay":false,"showContext":false}"""));

		Assert.That(settings.Meters, Is.EquivalentTo(new[] { Meter.FiveHour }));
	}

	[TestCase("""{"style":"ring","metrics":"both"}""")]
	[TestCase("""{"style":"ring","showFiveHour":true,"showSevenDay":true,"showContext":true}""")]
	[TestCase("""{"style":"bar","showFiveHour":false,"showSevenDay":false,"showContext":false}""")]
	[TestCase("""{"style":"bar","layout":"vertical","showContext":true}""")]
	[TestCase("""{"style":"ring","layout":"vertical","showContext":true,"showTitles":false}""")]
	[TestCase("""{"style":"ring","layout":"horizontal","showContext":true}""")]
	[TestCase("""{"style":"bar","metrics":"five-hour","showTitles":false,"fiveHourPercentSize":250}""")]
	[TestCase("""{"style":"ring","metrics":"seven-day","showPercentages":false,"showDetails":false,"showUpdated":false}""")]
	public void The_tile_tree_builds(string json)
	{
		var settings = UsageWidgetSettings.Read(Json(json));
		var root = UsageWidgetView.Build(settings, new UiState<UsageDisplay>(UsageDisplay.Sample));

		Assert.DoesNotThrow(() => BuildTree(new UiSurface { Kind = UiSurfaceKinds.Widget, SessionMode = UiSessionModes.Shared }, root));
	}

	[Test]
	public void The_configuration_tree_builds()
	{
		var root = UsageWidgetConfigView.Build(Json(UsageWidgetSettings.BuildDefaultData("local.claude-usage-meter-statusline")));

		Assert.DoesNotThrow(() => BuildTree(new UiSurface { Kind = UiSurfaceKinds.Config, SessionMode = UiSessionModes.Exclusive }, root));
	}

	[TestCase("""{"metrics":"five-hour"}""", true, false, false)]
	[TestCase("""{"metrics":"seven-day"}""", false, true, false)]
	[TestCase("""{}""", true, true, false)]
	[TestCase("""{"metrics":"both","showSevenDay":false,"showContext":true}""", true, false, true)]
	public void Meters_read_new_toggles_and_the_old_choice(string json, bool fiveHour, bool sevenDay, bool context)
	{
		var settings = UsageWidgetSettings.Read(Json(json));

		Assert.That(settings.Shows(Meter.FiveHour), Is.EqualTo(fiveHour));
		Assert.That(settings.Shows(Meter.SevenDay), Is.EqualTo(sevenDay));
		Assert.That(settings.Shows(Meter.Context), Is.EqualTo(context));
	}

	[Test]
	public void A_stored_default_colour_follows_the_default()
	{
		var settings = UsageWidgetSettings.Read(Json("""{"fiveHourTitleColor":"#9AA0AA","fiveHourPercentColor":"#ff0000"}"""));

		Assert.That(settings.Text(TileText.FiveHourTitle).Color, Is.Null);
		Assert.That(settings.Text(TileText.FiveHourPercent).Color, Is.EqualTo("#ff0000"));
	}
}
