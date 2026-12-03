using Microsoft.Extensions.DependencyInjection;

namespace UsageMeter.Usage;

public static class UsageServices
{
	public static IServiceCollection Add(IServiceCollection services)
	{
		services.AddSingleton(TimeProvider.System);
		services.AddSingleton<IUsageFileReader>(_ => new SharedFileReader(ClaudeConfigLocator.ConfigFilePath()));
		services.AddSingleton(_ => new TranscriptReader(TranscriptReader.DefaultProjectsDirectory()));
		services.AddSingleton(provider => new UsageMonitor(
			provider.GetRequiredService<IUsageFileReader>(),
			provider.GetRequiredService<TimeProvider>(),
			provider.GetRequiredService<Serilog.ILogger>(),
			provider.GetRequiredService<TranscriptReader>(),
			new SharedFileReader(StatusLineLimitsParser.FilePath())));
		services.AddHostedService(provider => provider.GetRequiredService<UsageMonitor>());
		services.AddSingleton<UsageDisplayState>();
		services.AddSingleton<UsageRefresher>(provider => new UsageRefresher(
			provider.GetRequiredService<UsageMonitor>(),
			provider.GetRequiredService<Serilog.ILogger>()));
		services.AddSingleton<AutoRefreshScheduler>();
		services.AddHostedService(provider => provider.GetRequiredService<AutoRefreshScheduler>());
		return services;
	}
}
