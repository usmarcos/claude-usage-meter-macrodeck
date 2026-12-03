using System.Text.Json;
using MacroDeck.Ui.Config;

namespace UsageMeter.Widgets;

public static class UsageWidgetLayouts
{
	public const string Auto = "auto";
	public const string Horizontal = "horizontal";
	public const string Vertical = "vertical";
}

public static class UsageWidgetStyles
{
	public const string Ring = "ring";
	public const string Bar = "bar";
}

/// <summary>The meters a usage tile can show, each with its own title, percentage and detail line.</summary>
public enum Meter
{
	FiveHour,
	SevenDay,
	Context,
}

/// <summary>The kinds of text inside every meter, switched on and off together on the General tab.</summary>
public enum TileElement
{
	Titles,
	Percentages,
	Details,
}

/// <summary>A usage tile's stored configuration, read defensively: the client may store any valid shape.</summary>
public sealed record UsageWidgetSettings(
	string Style,
	IReadOnlySet<Meter> Meters,
	IReadOnlySet<TileElement> Elements,
	bool ShowUpdated,
	UiThresholds? StoredThresholds,
	string? BackgroundColor,
	IReadOnlyDictionary<TileText, TextStyle> TextStyles,
	double AutoRefreshMinutes =UsageWidgetSettings.DefaultAutoRefreshMinutes,
	long? ContextWindow = null,
	string Layout = UsageWidgetLayouts.Auto)
{
	public const string LayoutKey = "layout";
	public const string AutoRefreshKey = "autoRefreshMinutes";
	public const string ContextWindowKey = "contextWindow";
	public const double DefaultAutoRefreshMinutes = 0;
	public static readonly double[] AutoRefreshChoices = [0, 0.5, 2, 5, 10, 15, 30];
	public const string ContextWindowAuto = "auto";

	public const string StyleKey = "style";
	public const string ShowUpdatedKey = "showUpdated";
	public const string ThresholdsKey = "thresholds";

	/// <summary>Written by version 0.1.0 as one choice; still read so those tiles keep their selection.</summary>
	private const string LegacyMetricsKey = "metrics";

	public static readonly UiThresholds DefaultThresholds = new([
		new UiThresholdBand("ok", "#34c759"),
		new UiThresholdBand("warn", "#ffcc00", 70),
		new UiThresholdBand("high", "#ff3b30", 90),
	]);

	public static string ElementKey(TileElement element) => element switch
	{
		TileElement.Titles => "showTitles",
		TileElement.Percentages => "showPercentages",
		TileElement.Details => "showDetails",
		_ => throw new ArgumentOutOfRangeException(nameof(element)),
	};

	public static bool DefaultShows(Meter meter) => meter != Meter.Context;

	public static string MeterKey(Meter meter) => meter switch
	{
		Meter.FiveHour => "showFiveHour",
		Meter.SevenDay => "showSevenDay",
		Meter.Context => "showContext",
		_ => throw new ArgumentOutOfRangeException(nameof(meter)),
	};

	/// <summary>
	/// A new tile starts with Refresh Claude usage as its visible Short Press action, so the user sees it in the action
	/// editor and can replace it. The block shape is the one Macro Deck itself writes for a default action.
	/// </summary>
	public static string BuildDefaultData(string integrationId)
	{
		var data = new Dictionary<string, object?>
		{
			[StyleKey] = UsageWidgetStyles.Ring,
			[LayoutKey] = UsageWidgetLayouts.Auto,
			[MeterKey(Meter.FiveHour)] = true,
			[MeterKey(Meter.SevenDay)] = true,
			[MeterKey(Meter.Context)] = false,
			[ElementKey(TileElement.Titles)] = true,
			[ElementKey(TileElement.Percentages)] = true,
			[ElementKey(TileElement.Details)] = true,
			[ShowUpdatedKey] = true,
			[AutoRefreshKey] = DefaultAutoRefreshMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
			[ContextWindowKey] = ContextWindowAuto,
			["flows"] = new object[]
			{
				new Dictionary<string, object?>
				{
					["triggerId"] = "onShortPress",
					["triggerType"] = "onShortPress",
					["children"] = new object[]
					{
						new Dictionary<string, object?>
						{
							["id"] = "refresh-usage-default",
							["type"] = "action",
							["blockType"] = integrationId + "." + RefreshUsageAction.ActionId,
							["label"] = "Refresh Claude usage",
							["color"] = "#3b82f6",
							["integrationId"] = integrationId,
							["actionId"] = RefreshUsageAction.ActionId,
							["parameters"] = Array.Empty<object>(),
						},
					},
				},
			},
		};

		// Every text's style starts stored at its default. Fields a config tree shows must already have their
		// stored value; otherwise opening a text category fills them in and the editor reports unsaved changes.
		foreach (var text in Enum.GetValues<TileText>())
		{
			data[TextStyleKeys.Size(text)] = TextStyle.DefaultScale;
			data[TextStyleKeys.Color(text)] = Palette.DefaultColor(text);
			data[TextStyleKeys.Font(text)] = string.Empty;
		}

		return JsonSerializer.Serialize(data);
	}

	/// <summary>Permissive on purpose: the standard appearance keys, text style keys and the flows list must be accepted too.</summary>
	public const string DataSchema = """
		{
		  "type": "object",
		  "properties": {
		    "style": { "type": "string" },
		    "layout": { "type": "string" },
		    "showFiveHour": { "type": "boolean" },
		    "showSevenDay": { "type": "boolean" },
		    "showContext": { "type": "boolean" },
		    "showTitles": { "type": "boolean" },
		    "showPercentages": { "type": "boolean" },
		    "showDetails": { "type": "boolean" },
		    "showUpdated": { "type": "boolean" },
		    "autoRefreshMinutes": { "type": "string" },
		    "contextWindow": { "type": "string" },
		    "thresholds": {},
		    "flows": { "type": "array" },
		    "border": { "type": "object" },
		    "backgroundColor": { "type": "string" }
		  }
		}
		""";

	public UiThresholds Thresholds => StoredThresholds ?? DefaultThresholds;

	public TextStyle Text(TileText text) => TextStyles.TryGetValue(text, out var style) ? style : TextStyle.Default;

	public bool Shows(Meter meter) => Meters.Contains(meter);

	public bool Shows(TileElement element) => Elements.Contains(element);

	public static UsageWidgetSettings Read(JsonElement data)
	{
		var style = ReadString(data, StyleKey) is UsageWidgetStyles.Bar ? UsageWidgetStyles.Bar : UsageWidgetStyles.Ring;

		var legacy = ReadString(data, LegacyMetricsKey);
		var meters = new HashSet<Meter>();
		if (ReadBool(data, MeterKey(Meter.FiveHour)) ?? legacy is null or "both" or "five-hour")
		{
			meters.Add(Meter.FiveHour);
		}

		if (ReadBool(data, MeterKey(Meter.SevenDay)) ?? legacy is null or "both" or "seven-day")
		{
			meters.Add(Meter.SevenDay);
		}

		if (ReadBool(data, MeterKey(Meter.Context)) ?? false)
		{
			meters.Add(Meter.Context);
		}

		if (meters.Count == 0)
		{
			meters.Add(Meter.FiveHour);
		}

		var elements = Enum.GetValues<TileElement>()
			.Where(element => ReadBool(data, ElementKey(element)) ?? true)
			.ToHashSet();

		UiThresholds? thresholds = null;
		if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty(ThresholdsKey, out var raw))
		{
			_ = UiThresholds.TryParse(raw, out thresholds);
		}

		var appearance = UiWidgetAppearance.Read(data);
		var textStyles = Enum.GetValues<TileText>().ToDictionary(text => text, text => TextStyleKeys.Read(data, text));
		return new UsageWidgetSettings(
			style,
			meters,
			elements,
			ReadBool(data, ShowUpdatedKey) ?? true,
			thresholds,
			appearance.BackgroundColor,
			textStyles,
			ReadAutoRefresh(data),
			ReadContextWindow(data),
			ReadString(data, LayoutKey) switch
			{
				UsageWidgetLayouts.Horizontal => UsageWidgetLayouts.Horizontal,
				UsageWidgetLayouts.Vertical => UsageWidgetLayouts.Vertical,
				_ => UsageWidgetLayouts.Auto,
			});
	}

	private static long? ReadContextWindow(JsonElement data) =>
		ReadString(data, ContextWindowKey) is { } window && long.TryParse(window, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var size) && size > 0 ? size : null;

	private static double ReadAutoRefresh(JsonElement data) =>
		ReadString(data, AutoRefreshKey) is { } text
		&& double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var minutes)
		&& AutoRefreshChoices.Contains(minutes)
			? minutes
			: DefaultAutoRefreshMinutes;

	internal static string? ReadString(JsonElement data, string key) =>
		data.ValueKind == JsonValueKind.Object
		&& data.TryGetProperty(key, out var value)
		&& value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;

	internal static bool? ReadBool(JsonElement data, string key) =>
		data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value)
			? value.ValueKind switch
			{
				JsonValueKind.True => true,
				JsonValueKind.False => false,
				_ => null,
			}
			: null;
}
