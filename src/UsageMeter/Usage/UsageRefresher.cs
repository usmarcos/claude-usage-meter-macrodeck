using System.Diagnostics;
using Serilog;

namespace UsageMeter.Usage;

public enum RefreshOutcome
{
	Refreshed,
	AlreadyRunning,
	ClaudeNotFound,
	Failed,
}

/// <summary>
/// Asks the user's own Claude Code to fetch fresh usage by making one minimal headless call (its stream carries the limit windows). Claude
/// Code then updates its usage cache, which <see cref="UsageMonitor"/> reads. The plugin starts the unmodified
/// Claude Code binary and reads nothing it returns; no tokens are used (verified: total_cost_usd 0, 0 tokens).
/// </summary>
public sealed class UsageRefresher : IDisposable
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

	private readonly UsageMonitor _monitor;
	private readonly Func<string?> _locateClaude;
	private readonly ILogger _logger;
	private readonly SemaphoreSlim _gate = new(1, 1);

	public UsageRefresher(UsageMonitor monitor, ILogger logger)
		: this(monitor, ClaudeCliLocator.Find, logger)
	{
	}

	public UsageRefresher(UsageMonitor monitor, Func<string?> locateClaude, ILogger logger)
	{
		_monitor = monitor;
		_locateClaude = locateClaude;
		_logger = logger.ForContext<UsageRefresher>();
	}

	public void Dispose() => _gate.Dispose();

	/// <summary>
	/// Starts a refresh in the background and returns at once, so a tile press is answered immediately and the
	/// tile shows "Refreshing" until fresh data arrives. Returns false when Claude Code cannot be found.
	/// </summary>
	public bool TryStart()
	{
		if (_locateClaude() is null)
		{
			return false;
		}

		_ = Task.Run(async () =>
		{
			try
			{
				await RefreshAsync(CancellationToken.None).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
			{
				_logger.Warning(ex, "Background usage refresh failed");
			}
		});
		return true;
	}

	public async Task<RefreshOutcome> RefreshAsync(CancellationToken cancellationToken)
	{
		// One refresh at a time: repeated presses while Claude Code is still answering do nothing extra.
		if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
		{
			return RefreshOutcome.AlreadyRunning;
		}

		try
		{
			var claude = _locateClaude();
			if (claude is null)
			{
				_logger.Warning("Claude Code was not found, usage cannot be refreshed");
				return RefreshOutcome.ClaudeNotFound;
			}

			await _monitor.SetRefreshingAsync(true).ConfigureAwait(false);
			try
			{
				var exitCode = await RunAsync(claude, cancellationToken).ConfigureAwait(false);
				return exitCode == 0 ? RefreshOutcome.Refreshed : RefreshOutcome.Failed;
			}
			finally
			{
				await _monitor.SetRefreshingAsync(false).ConfigureAwait(false);
			}
		}
		finally
		{
			_gate.Release();
		}
	}

	private async Task<int> RunAsync(string claude, CancellationToken cancellationToken)
	{
		var start = new ProcessStartInfo(claude)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			RedirectStandardInput = true,
			WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
		};
		// A one-character prompt on the smallest model: the reply carries a rate_limit_event with both limit windows.
		foreach (var argument in new[] { "-p", ".", "--model", "haiku", "--no-session-persistence", "--output-format", "stream-json", "--verbose" })
		{
			start.ArgumentList.Add(argument);
		}

		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(Timeout);
		using var process = Process.Start(start);
		if (process is null)
		{
			return -1;
		}

		process.StandardInput.Close();
		var drainOutput = process.StandardOutput.ReadToEndAsync(timeout.Token);
		var drainError = process.StandardError.ReadToEndAsync(timeout.Token);
		try
		{
			await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
			await Task.WhenAll(drainOutput, drainError).ConfigureAwait(false);
			if (process.ExitCode == 0)
			{
				StatusLineLimitsParser.SaveFromStream(await drainOutput.ConfigureAwait(false));
			}
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			_logger.Warning("Claude Code did not finish the usage call within {Seconds} s", Timeout.TotalSeconds);
			process.Kill(entireProcessTree: true);
			return -1;
		}

		if (process.ExitCode != 0)
		{
			_logger.Warning("Claude Code usage call exited with code {ExitCode}", process.ExitCode);
		}

		return process.ExitCode;
	}
}

/// <summary>Finds the Claude Code executable in the places its installers put it.</summary>
public static class ClaudeCliLocator
{
	public static string? Find()
	{
		var overridePath = Environment.GetEnvironmentVariable("CLAUDE_USAGE_METER_CLI");
		if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
		{
			return overridePath;
		}

		var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		var executableNames = OperatingSystem.IsWindows() ? new[] { "claude.exe", "claude.cmd" } : ["claude"];

		// The Claude desktop app ships its own Claude Code for the Code tab, so a user with only the desktop
		// app installed is covered. It is preferred over any separately installed copy.
		var desktop = FindInDesktopApp(home, executableNames[0]);
		if (desktop is not null)
		{
			return desktop;
		}

		var candidates = new List<string>();
		foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
		{
			if (!string.IsNullOrWhiteSpace(directory))
			{
				candidates.AddRange(executableNames.Select(name => Path.Combine(directory.Trim(), name)));
			}
		}

		candidates.AddRange(executableNames.Select(name => Path.Combine(home, ".local", "bin", name)));
		candidates.AddRange(executableNames.Select(name => Path.Combine(home, ".claude", "local", name)));
		if (OperatingSystem.IsWindows())
		{
			var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
			var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			candidates.Add(Path.Combine(appData, "npm", "claude.cmd"));
			candidates.Add(Path.Combine(localAppData, "Programs", "claude", "claude.exe"));
		}
		else
		{
			candidates.Add("/opt/homebrew/bin/claude");
			candidates.Add("/usr/local/bin/claude");
		}

		var found = candidates.FirstOrDefault(File.Exists);
		return found ?? FindInEditorExtensions(home, executableNames[0]);
	}

	/// <summary>
	/// The desktop app keeps Claude Code in <c>claude-code/&lt;version&gt;/&lt;build&gt;/</c> inside its data folder:
	/// <c>%LOCALAPPDATA%\Claude-Data\claude_*</c> for the Microsoft Store package, <c>%APPDATA%\Claude</c> for the
	/// installer build, <c>~/Library/Application Support/Claude</c> on macOS. The newest version wins.
	/// </summary>
	private static string? FindInDesktopApp(string home, string executableName)
	{
		var roots = new List<string>();
		if (OperatingSystem.IsWindows())
		{
			var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			var storeData = Path.Combine(localAppData, "Claude-Data");
			if (Directory.Exists(storeData))
			{
				roots.AddRange(Directory.EnumerateDirectories(storeData, "claude_*"));
			}

			roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude"));
			roots.Add(Path.Combine(localAppData, "Claude"));
		}
		else if (OperatingSystem.IsMacOS())
		{
			roots.Add(Path.Combine(home, "Library", "Application Support", "Claude"));
		}
		else
		{
			roots.Add(Path.Combine(home, ".config", "Claude"));
		}

		return roots
			.Select(root => Path.Combine(root, "claude-code"))
			.Where(Directory.Exists)
			.SelectMany(Directory.EnumerateDirectories)
			.OrderByDescending(directory => Version.TryParse(Path.GetFileName(directory), out var version) ? version : new Version(0, 0))
			.SelectMany(versionDirectory => Directory.EnumerateDirectories(versionDirectory)
				.Select(build => Path.Combine(build, executableName))
				.Prepend(Path.Combine(versionDirectory, executableName)))
			.FirstOrDefault(File.Exists);
	}

	/// <summary>The VS Code family ships Claude Code as a native binary inside its extension folder; take the newest.</summary>
	private static string? FindInEditorExtensions(string home, string executableName)
	{
		foreach (var editor in new[] { ".vscode", ".vscode-insiders", ".cursor", ".windsurf" })
		{
			var extensions = Path.Combine(home, editor, "extensions");
			if (!Directory.Exists(extensions))
			{
				continue;
			}

			var binary = Directory.EnumerateDirectories(extensions, "anthropic.claude-code-*")
				.OrderByDescending(ExtensionVersion)
				.Select(directory => Path.Combine(directory, "resources", "native-binary", executableName))
				.FirstOrDefault(File.Exists);
			if (binary is not null)
			{
				return binary;
			}
		}

		return null;
	}

	private static Version ExtensionVersion(string directory)
	{
		var name = Path.GetFileName(directory)["anthropic.claude-code-".Length..];
		var dash = name.IndexOf('-', StringComparison.Ordinal);
		return Version.TryParse(dash > 0 ? name[..dash] : name, out var version) ? version : new Version(0, 0);
	}
}
