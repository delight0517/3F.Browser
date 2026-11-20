using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CefSharp;
using CefSharp.Handler;

namespace _3F.Browser.Modules.Downloads;

internal sealed class BrowserDownloadHandler : DownloadHandler
{
	internal sealed record ActiveDownloadSnapshot(int Id, string Path, int PercentComplete, string State, long ReceivedBytes, long TotalBytes, bool IsPaused, bool CallbackDisposed, IDownloadItemCallback? Callback);

	private static readonly object ReservationGate = new object();

	private static readonly Dictionary<int, string> ActiveDownloads = new Dictionary<int, string>();

	private static readonly Dictionary<int, ActiveDownloadSnapshot> ActiveDownloadStates = new Dictionary<int, ActiveDownloadSnapshot>();

	private static readonly HashSet<string> ReservedDestinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly string _fallbackDownloadDirectory;

	private readonly Action<string> _report;

	internal event Action<string>? DownloadStarted;

	internal event Action<string, bool>? DownloadFinished;

	internal static event Action<ActiveDownloadSnapshot>? ActiveDownloadChanged;

	public BrowserDownloadHandler(string downloadDirectory, Action<string> report)
	{
		_fallbackDownloadDirectory = Path.GetFullPath(downloadDirectory);
		_report = report;
		
	}

	internal static IReadOnlyList<ActiveDownloadSnapshot> GetActiveDownloads()
	{
		lock (ReservationGate)
		{
			return ActiveDownloadStates.Values.OrderBy((ActiveDownloadSnapshot item) => item.Id).ToArray();
		}
	}

	internal static async Task<bool> CancelActiveDownloadAsync(int downloadId)
	{
		return await SetActiveDownloadPausedAsync(downloadId, null).ConfigureAwait(continueOnCapturedContext: false);
	}

	internal static Task<bool> PauseActiveDownloadAsync(int downloadId)
	{
		return SetActiveDownloadPausedAsync(downloadId, true);
	}

	internal static Task<bool> ResumeActiveDownloadAsync(int downloadId)
	{
		return SetActiveDownloadPausedAsync(downloadId, false);
	}

	private static async Task<bool> SetActiveDownloadPausedAsync(int downloadId, bool? paused)
	{
		IDownloadItemCallback callback;
		lock (ReservationGate)
		{
			if (!ActiveDownloadStates.TryGetValue(downloadId, out ActiveDownloadSnapshot value) || value.Callback == null || value.Callback.IsDisposed)
			{
				return false;
			}
			callback = value.Callback;
			ActiveDownloadStates[downloadId] = value with
			{
				State = ((!paused.HasValue) ? "Cancelling" : (paused.Value ? "Pausing" : "Resuming"))
			};
		}
		try
		{
			return await Cef.UIThreadTaskFactory.StartNew(delegate
			{
				if (callback.IsDisposed)
				{
					return false;
				}
				if (!paused.HasValue)
				{
					callback.Cancel();
				}
				else if (paused.Value)
				{
					callback.Pause();
				}
				else
				{
					callback.Resume();
				}
				return true;
			}).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (ObjectDisposedException)
		{
			return false;
		}
		catch (InvalidOperationException)
		{
			return false;
		}
	}

	protected override bool OnBeforeDownload(IWebBrowser chromiumWebBrowser, IBrowser browser, DownloadItem downloadItem, IBeforeDownloadCallback callback)
	{
		if (callback.IsDisposed || !downloadItem.IsValid)
		{
			return false;
		}
		string directory = DownloadLocationSettings.GetDirectory(_fallbackDownloadDirectory);
		Directory.CreateDirectory(directory);
		string text;
		lock (ReservationGate)
		{
			if (ActiveDownloads.TryGetValue(downloadItem.Id, out string value))
			{
				text = value;
			}
			else
			{
				text = ResolveDestination(directory, downloadItem.SuggestedFileName, File.Exists, ReservedDestinations.Contains);
				ReservedDestinations.Add(text);
				ActiveDownloads[downloadItem.Id] = text;
			}
			Program.QaLog($"download destination id={downloadItem.Id} reusedExisting={ActiveDownloadStates.ContainsKey(downloadItem.Id)} name={Path.GetFileName(text)} suggested={Path.GetFileName(downloadItem.SuggestedFileName)}");
			ActiveDownloadStates[downloadItem.Id] = new ActiveDownloadSnapshot(downloadItem.Id, text, 0, "Starting", 0L, downloadItem.TotalBytes, IsPaused: false, CallbackDisposed: true, null);
		}
		this.DownloadStarted?.Invoke(text);
		try
		{
			callback.Continue(text, showDialog: false);
			_report("Download starting · " + Path.GetFileName(text));
			return true;
		}
		catch
		{
			Release(downloadItem.Id);
			throw;
		}
	}

	protected override void OnDownloadUpdated(IWebBrowser chromiumWebBrowser, IBrowser browser, DownloadItem downloadItem, IDownloadItemCallback callback)
	{
		string text = (downloadItem.IsComplete ? "complete" : (downloadItem.IsCancelled ? "cancelled" : (downloadItem.IsInterrupted ? "interrupted" : (downloadItem.IsPaused ? "Paused" : (downloadItem.IsInProgress ? $"{Math.Max(0, downloadItem.PercentComplete)}%" : "starting")))));
		string path = downloadItem.FullPath;
		ActiveDownloadSnapshot activeDownloadSnapshot = null;
		lock (ReservationGate)
		{
			if (ActiveDownloads.TryGetValue(downloadItem.Id, out string value))
			{
				path = value;
			}
			if (ActiveDownloads.TryGetValue(downloadItem.Id, out string value2))
			{
				bool flag = downloadItem.IsComplete || downloadItem.IsCancelled;
				if (downloadItem.IsInterrupted)
				{
					string value3 = typeof(DownloadItem).GetProperty("InterruptReason")?.GetValue(downloadItem)?.ToString() ?? "unavailable";
					Program.QaLog($"download interrupted id={downloadItem.Id} reason={value3} callbackDisposed={callback.IsDisposed} received={downloadItem.ReceivedBytes} total={downloadItem.TotalBytes} path={Path.GetFileName(value2)}");
					activeDownloadSnapshot = new ActiveDownloadSnapshot(downloadItem.Id, value2, Math.Clamp(downloadItem.PercentComplete, 0, 100), "Interrupted", downloadItem.ReceivedBytes, downloadItem.TotalBytes, IsPaused: false, callback.IsDisposed, callback.IsDisposed ? null : callback);
					if (!callback.IsDisposed)
					{
						ActiveDownloadStates[downloadItem.Id] = activeDownloadSnapshot;
					}
					else
					{
						ActiveDownloadStates.Remove(downloadItem.Id);
					}
				}
				else if (flag || downloadItem.IsInterrupted)
				{
					ActiveDownloadStates.Remove(downloadItem.Id);
				}
				else
				{
					activeDownloadSnapshot = new ActiveDownloadSnapshot(downloadItem.Id, value2, Math.Clamp(downloadItem.PercentComplete, 0, 100), text, downloadItem.ReceivedBytes, downloadItem.TotalBytes, downloadItem.IsPaused, callback.IsDisposed, callback);
					ActiveDownloadStates[downloadItem.Id] = activeDownloadSnapshot;
				}
			}
		}
		if ((object)activeDownloadSnapshot != null)
		{
			Action<ActiveDownloadSnapshot> activeDownloadChanged = BrowserDownloadHandler.ActiveDownloadChanged;
			if (activeDownloadChanged != null)
			{
				Delegate[] invocationList = activeDownloadChanged.GetInvocationList();
				for (int i = 0; i < invocationList.Length; i++)
				{
					Action<ActiveDownloadSnapshot> action = (Action<ActiveDownloadSnapshot>)invocationList[i];
					try
					{
						action(activeDownloadSnapshot);
					}
					catch
					{
					}
				}
			}
		}
		string fileName = Path.GetFileName(path);
		_report("Download " + text + " · " + fileName);
		if (downloadItem.IsComplete || downloadItem.IsCancelled || (downloadItem.IsInterrupted && activeDownloadSnapshot?.Callback == null))
		{
			Program.QaLog($"download terminal id={downloadItem.Id} complete={downloadItem.IsComplete} cancelled={downloadItem.IsCancelled} interrupted={downloadItem.IsInterrupted} received={downloadItem.ReceivedBytes} total={downloadItem.TotalBytes} path={Path.GetFileName(path)} callbackDisposed={callback.IsDisposed}");
			if (downloadItem.IsCancelled || (downloadItem.IsInterrupted && activeDownloadSnapshot?.Callback == null))
			{
				RemoveCancelledPartialFiles(path);
			}
			Release(downloadItem.Id);
			this.DownloadFinished?.Invoke(Path.GetFullPath(path), downloadItem.IsComplete);
		}
	}

	internal static void RemoveCancelledPartialFiles(string path)
	{
		string[] array = new string[2]
		{
			path,
			path + ".crdownload"
		};
		foreach (string path2 in array)
		{
			try
			{
				if (File.Exists(path2))
				{
					File.Delete(path2);
				}
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}
	}

	internal static string ResolveDestination(string directory, string suggestedName, Func<string, bool>? exists = null, Func<string, bool>? reserved = null)
	{
		directory = Path.GetFullPath(directory);
		if (exists == null)
		{
			exists = File.Exists;
		}
		if (reserved == null)
		{
			reserved = (string _) => false;
		}
		string text = SanitizeFileName(suggestedName);
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(text);
		string extension = Path.GetExtension(text);
		string text2 = Path.Combine(directory, text);
		int num = 1;
		while (exists(text2) || reserved(text2))
		{
			string text3 = $" ({num++})";
			int val = Math.Max(1, 180 - text3.Length - extension.Length);
			text2 = Path.Combine(directory, fileNameWithoutExtension.Substring(0, Math.Min(fileNameWithoutExtension.Length, val)) + text3 + extension);
		}
		return text2;
	}

	internal static string SanitizeFileName(string suggestedName)
	{
		string fileName = Path.GetFileName((suggestedName ?? string.Empty).Replace('\\', '/'));
		HashSet<char> invalid = Path.GetInvalidFileNameChars().ToHashSet();
		string text = "<>:\"|?*";
		foreach (char item in text)
		{
			invalid.Add(item);
		}
		string text2 = new string(fileName.Select((char character) => (!invalid.Contains(character) && !char.IsControl(character)) ? character : '_').ToArray()).Trim().TrimEnd('.', ' ');
		bool flag = string.IsNullOrWhiteSpace(text2);
		if (!flag)
		{
			bool flag2 = ((text2 == "." || text2 == "..") ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			text2 = "download";
		}
		if (text2.Length > 180)
		{
			text2 = text2.Substring(0, 180).TrimEnd('.', ' ');
		}
		if (IsReservedWindowsName(Path.GetFileNameWithoutExtension(text2).TrimEnd('.', ' ')))
		{
			text2 = "_" + text2;
		}
		return text2;
	}

	private static bool IsReservedWindowsName(string name)
	{
		if (name.Equals("CON", StringComparison.OrdinalIgnoreCase) || name.Equals("PRN", StringComparison.OrdinalIgnoreCase) || name.Equals("AUX", StringComparison.OrdinalIgnoreCase) || name.Equals("NUL", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (name.Length == 4 && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)))
		{
			char c = name[3];
			if (c >= '1')
			{
				return c <= '9';
			}
			return false;
		}
		return false;
	}

	private static void Release(int downloadId)
	{
		lock (ReservationGate)
		{
			if (ActiveDownloads.Remove(downloadId, out string value))
			{
				ReservedDestinations.Remove(value);
			}
			ActiveDownloadStates.Remove(downloadId);
		}
	}
}
