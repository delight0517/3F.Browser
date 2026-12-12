#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace _3F.Browser;

internal static class BrowserCrashReporter
{
	private const int MaxBreadcrumbs = 40;
	private const int MaxRetentionDays = 30;
	private const long HandledFaultThrottleMs = 30_000;

	private static readonly object SyncLock = new();
	private static readonly Queue<string> Breadcrumbs = new(MaxBreadcrumbs + 1);
	private static readonly Dictionary<string, long> LastFaultReportTickByKey = new(StringComparer.Ordinal);
	private static readonly DateTimeOffset StartedAtUtc = DateTimeOffset.UtcNow;

	private static int _initialized;
	private static int _crashCount;
	private static int _handledFaultCount;
	private static int _crashFileSeq;
	private static string _reportDirectory = ResolveDefaultReportDirectory();

	[ModuleInitializer]
	internal static void InitializeOnModuleLoad()
	{
		try
		{
			string[] args = Environment.GetCommandLineArgs();
			foreach (string arg in args)
			{
				if (arg.StartsWith("--type=", StringComparison.OrdinalIgnoreCase))
				{
					return;
				}
			}

			if (Interlocked.Exchange(ref _initialized, 1) == 1)
			{
				return;
			}

			_reportDirectory = ResolveReportDirectoryFromArgs(args);
			Directory.CreateDirectory(_reportDirectory);
			PruneOldReports();

			try
			{
				Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
			}
			catch
			{
			}

			Application.ThreadException += (_, e) =>
			{
				WriteCrashReport(
					kind: "WinFormsThreadException",
					terminating: false,
					exception: e.Exception,
					context: "Application.ThreadException");
			};

			AppDomain.CurrentDomain.UnhandledException += (_, e) =>
			{
				Exception? ex = e.ExceptionObject as Exception;
				string? rawObj = ex == null ? e.ExceptionObject?.ToString() : null;
				WriteCrashReport(
					kind: "AppDomainUnhandledException",
					terminating: e.IsTerminating,
					exception: ex,
					rawDetail: rawObj,
					context: "AppDomain.CurrentDomain.UnhandledException");
			};

			TaskScheduler.UnobservedTaskException += (_, e) =>
			{
				WriteCrashReport(
					kind: "UnobservedTaskException",
					terminating: false,
					exception: e.Exception,
					context: "TaskScheduler.UnobservedTaskException");
			};

			AppDomain.CurrentDomain.ProcessExit += (_, _) =>
			{
				RecordProcessExit();
			};

			RecordBreadcrumb("Lifecycle", $"BrowserCrashReporter initialized dir={_reportDirectory}");
			AppendLifecycleLine("startup", $"pid={Environment.ProcessId} version={typeof(BrowserCrashReporter).Assembly.GetName().Version} retentionDays={MaxRetentionDays}");
		}
		catch
		{
		}
	}

	internal static string ReportDirectory => _reportDirectory;

	internal static string SanitizeUrlForLog(string? url)
	{
		if (string.IsNullOrWhiteSpace(url))
		{
			return string.Empty;
		}
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
		{
			return "(non-absolute-uri)";
		}
		if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
			!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
		{
			return uri.Scheme + "://...";
		}
		string path = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;
		if (path.Length > 120)
		{
			path = path[..120] + "...";
		}
		return $"{uri.Scheme}://{uri.IdnHost}{path}";
	}

	internal static void RecordBreadcrumb(string category, string message)
	{
		if (string.IsNullOrWhiteSpace(category) && string.IsNullOrWhiteSpace(message))
		{
			return;
		}
		string cleanMsg = (message ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
		if (cleanMsg.Length > 280)
		{
			cleanMsg = cleanMsg[..280] + "...";
		}
		string entry = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} [T{Environment.CurrentManagedThreadId}] [{category}] {cleanMsg}";
		lock (SyncLock)
		{
			if (Breadcrumbs.Count >= MaxBreadcrumbs)
			{
				Breadcrumbs.Dequeue();
			}
			Breadcrumbs.Enqueue(entry);
		}
	}

	internal static void RecordHandledFault(string source, Exception ex, string? context = null)
	{
		try
		{
			int faults = Interlocked.Increment(ref _handledFaultCount);
			string detail = string.IsNullOrWhiteSpace(context) ? source : $"{source} ({context})";
			RecordBreadcrumb("HandledFault", $"{detail}: {ex.GetType().Name}: {ex.Message}");
			AppendLifecycleLine("handled_fault", $"source={source} type={ex.GetType().Name} msg={SingleLine(ex.Message)} context={SingleLine(context ?? string.Empty)} totalFaults={faults}");

			string throttleKey = source + "|" + (ex.GetType().FullName ?? ex.GetType().Name);
			long nowMs = Environment.TickCount64;
			bool shouldWriteReport = false;
			lock (SyncLock)
			{
				if (!LastFaultReportTickByKey.TryGetValue(throttleKey, out long prevMs) ||
					nowMs - prevMs >= HandledFaultThrottleMs)
				{
					LastFaultReportTickByKey[throttleKey] = nowMs;
					shouldWriteReport = true;
				}
			}

			if (shouldWriteReport)
			{
				WriteReportFiles(
					kind: "HandledCefOrUiFault",
					terminating: false,
					isCrashIncrement: false,
					exception: ex,
					rawDetail: null,
					context: detail);
			}
		}
		catch
		{
		}
	}

	internal static void RecordRendererCrash(int browserId, string status, int errorCode, string? errorString, string? sanitizedHost)
	{
		try
		{
			int crashes = Interlocked.Increment(ref _crashCount);
			string summary = $"browserId={browserId} status={status} errorCode={errorCode} host={sanitizedHost ?? ""} error={SingleLine(errorString ?? string.Empty)}";
			RecordBreadcrumb("RendererCrash", summary);
			AppendLifecycleLine("renderer_terminated", $"{summary} totalCrashes={crashes}");
			WriteReportFiles(
				kind: "CefRendererProcessTerminated",
				terminating: false,
				isCrashIncrement: false,
				exception: null,
				rawDetail: summary,
				context: $"CEF OnRenderProcessTerminated ({summary})");
		}
		catch
		{
		}
	}

	private static void WriteCrashReport(string kind, bool terminating, Exception? exception, string? rawDetail = null, string? context = null)
	{
		try
		{
			int crashes = Interlocked.Increment(ref _crashCount);
			string msg = exception?.Message ?? rawDetail ?? "(none)";
			RecordBreadcrumb(kind, $"{exception?.GetType().Name ?? kind}: {msg}");
			AppendLifecycleLine("crash", $"kind={kind} terminating={terminating} type={exception?.GetType().FullName ?? kind} msg={SingleLine(msg)} crashes={crashes}");
			WriteReportFiles(
				kind: kind,
				terminating: terminating,
				isCrashIncrement: true,
				exception: exception,
				rawDetail: rawDetail,
				context: context ?? kind);
		}
		catch
		{
		}
	}

	private static void RecordProcessExit()
	{
		try
		{
			double uptimeSec = Math.Max(0.0, (DateTimeOffset.UtcNow - StartedAtUtc).TotalSeconds);
			int crashes = Volatile.Read(ref _crashCount);
			int faults = Volatile.Read(ref _handledFaultCount);
			int exitCode = Environment.ExitCode;
			bool clean = crashes == 0 && exitCode == 0;
			AppendLifecycleLine(
				clean ? "exit_clean" : "exit_abnormal",
				$"pid={Environment.ProcessId} exitCode={exitCode} uptimeSec={uptimeSec.ToString("F1", CultureInfo.InvariantCulture)} crashCount={crashes} handledFaultCount={faults}");
		}
		catch
		{
		}
	}

	private static void WriteReportFiles(
		string kind,
		bool terminating,
		bool isCrashIncrement,
		Exception? exception,
		string? rawDetail,
		string context)
	{
		Directory.CreateDirectory(_reportDirectory);
		DateTimeOffset nowLocal = DateTimeOffset.Now;
		int seq = Interlocked.Increment(ref _crashFileSeq);
		string stem = $"crash-{nowLocal:yyyyMMdd-HHmmss}-pid{Environment.ProcessId}-{seq:D2}";
		string mdPath = Path.Combine(_reportDirectory, stem + ".md");
		string jsonPath = Path.Combine(_reportDirectory, stem + ".json");

		string[] crumbs;
		lock (SyncLock)
		{
			crumbs = Breadcrumbs.ToArray();
		}

		double uptimeSec = Math.Max(0.0, (DateTimeOffset.UtcNow - StartedAtUtc).TotalSeconds);
		string exceptionText = exception?.ToString() ?? rawDetail ?? "(no exception details)";
		string? workingSetMb = null;
		try
		{
			using Process p = Process.GetCurrentProcess();
			workingSetMb = (p.WorkingSet64 / (1024.0 * 1024.0)).ToString("F1", CultureInfo.InvariantCulture);
		}
		catch
		{
		}

		var sb = new StringBuilder();
		sb.AppendLine($"# 3F.Browser Diagnostic Report ({kind})");
		sb.AppendLine();
		sb.AppendLine($"- **Timestamp (Local)**: {nowLocal:yyyy-MM-dd HH:mm:ss.fff zzz}");
		sb.AppendLine($"- **PID**: `{Environment.ProcessId}` | **Thread**: `{Environment.CurrentManagedThreadId}`");
		sb.AppendLine($"- **Terminating**: `{terminating}` | **Uptime**: `{uptimeSec.ToString("F1", CultureInfo.InvariantCulture)}s` | **WorkingSet**: `{workingSetMb ?? "?"} MB`");
		sb.AppendLine($"- **Context**: `{context}`");
		sb.AppendLine($"- **Counts**: crashes=`{Volatile.Read(ref _crashCount)}`, handledFaults=`{Volatile.Read(ref _handledFaultCount)}`, crashIncrement=`{isCrashIncrement}`");
		sb.AppendLine();
		sb.AppendLine("## Exception / Details");
		sb.AppendLine("```text");
		sb.AppendLine(exceptionText);
		sb.AppendLine("```");
		sb.AppendLine();
		sb.AppendLine($"## Recent Breadcrumbs (Last {crumbs.Length})");
		sb.AppendLine("```text");
		foreach (string c in crumbs)
		{
			sb.AppendLine(c);
		}
		sb.AppendLine("```");

		string jsonPayload = JsonSerializer.Serialize(new
		{
			timestampLocal = nowLocal.ToString("O"),
			pid = Environment.ProcessId,
			threadId = Environment.CurrentManagedThreadId,
			kind,
			terminating,
			context,
			uptimeSeconds = Math.Round(uptimeSec, 2),
			workingSetMb,
			crashCount = Volatile.Read(ref _crashCount),
			handledFaultCount = Volatile.Read(ref _handledFaultCount),
			exceptionType = exception?.GetType().FullName,
			exceptionMessage = exception?.Message ?? rawDetail,
			exceptionDetail = exceptionText,
			breadcrumbs = crumbs
		}, new JsonSerializerOptions { WriteIndented = true });

		lock (SyncLock)
		{
			File.WriteAllText(mdPath, sb.ToString(), Encoding.UTF8);
			File.WriteAllText(jsonPath, jsonPayload, Encoding.UTF8);
		}
	}

	private static void AppendLifecycleLine(string eventName, string fields)
	{
		Directory.CreateDirectory(_reportDirectory);
		DateTimeOffset nowLocal = DateTimeOffset.Now;
		string logPath = Path.Combine(_reportDirectory, $"lifecycle-{nowLocal:yyyy-MM-dd}.log");
		string line = $"{nowLocal:yyyy-MM-dd HH:mm:ss.fff zzz} [{eventName}] {fields}{Environment.NewLine}";
		lock (SyncLock)
		{
			File.AppendAllText(logPath, line, Encoding.UTF8);
		}
	}

	internal static void PruneOldReports()
	{
		try
		{
			if (!Directory.Exists(_reportDirectory))
			{
				return;
			}
			DateTime cutoffUtc = DateTime.UtcNow - TimeSpan.FromDays(MaxRetentionDays);
			foreach (string pattern in new[] { "crash-*.md", "crash-*.json", "lifecycle-*.log" })
			{
				foreach (string file in Directory.EnumerateFiles(_reportDirectory, pattern, SearchOption.TopDirectoryOnly))
				{
					try
					{
						if (File.GetLastWriteTimeUtc(file) < cutoffUtc)
						{
							File.Delete(file);
						}
					}
					catch
					{
					}
				}
			}
		}
		catch
		{
		}
	}

	private static string ResolveDefaultReportDirectory()
	{
		return Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"3F",
			"CrashReports");
	}

	private static string ResolveReportDirectoryFromArgs(string[] args)
	{
		for (int i = 0; i < args.Length; i++)
		{
			string a = args[i];
			if (a.StartsWith("--qa-profile-root=", StringComparison.OrdinalIgnoreCase))
			{
				string val = a["--qa-profile-root=".Length..].Trim('"');
				if (!string.IsNullOrWhiteSpace(val))
				{
					return Path.Combine(val, "CrashReports");
				}
			}
			if (a.Equals("--qa-profile-root", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
			{
				string val = args[i + 1].Trim('"');
				if (!string.IsNullOrWhiteSpace(val))
				{
					return Path.Combine(val, "CrashReports");
				}
			}
		}
		return ResolveDefaultReportDirectory();
	}

	private static string SingleLine(string value)
	{
		if (string.IsNullOrEmpty(value))
		{
			return string.Empty;
		}
		string cleaned = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
		return cleaned.Length > 300 ? cleaned[..300] + "..." : cleaned;
	}
}
