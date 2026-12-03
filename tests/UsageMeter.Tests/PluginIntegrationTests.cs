using MacroDeck.Plugin.Testing;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using UsageMeter.Usage;

namespace UsageMeter.Tests;

[TestFixture]
public sealed class PluginIntegrationTests
{
	private static PluginTestHarness CreateHarness(FakeUsageFileReader reader) =>
		PluginTestHarness.Create(builder =>
		{
			builder
				.UseLocalization(Strings.LocalizationCatalog)
				.RegisterIntegration<PluginIntegration>();
			UsageServices.Add(builder.Services);
			builder.Services.AddSingleton<IUsageFileReader>(reader);
		});

	[Test]
	public async Task The_plugin_builds_and_initializes()
	{
		await using var harness = CreateHarness(new FakeUsageFileReader(null));

		Assert.DoesNotThrowAsync(harness.InitializeIntegrationsAsync);
	}

	[Test]
	public async Task The_refresh_and_open_claude_actions_are_declared()
	{
		await using var harness = CreateHarness(new FakeUsageFileReader(null));

		var integration = harness.Services.GetRequiredService<PluginIntegration>();

		Assert.That(integration.Actions.Select(a => a.Id), Is.EquivalentTo(new[] { RefreshUsageAction.ActionId, OpenClaudeAction.ActionId }));
	}

	[Test]
	public async Task Variables_report_the_cached_usage()
	{
		var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-11-26T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
		var reader = new FakeUsageFileReader(CacheJson.With(fetchedAt: clock.GetUtcNow().AddMinutes(-2), fiveHour: 30.4, sevenDay: 22));
		var monitor = new UsageMonitor(reader, clock, Serilog.Core.Logger.None);
		using var display = new UsageDisplayState(monitor);
		var integration = TestIntegration.Create(monitor, display);

		await monitor.PollAsync(CancellationToken.None);

		Assert.That((await integration.ReadAsync("five-hour-percent")).Value, Is.EqualTo(30d));
		Assert.That((await integration.ReadAsync("seven-day-percent")).Value, Is.EqualTo(22d));
		Assert.That((await integration.ReadAsync("usage-is-current")).Value, Is.EqualTo(true));
		Assert.That((await integration.ReadAsync("usage-age-minutes")).Value, Is.EqualTo(2d));
	}

	[Test]
	public async Task Variables_are_unavailable_without_data()
	{
		var monitor = new UsageMonitor(new FakeUsageFileReader(null), new ManualTimeProvider(), Serilog.Core.Logger.None);
		using var display = new UsageDisplayState(monitor);
		var integration = TestIntegration.Create(monitor, display);

		await monitor.PollAsync(CancellationToken.None);

		Assert.That((await integration.ReadAsync("five-hour-percent")).Value, Is.Null);
	}
}

[TestFixture]
public sealed class LocalizationTests
{
	[Test]
	public void The_catalog_is_scoped_to_the_plugin_id()
	{
		Assert.That(Strings.LocalizationCatalog.Scope, Is.EqualTo("plugin:local.claude-usage-meter-statusline"));
	}

	[Test]
	public void English_is_the_default_culture()
	{
		Assert.That(Strings.LocalizationCatalog.DefaultCulture, Is.EqualTo("en"));
		Assert.That(Strings.LocalizationCatalog.Cultures, Does.Contain("en"));
	}

	[Test]
	public void Every_key_the_default_culture_declares_resolves_to_text()
	{
		foreach (var key in Strings.LocalizationCatalog.KeysOf("en"))
		{
			Assert.That(Strings.LocalizationCatalog.TryGetTemplate("en", key, out var text), Is.True);
			Assert.That(text, Is.Not.Empty);
		}
	}
}

internal static class TestIntegration
{
	public static PluginIntegration Create(UsageMonitor monitor, UsageDisplayState display)
	{
		var refresher = new UsageRefresher(monitor, () => null, Serilog.Core.Logger.None);
		return new PluginIntegration(
			Serilog.Core.Logger.None,
			new MacroDeck.Plugin.Hosting.PluginMetadata { Id = "local.claude-usage-meter-statusline", Name = "Test", Version = "0.0.0" },
			display,
			refresher,
			new AutoRefreshScheduler(monitor, refresher, TimeProvider.System, Serilog.Core.Logger.None));
	}
}
