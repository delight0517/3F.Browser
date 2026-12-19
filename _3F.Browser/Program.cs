using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Windows.Forms;
using CefSharp;
using CefSharp.BrowserSubprocess;
using CefSharp.Handler;
using CefSharp.WinForms;
using _3F.Browser.Modules.Appearance;
using _3F.Browser.Modules.BrowserShell;
using _3F.Browser.Modules.Downloads;
using _3F.Browser.Modules.Extensions;
using _3F.Browser.Modules.FocusFense;
using _3F.Browser.Modules.Library;
using _3F.Browser.Modules.NewTab;
using _3F.Browser.Modules.Permissions;
using _3F.Browser.Modules.Search;

namespace _3F.Browser;

internal static class Program
{
	private sealed class QaExtensionStartupFixture : IDisposable
	{
		private readonly TcpListener _listener;

		private readonly CancellationTokenSource _stop = new CancellationTokenSource();

		private readonly Task _server;

		internal string Url { get; }

		private QaExtensionStartupFixture(TcpListener listener, string url)
		{
			_listener = listener;
			Url = url;
			_server = ServeAsync();
		}

		internal static QaExtensionStartupFixture Create(string dataRoot)
		{
			string text = Path.Combine(dataRoot, "qa-extension-source");
			Directory.CreateDirectory(text);
			File.WriteAllText(Path.Combine(text, "manifest.json"), "{\"manifest_version\":3,\"name\":\"3F Startup QA Fixture\",\"version\":\"1.0\",\"content_scripts\":[{\"matches\":[\"http://127.0.0.1/*\"],\"js\":[\"content.js\"],\"run_at\":\"document_start\"}]}");
			File.WriteAllText(Path.Combine(text, "content.js"), "document.documentElement.setAttribute('data-3f-startup-extension', 'loaded');");
			ExtensionCandidate candidate = ExtensionStore.Inspect(text);
			ExtensionRegistration extensionRegistration = ExtensionStore.Add(dataRoot, text, candidate);
			Directory.Delete(text, recursive: true);
			TcpListener tcpListener = new TcpListener(IPAddress.Loopback, 0);
			tcpListener.Start();
			int port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
			string text2 = $"http://127.0.0.1:{port}/";
			QaExtensionStartupFixture result = new QaExtensionStartupFixture(tcpListener, text2 + "page");
			QaLog($"extension startup fixture registered id={extensionRegistration.Id} hash={extensionRegistration.Sha256}; url=http://127.0.0.1:{port}/page");
			return result;
		}

		private async Task ServeAsync()
		{
			while (!_stop.IsCancellationRequested)
			{
				TcpClient tcpClient;
				try
				{
					tcpClient = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(continueOnCapturedContext: false);
				}
				catch (OperationCanceledException)
				{
					break;
				}
				try
				{
					using (tcpClient)
					{
						using NetworkStream stream = tcpClient.GetStream();
						using StreamReader reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: true, -1, leaveOpen: true);
						while (!string.IsNullOrEmpty(await reader.ReadLineAsync(_stop.Token).ConfigureAwait(continueOnCapturedContext: false)))
						{
						}
						byte[] bytes = Encoding.UTF8.GetBytes("<!doctype html><html><head><title>3F local extension QA</title></head><body>fixture</body></html>");
						byte[] bytes2 = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
						await stream.WriteAsync(bytes2, _stop.Token).ConfigureAwait(continueOnCapturedContext: false);
						await stream.WriteAsync(bytes, _stop.Token).ConfigureAwait(continueOnCapturedContext: false);
					}
				}
				catch (Exception ex2) when (((ex2 is SocketException || ex2 is ObjectDisposedException || ex2 is OperationCanceledException || ex2 is IOException) ? 1 : 0) != 0)
				{
				}
			}
		}

		public void Dispose()
		{
			_stop.Cancel();
			_listener.Stop();
			try
			{
				_server.GetAwaiter().GetResult();
			}
			catch (SocketException)
			{
			}
			_stop.Dispose();
		}
	}

	private sealed class StaticHttpMessageHandler : HttpMessageHandler
	{
		[CompilerGenerated]
		private HttpStatusCode _003CstatusCode_003EP;

		[CompilerGenerated]
		private string _003Cbody_003EP;

		internal string? CapturedPathAndQuery { get; private set; }

		internal string? CapturedBody { get; private set; }

		internal HttpMethod? CapturedMethod { get; private set; }

		internal string? CapturedClientHeader { get; private set; }

		public StaticHttpMessageHandler(HttpStatusCode statusCode, string body)
		{
			_003CstatusCode_003EP = statusCode;
			_003Cbody_003EP = body;
			
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if ((request.Method != HttpMethod.Post && request.Method != HttpMethod.Get) || request.RequestUri?.AbsolutePath != "/webtoon/budget/sync")
			{
				throw new InvalidOperationException("Unexpected request in isolated webtoon sync test.");
			}
			CapturedPathAndQuery = request.RequestUri.PathAndQuery;
			CapturedMethod = request.Method;
			CapturedClientHeader = (request.Headers.TryGetValues("X-3F-Client", out IEnumerable<string> values) ? values.SingleOrDefault() : null);
			CapturedBody = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
			return Task.FromResult(new HttpResponseMessage(_003CstatusCode_003EP)
			{
				Content = new StringContent(_003Cbody_003EP, Encoding.UTF8, "application/json")
			});
		}
	}

	public class PermissionPromptCallbackProbe : DispatchProxy
	{
		public PermissionRequestResult? Result { get; private set; }

		public int ContinueCalls { get; private set; }

		public int DisposeCalls { get; private set; }

		protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
		{
			if (targetMethod?.Name == "Continue")
			{
				ContinueCalls++;
				if (args?.FirstOrDefault() is PermissionRequestResult value)
				{
					Result = value;
				}
				return null;
			}
			if (targetMethod?.Name == "Dispose")
			{
				DisposeCalls++;
				return null;
			}
			throw new NotSupportedException("Unexpected permission prompt callback method " + targetMethod?.Name + ".");
		}
	}

	public class MediaAccessCallbackProbe : DispatchProxy
	{
		public MediaAccessPermissionType? Granted { get; private set; }

		public int ContinueCalls { get; private set; }

		public int CancelCalls { get; private set; }

		public int DisposeCalls { get; private set; }

		protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
		{
			if (targetMethod?.Name == "Continue")
			{
				ContinueCalls++;
				if (args?.FirstOrDefault() is MediaAccessPermissionType value)
				{
					Granted = value;
				}
				return null;
			}
			if (targetMethod?.Name == "Cancel")
			{
				CancelCalls++;
				return null;
			}
			if (targetMethod?.Name == "Dispose")
			{
				DisposeCalls++;
				return null;
			}
			throw new NotSupportedException("Unexpected media callback method " + targetMethod?.Name + ".");
		}
	}

	private sealed class CefInitProbeProcessHandler : BrowserProcessHandler
	{
		private readonly TaskCompletionSource<bool> _contextInitialized = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

		internal Task<bool> ContextInitialized => _contextInitialized.Task;

		protected override void OnContextInitialized()
		{
			_contextInitialized.TrySetResult(result: true);
		}
	}

	private sealed class YoutubeBudgetContractHandler : HttpMessageHandler
	{
		private readonly TimeSpan _delay;

		private readonly bool _omitPolicy;

		private readonly bool _omitTimezone;

		private readonly bool _omitPendingEcho;

		internal string? RequestUri { get; private set; }

		internal string? RequestBody { get; private set; }

		internal YoutubeBudgetContractHandler(TimeSpan? delay = null, bool omitPolicy = false, bool omitTimezone = false, bool omitPendingEcho = false)
		{
			_delay = delay ?? TimeSpan.Zero;
			_omitPolicy = omitPolicy;
			_omitTimezone = omitTimezone;
			_omitPendingEcho = omitPendingEcho;
		}

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (_delay > TimeSpan.Zero)
			{
				await Task.Delay(_delay, cancellationToken);
			}
			RequestUri = request.RequestUri?.ToString();
			string requestBody = ((request.Content != null) ? (await request.Content.ReadAsStringAsync(cancellationToken)) : null);
			RequestBody = requestBody;
			using JsonDocument jsonDocument = JsonDocument.Parse(RequestBody ?? "{}");
			long num = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
			string text = (_omitPendingEcho ? JsonSerializer.Serialize(new long[1][] { new long[2]
			{
				num - 120000,
				num - 60000
			} }) : jsonDocument.RootElement.GetProperty("intervals").GetRawText());
			string text2 = (_omitTimezone ? string.Empty : "\"timezoneOffsetMinutes\":0,");
			string content = "{\"ok\":true,\"shared\":true,\"accountProofRecorded\":true,\"intervals\":" + text + (_omitPolicy ? "}" : (",\"budgetPolicy\":{\"schemaVersion\":1,\"resetMode\":\"calendar_day\"," + text2 + "\"dailyConfig\":{\"period\":\"daily\",\"enabled\":true,\"minutes\":0.01},\"hourlyConfig\":{\"period\":\"hourly\",\"enabled\":true,\"minutes\":0.01}}}"));
			return new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StringContent(content, Encoding.UTF8, "application/json")
			};
		}
	}

	private sealed class SetCookieCompletion : ISetCookieCallback, IDisposable
	{
		[CompilerGenerated]
		private TaskCompletionSource<bool> _003Ccompletion_003EP;

		private int _disposed;

		public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

		public SetCookieCompletion(TaskCompletionSource<bool> completion)
		{
			_003Ccompletion_003EP = completion;
			
		}

		public void OnComplete(bool success)
		{
			_003Ccompletion_003EP.TrySetResult(success);
		}

		public void Dispose()
		{
			Interlocked.Exchange(ref _disposed, 1);
		}
	}

	private sealed class StoreFlushCompletion : ICompletionCallback, IDisposable
	{
		[CompilerGenerated]
		private TaskCompletionSource<bool> _003Ccompletion_003EP;

		private int _disposed;

		public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

		public StoreFlushCompletion(TaskCompletionSource<bool> completion)
		{
			_003Ccompletion_003EP = completion;
			
		}

		public void OnComplete()
		{
			_003Ccompletion_003EP.TrySetResult(result: true);
		}

		public void Dispose()
		{
			Interlocked.Exchange(ref _disposed, 1);
		}
	}

	private static Mutex? _mutex;

	private static MainForm? _activeMainForm;

	internal static void OpenUrlInRunningInstance(string? url)
	{
		_activeMainForm?.OpenExternalUrl(url);
	}

	private static FocusFenseRuleAdapter? _focusFense;

	private static BrowserDesignTokens? _theme;

	private static string? _qaLogPath;

	private static int _uiSmokeExitCode;

	internal static bool DisableParentFormMessageInterceptorForQa { get; private set; }

	internal static bool YoutubeBudgetDiagnosticsEnabled { get; private set; }

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void RunDeepChecks()
	{
		QaLog("deep dispatcher entered");
		RunDeepChecksBody();
		QaLog("deep dispatcher completed");
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void RunDeepChecksBody()
	{
		QaLog("deep body entered");
		FocusFenseDnrController.ValidatePackage(FocusFenseDnrController.ExtensionDirectory);
		string text = Path.Combine(Path.GetTempPath(), "3f-check-deep-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(text);
		try
		{
			string purgeRoot = Path.Combine(text, "chromium-purge");
			string purgeDefault = Path.Combine(purgeRoot, "Profile", "Default");
			string purgeSessions = Path.Combine(purgeDefault, "Sessions");
			string purgeNetwork = Path.Combine(purgeDefault, "Network");
			string purgeThreeFSession = Path.Combine(purgeRoot, "Session");
			Directory.CreateDirectory(purgeSessions);
			Directory.CreateDirectory(purgeNetwork);
			Directory.CreateDirectory(purgeThreeFSession);
			File.WriteAllText(Path.Combine(purgeSessions, "Session_12345"), "stale-session");
			File.WriteAllText(Path.Combine(purgeSessions, "Tabs_12345"), "stale-tabs");
			File.WriteAllText(Path.Combine(purgeDefault, "Current Session"), "legacy");
			File.WriteAllText(Path.Combine(purgeDefault, "Preferences"), "{\"profile\":{\"exit_type\":\"Crashed\",\"exited_cleanly\":false},\"session\":{\"restore_on_startup\":1}}");
			File.WriteAllText(Path.Combine(purgeNetwork, "Cookies"), "cookie-sentinel");
			File.WriteAllText(Path.Combine(purgeThreeFSession, "windows-v1.json"), "{\"schemaVersion\":1,\"windows\":[]}");
			ChromiumSessionRestoreBlocker.PurgeBeforeCefInit(purgeRoot);
			using JsonDocument purgedPrefs = JsonDocument.Parse(File.ReadAllText(Path.Combine(purgeDefault, "Preferences")));
			Require(!File.Exists(Path.Combine(purgeSessions, "Session_12345")) && !File.Exists(Path.Combine(purgeSessions, "Tabs_12345")) && !File.Exists(Path.Combine(purgeDefault, "Current Session")) && File.ReadAllText(Path.Combine(purgeNetwork, "Cookies")) == "cookie-sentinel" && File.ReadAllText(Path.Combine(purgeThreeFSession, "windows-v1.json")) == "{\"schemaVersion\":1,\"windows\":[]}" && purgedPrefs.RootElement.GetProperty("profile").GetProperty("exit_type").GetString() == "Normal" && purgedPrefs.RootElement.GetProperty("profile").GetProperty("exited_cleanly").GetBoolean() && purgedPrefs.RootElement.GetProperty("session").GetProperty("restore_on_startup").GetInt32() == 1, "Chromium session-restore purge removes Chromium Session/Tabs and sets Normal exit without forcing restore_on_startup=5 while preserving cookies and 3F window sessions");
			Require(BrowserPopupHandler.IsFocusFenseSensitivePopupTarget("https://www.youtube-nocookie.com/embed/abc") && BrowserPopupHandler.IsFocusFenseSensitivePopupTarget("https://www.google.co.kr/search?q=test") && !BrowserPopupHandler.IsFocusFenseSensitivePopupTarget("https://accounts.google.com/"), "popup sensitive guard covers youtube-nocookie and regional Google search while allowing Google accounts");
			string dummyUrlShortcut = Path.Combine(text, "test-shortcut.url");
			File.WriteAllText(dummyUrlShortcut, "[InternetShortcut]\r\nURL=https://www.millie.co.kr/book\r\n");
			Require(BrowserLaunchRequest.Resolve(new[] { "https://www.millie.co.kr/" }) == "https://www.millie.co.kr/" &&
				BrowserLaunchRequest.Resolve(new[] { "--url=https://www.millie.co.kr/" }) == "https://www.millie.co.kr/" &&
				BrowserLaunchRequest.Resolve(new[] { "\"https://www.millie.co.kr/view\"" }) == "https://www.millie.co.kr/view" &&
				BrowserLaunchRequest.Resolve(new[] { dummyUrlShortcut }) == "https://www.millie.co.kr/book" &&
				!string.IsNullOrEmpty(BrowserInstanceIpc.GetPipeName(purgeRoot)), "BrowserLaunchRequest resolves direct, flagged, quoted, and .url shortcut targets, and IPC pipe name generates stably");
			string text2 = "chrome-extension://jihaffpcabhjidbhehagcnmmebhmokkp/control.html";
			Require(FocusFenseDnrControlLoadGuard.IsStaleCompletion("about:blank", text2, registered: true) && !FocusFenseDnrControlLoadGuard.IsStaleCompletion(text2, text2, registered: true) && !FocusFenseDnrControlLoadGuard.IsStaleCompletion("about:blank", text2, registered: false) && !FocusFenseDnrControlLoadGuard.IsStaleCompletion("about:blank", "about:blank", registered: true), "FocusFense DNR control page guard ignores stale completion only while the current main frame remains on the verified extension URL");
			SitePermissionStore sitePermissionStore = new SitePermissionStore(Path.Combine(text, "site-permissions"));
			string text3 = "Geolocation";
			Require(SitePermissionStore.TryNormalizeOrigin("https://Example.COM:443/", out string normalizedOrigin) && normalizedOrigin == "https://example.com" && !SitePermissionStore.TryNormalizeOrigin("https://user:pw@example.com/", out string url) && !SitePermissionStore.TryNormalizeOrigin("file:///C:/private", out url) && !SitePermissionStore.TryNormalizeOrigin("https://example.com/path", out url), "site permission decisions normalize only credential-free HTTP(S) origins");
			Require(sitePermissionStore.Save(normalizedOrigin, new _003C_003Ez__ReadOnlySingleElementList<string>(text3), SitePermissionChoice.Allow) && sitePermissionStore.Resolve(normalizedOrigin, new _003C_003Ez__ReadOnlySingleElementList<string>(text3)) == SitePermissionChoice.Allow && sitePermissionStore.List().Count == 1 && sitePermissionStore.Remove(normalizedOrigin, text3) && sitePermissionStore.List().Count == 0, "site permission decisions persist by origin and permission and support individual removal");
			string dataRoot = Path.Combine(text, "concurrent-site-permissions");
			SitePermissionStore permissionStoreA = new SitePermissionStore(dataRoot);
			SitePermissionStore permissionStoreB = new SitePermissionStore(dataRoot);
			Barrier startPermissionWrites = new Barrier(3);
			try
			{
				Task<bool> task = Task.Run(delegate
				{
					startPermissionWrites.SignalAndWait();
					return permissionStoreA.Save(normalizedOrigin, new _003C_003Ez__ReadOnlySingleElementList<string>("Geolocation"), SitePermissionChoice.Allow);
				});
				Task<bool> task2 = Task.Run(delegate
				{
					startPermissionWrites.SignalAndWait();
					return permissionStoreB.Save(normalizedOrigin, new _003C_003Ez__ReadOnlySingleElementList<string>("Notifications"), SitePermissionChoice.Block);
				});
				startPermissionWrites.SignalAndWait();
				Require(task.GetAwaiter().GetResult() && task2.GetAwaiter().GetResult() && permissionStoreA.List().Count == 2, "separate browser-window stores serialize writes by canonical file path without dropping another permission decision");
			}
			finally
			{
				if (startPermissionWrites != null)
				{
					((IDisposable)startPermissionWrites).Dispose();
				}
			}
			Require(sitePermissionStore.Save(normalizedOrigin, new _003C_003Ez__ReadOnlySingleElementList<string>(text3), SitePermissionChoice.Block) && sitePermissionStore.Clear() && sitePermissionStore.List().Count == 0, "site permission manager clear removes only its own versioned decision store");
			string text4 = Path.Combine(text, "corrupt-site-permissions");
			string path2 = Path.Combine(text4, "Permissions", "site-permissions.v1.json");
			Directory.CreateDirectory(Path.GetDirectoryName(path2));
			File.WriteAllText(path2, "{not-json");
			SitePermissionStore sitePermissionStore2 = new SitePermissionStore(text4);
			Require(!sitePermissionStore2.IsReadable && !sitePermissionStore2.Resolve(normalizedOrigin, new _003C_003Ez__ReadOnlySingleElementList<string>(text3)).HasValue && !sitePermissionStore2.Save(normalizedOrigin, new _003C_003Ez__ReadOnlySingleElementList<string>(text3), SitePermissionChoice.Allow) && File.ReadAllText(path2) == "{not-json", "corrupt permission data fails closed and remains byte-for-byte intact until explicit user clear");
			string text5 = Path.Combine(text, "session-store");
			string[] array = new string[3] { "https://example.com/path?q=session", null, "http://localhost:8080/home" };
			Require(BrowserSessionStore.Save(text5, array, 1), "browser session snapshot is atomically written outside replaceable code");
			BrowserSessionStore.Snapshot snapshot = BrowserSessionStore.Load(text5);
			Require((object)snapshot != null && snapshot.ActiveIndex == 1 && snapshot.Tabs.SequenceEqual<string>(array) && !File.ReadAllText(Path.Combine(text5, "Session", "tabs-v1.json")).Contains("title", StringComparison.OrdinalIgnoreCase), "browser session restores ordered user URLs and active tab without page titles");
			Require(BrowserSessionStore.NormalizeUrl("data:text/html,private") == null && BrowserSessionStore.NormalizeUrl("file:///C:/private.txt") == null && BrowserSessionStore.NormalizeUrl("https://user:secret@example.com/") == null && BrowserSessionStore.NormalizeUrl("https://example.com/callback?access_token=private") == null && BrowserSessionStore.NormalizeUrl("https://example.com/callback?%72efresh_token=private") == null && !BrowserSessionStore.Save(text5, new _003C_003Ez__ReadOnlyArray<string>(new string[2] { "https://example.com/", "javascript:alert(1)" }), 0) && !BrowserSessionStore.Save(text5, Enumerable.Repeat<string>(null, 101).ToArray(), 0) && (BrowserSessionStore.Load(text5)?.Tabs.SequenceEqual<string>(array) ?? false), "browser session rejects local/script/credential URLs and oversized candidates without corrupting saved state");
			string dataRoot2 = Path.Combine(text, "window-session-store");
			string firstWindowId = Guid.NewGuid().ToString("N");
			string text6 = Guid.NewGuid().ToString("N");
			Require(BrowserWindowSessionStore.SaveWindow(dataRoot2, firstWindowId, new _003C_003Ez__ReadOnlyArray<string>(new string[2] { "https://example.com/first", "https://example.com/second" }), 1, makeActive: true) && BrowserWindowSessionStore.SaveWindow(dataRoot2, text6, new _003C_003Ez__ReadOnlySingleElementList<string>("https://www.google.com/search?q=second-window"), 0, makeActive: false), "multiple browser windows save independently to the shared manifest");
			BrowserWindowSessionStore.Snapshot snapshot2 = BrowserWindowSessionStore.Load(dataRoot2);
			int condition2;
			if ((object)snapshot2 != null)
			{
				IReadOnlyList<BrowserWindowSessionStore.Window> windows = snapshot2.Windows;
				if (windows != null && windows.Count == 2 && snapshot2.ActiveWindowId == firstWindowId && snapshot2.Windows.First((BrowserWindowSessionStore.Window item) => item.Id == firstWindowId).Session.Tabs.SequenceEqual<string>(new string[2] { "https://example.com/first", "https://example.com/second" }) && snapshot2.Windows.First((BrowserWindowSessionStore.Window item) => item.Id == firstWindowId).Session.ActiveIndex == 1 && BrowserWindowSessionStore.SetActiveWindow(dataRoot2, text6) && BrowserWindowSessionStore.RemoveWindow(dataRoot2, firstWindowId))
				{
					BrowserWindowSessionStore.Snapshot snapshot3 = BrowserWindowSessionStore.Load(dataRoot2);
					if ((object)snapshot3 != null)
					{
						windows = snapshot3.Windows;
						if (windows != null && windows.Count == 1)
						{
							string activeWindowId = snapshot3.ActiveWindowId;
							if (activeWindowId == text6 && BrowserWindowSessionStore.RemoveWindow(dataRoot2, text6))
							{
								snapshot3 = BrowserWindowSessionStore.Load(dataRoot2);
								if ((object)snapshot3 != null)
								{
									windows = snapshot3.Windows;
									if (windows != null && windows.Count == 0)
									{
										condition2 = ((snapshot3.ActiveWindowId == null) ? 1 : 0);
										goto IL_0630;
									}
								}
								condition2 = 0;
								goto IL_0630;
							}
						}
					}
				}
			}
			condition2 = 0;
			goto IL_0630;
			IL_13c1:
			int condition3;
			Require((byte)condition3 != 0, "webtoon metering counts only consecutive focused samples and drops stale gaps");
			Require(YoutubePlaybackIntervalTracker.ExtractVideoId(new Uri("https://www.youtube.com/watch?v=aqz-KE-bpKQ&list=qa")) == "aqz-KE-bpKQ" && YoutubePlaybackIntervalTracker.ExtractVideoId(new Uri("https://www.youtube.com/shorts/aqz-KE-bpKQ")) == "aqz-KE-bpKQ" && YoutubePlaybackIntervalTracker.ExtractVideoId(new Uri("https://www.youtube.com/live/aqz-KE-bpKQ")) == "aqz-KE-bpKQ" && YoutubePlaybackIntervalTracker.ExtractVideoId(new Uri("https://www.youtube.com/embed/aqz-KE-bpKQ")) == "aqz-KE-bpKQ" && YoutubePlaybackIntervalTracker.ExtractVideoId(new Uri("https://www.youtube.com/playlist?list=qa")) == null && "(()=>{const u=new URL(location.href);return u.searchParams.get('v')||u.pathname.match(/^\\/(?:shorts|live|embed)\\/([^/?#]+)/)?.[1]||'';})()".Contains("shorts", StringComparison.Ordinal) && "(()=>{const u=new URL(location.href);return u.searchParams.get('v')||u.pathname.match(/^\\/(?:shorts|live|embed)\\/([^/?#]+)/)?.[1]||'';})()".Contains("live", StringComparison.Ordinal) && "(()=>{const u=new URL(location.href);return u.searchParams.get('v')||u.pathname.match(/^\\/(?:shorts|live|embed)\\/([^/?#]+)/)?.[1]||'';})()".Contains("embed", StringComparison.Ordinal), "YouTube playback identity accepts watch, Shorts, live and embed routes without inventing playlist IDs");
			YoutubePlaybackIntervalTracker youtubePlaybackIntervalTracker = new YoutubePlaybackIntervalTracker();
			YoutubePlaybackIntervalTracker.PlaybackSample playbackSample = new YoutubePlaybackIntervalTracker.PlaybackSample("qa-document", "aqz-KE-bpKQ", 10000L, 10.0, 1.0, Foreground: true, Visible: true, Playing: true, Seeking: false, AdShowing: false, Ready: true);
			YoutubePlaybackIntervalTracker.PlaybackSample playbackSample2 = playbackSample with
			{
				MonotonicMilliseconds = 11000L,
				PositionSeconds = 11.0
			};
			Require(youtubePlaybackIntervalTracker.Observe(playbackSample) == 0L && youtubePlaybackIntervalTracker.LastObservationOutcome == "first-sample" && youtubePlaybackIntervalTracker.Observe(playbackSample2) == 1000 && youtubePlaybackIntervalTracker.LastObservationOutcome == "verified-playback", "YouTube samples create media-verified elapsed intervals");
			YoutubePlaybackIntervalTracker.PlaybackSample current = playbackSample2 with
			{
				MonotonicMilliseconds = 12000L,
				PositionSeconds = 12.0,
				Foreground = false,
				Visible = false
			};
			Require(youtubePlaybackIntervalTracker.Observe(current) == 1000 && youtubePlaybackIntervalTracker.LastObservationOutcome == "verified-playback", "YouTube daily accounting includes verified background playback, matching Firefox's media-event tracking");
			YoutubePlaybackIntervalTracker previewTracker = new YoutubePlaybackIntervalTracker();
			YoutubePlaybackIntervalTracker.PlaybackSample previewSample = new YoutubePlaybackIntervalTracker.PlaybackSample("qa-preview-doc", "inline-preview", 10000L, 1.0, 1.0, Foreground: true, Visible: true, Playing: true, Seeking: false, AdShowing: false, Ready: true);
			YoutubePlaybackIntervalTracker.PlaybackSample previewSample2 = previewSample with
			{
				MonotonicMilliseconds = 11500L,
				PositionSeconds = 2.5
			};
			YoutubePlaybackIntervalTracker.PlaybackSample previewSampleStop = previewSample2 with
			{
				MonotonicMilliseconds = 12000L,
				PositionSeconds = 3.0,
				Playing = false
			};
			string previewObserverScript = MainForm.BuildYoutubeMainObserverScript("qa-preview-doc");
			Require(previewObserverScript.Contains("ytd-video-preview", StringComparison.Ordinal) && previewObserverScript.Contains("#inline-preview-player", StringComparison.Ordinal) && previewObserverScript.Contains("inline-preview", StringComparison.Ordinal) && previewObserverScript.Contains("lastHoveredCardTitle", StringComparison.Ordinal) && previewObserverScript.Contains("isPreviewVideo", StringComparison.Ordinal) && previewObserverScript.Contains("postStopIfNeeded", StringComparison.Ordinal) && previewObserverScript.Contains("ensurePreviewWatchdog", StringComparison.Ordinal) && previewObserverScript.Contains("ytm-shorts-lockup-view-model", StringComparison.Ordinal) && previewTracker.Observe(previewSample) == 0L && previewTracker.Observe(previewSample2) == 1500 && previewTracker.LastObservationOutcome == "verified-playback" && previewTracker.Observe(previewSampleStop) == 0L && previewTracker.LastObservationOutcome == "media-not-playing", "YouTube thumbnail hover inline preview playback is observed and accounted in watch time");
			string embedObserverScript = MainForm.BuildYoutubeEmbedObserverScript("qa-embed-doc");
			Require(MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://www.youtube.com/"), null) && !MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://music.youtube.com/"), null) && MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://blog.naver.com/post/1"), new Uri("https://www.youtube.com/embed/aqz-KE-bpKQ")) && MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://band.us/band/1"), new Uri("https://www.youtube-nocookie.com/embed/aqz-KE-bpKQ")) && !MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://blog.naver.com/post/1"), null) && embedObserverScript.Contains("threefFocusFenseBudgetBlocked", StringComparison.Ordinal) && embedObserverScript.Contains("isPreview:false", StringComparison.Ordinal), "External YouTube embed playback origins and budget pause enforcement are accepted");
			string dataRoot3 = Path.Combine(text, "synthetic-budget-sync");
			YoutubeBudgetContractHandler youtubeBudgetContractHandler = new YoutubeBudgetContractHandler();
			JsonElement value;
			using (YoutubeBudgetSyncClient youtubeBudgetSyncClient = new YoutubeBudgetSyncClient(dataRoot3, youtubeBudgetContractHandler))
			{
				long num = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				youtubeBudgetSyncClient.AddVerifiedInterval(num - 60000, num);
				Require(youtubeBudgetSyncClient.PendingCount == 1, "verified playback sample enters private outbox");
				Require(youtubeBudgetSyncClient.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && youtubeBudgetSyncClient.PendingCount == 0 && (youtubeBudgetContractHandler.RequestUri?.EndsWith("/youtube/budget/sync?browser=3f", StringComparison.Ordinal) ?? false), "3F sends to the dedicated FocusFense budget endpoint and clears only acknowledged samples");
				using JsonDocument jsonDocument = JsonDocument.Parse(youtubeBudgetContractHandler.RequestBody ?? "{}");
				value = jsonDocument.RootElement;
				Require((from x in value.EnumerateObject()
					select x.Name).SequenceEqual(new _003C_003Ez__ReadOnlySingleElementList<string>("intervals")) && !youtubeBudgetContractHandler.RequestBody.Contains("videoId", StringComparison.OrdinalIgnoreCase) && !youtubeBudgetContractHandler.RequestBody.Contains("title", StringComparison.OrdinalIgnoreCase) && youtubeBudgetSyncClient.IsBudgetExceeded(DateTimeOffset.UtcNow), "3F budget payload contains only timestamps and applies returned shared interval policy");
			}
			string dataRoot4 = Path.Combine(text, "synthetic-budget-sync-slow");
			YoutubeBudgetContractHandler handler = new YoutubeBudgetContractHandler(TimeSpan.FromSeconds(2.5));
			using (YoutubeBudgetSyncClient youtubeBudgetSyncClient2 = new YoutubeBudgetSyncClient(dataRoot4, handler))
			{
				long num2 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				youtubeBudgetSyncClient2.AddVerifiedInterval(num2 - 5000, num2);
				Require(youtubeBudgetSyncClient2.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && youtubeBudgetSyncClient2.PendingCount == 0 && youtubeBudgetSyncClient2.LastSyncStatus == "intervals-acknowledged", "budget sync tolerates slow FocusFense account readback beyond the former two-second timeout");
			}
			string dataRoot5 = Path.Combine(text, "synthetic-budget-sync-missing-policy");
			YoutubeBudgetContractHandler handler2 = new YoutubeBudgetContractHandler(null, omitPolicy: true);
			using (YoutubeBudgetSyncClient youtubeBudgetSyncClient3 = new YoutubeBudgetSyncClient(dataRoot5, handler2))
			{
				long num3 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				youtubeBudgetSyncClient3.AddVerifiedInterval(num3 - 5000, num3);
				Require(youtubeBudgetSyncClient3.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && youtubeBudgetSyncClient3.PendingCount == 0 && youtubeBudgetSyncClient3.TodayUsageMs(DateTimeOffset.UtcNow) >= 4000 && youtubeBudgetSyncClient3.PolicySource == "firefox-local-default" && youtubeBudgetSyncClient3.LastSyncStatus == "intervals-acknowledged-policy-default", "valid shared intervals are accepted without policy; usage remains visible under explicitly labeled Firefox defaults");
				using YoutubeBudgetSyncClient youtubeBudgetSyncClient4 = new YoutubeBudgetSyncClient(dataRoot5, new YoutubeBudgetContractHandler(null, omitPolicy: true));
				Require(youtubeBudgetSyncClient4.TodayUsageMs(DateTimeOffset.UtcNow) >= 4000 && youtubeBudgetSyncClient4.PolicySource == "firefox-local-default" && youtubeBudgetSyncClient4.LastSyncStatus == "cached-readback", "shared usage and policy source survive client restart in the versioned cache");
			}
			string dataRoot6 = Path.Combine(text, "synthetic-budget-sync-partial-readback");
			YoutubeBudgetContractHandler handler3 = new YoutubeBudgetContractHandler(null, omitPolicy: true, omitTimezone: false, omitPendingEcho: true);
			using (YoutubeBudgetSyncClient youtubeBudgetSyncClient5 = new YoutubeBudgetSyncClient(dataRoot6, handler3))
			{
				long num4 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				youtubeBudgetSyncClient5.AddVerifiedInterval(num4 - 5000, num4);
				Require(!youtubeBudgetSyncClient5.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && youtubeBudgetSyncClient5.PendingCount == 1 && youtubeBudgetSyncClient5.PolicySource == "firefox-local-default" && youtubeBudgetSyncClient5.TodayUsageMs(DateTimeOffset.UtcNow) >= 55000 && youtubeBudgetSyncClient5.LastSyncStatus == "shared-usage-readback-partial-policy-default", "partial FocusFense readback preserves unacknowledged outbox while accepting current shared usage and local default policy");
				using YoutubeBudgetSyncClient youtubeBudgetSyncClient6 = new YoutubeBudgetSyncClient(dataRoot6, new YoutubeBudgetContractHandler(null, omitPolicy: true));
				Require(youtubeBudgetSyncClient6.PendingCount == 1 && youtubeBudgetSyncClient6.LastSyncStatus == "cached-readback" && youtubeBudgetSyncClient6.PolicySource == "firefox-local-default" && youtubeBudgetSyncClient6.TodayUsageMs(DateTimeOffset.UtcNow) >= 55000, "partial sync restart preserves the remaining outbox and cached shared policy source");
			}
			string dataRoot7 = Path.Combine(text, "synthetic-budget-sync-optional-timezone");
			YoutubeBudgetContractHandler handler4 = new YoutubeBudgetContractHandler(null, omitPolicy: false, omitTimezone: true);
			using (YoutubeBudgetSyncClient youtubeBudgetSyncClient7 = new YoutubeBudgetSyncClient(dataRoot7, handler4))
			{
				long num5 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				youtubeBudgetSyncClient7.AddVerifiedInterval(num5 - 5000, num5);
				Require(youtubeBudgetSyncClient7.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && youtubeBudgetSyncClient7.PendingCount == 0 && youtubeBudgetSyncClient7.LastSyncStatus == "intervals-acknowledged", "valid FocusFense v1 policy without optional timezone offset acknowledges and clears only the confirmed interval");
			}
			using (JsonDocument jsonDocument2 = JsonDocument.Parse(YoutubeBudgetPageContract.Serialize(new YoutubeBudgetSyncClient.BudgetSnapshot(3600000L, 600000L, 180.0, 10.0, DailyEnabled: true, HourlyEnabled: true, Exceeded: true, "focusfense-shared-policy", "policy-readback"))))
			{
				JsonElement rootElement = jsonDocument2.RootElement;
				Require(rootElement.TryGetProperty("todayUsedMs", out var value2) && value2.GetInt64() == 3600000 && rootElement.TryGetProperty("hourUsedMs", out var value3) && value3.GetInt64() == 600000 && rootElement.TryGetProperty("dailyLimitMinutes", out var value4) && value4.GetDouble() == 180.0 && rootElement.TryGetProperty("hourlyLimitMinutes", out var value5) && value5.GetDouble() == 10.0 && rootElement.TryGetProperty("exceeded", out var value6) && value6.GetBoolean() && rootElement.TryGetProperty("dailyEnabled", out var value7) && value7.GetBoolean() && !rootElement.TryGetProperty("TodayUsedMs", out value), "YouTube page payload uses the lowercase keys expected by Firefox-derived meter and pause module");
			}
			BrowserAppearance @default = BrowserAppearance.Default;
			AppearanceSettingsStore.Save(text, @default with
			{
				AccentHex = "#123ABC",
				ShowWidgets = false,
				SearchProvider = "bing"
			});
			BrowserAppearance browserAppearance = AppearanceSettingsStore.Load(text);
			Require(browserAppearance.AccentHex == "#123ABC" && !browserAppearance.ShowWidgets && browserAppearance.SearchProvider == "bing", "appearance and search provider save/reload");
			AppearanceSettingsStore.Save(text, @default with
			{
				EnablePageContentScanning = true,
				EnableSearchResultScanning = false,
				EnableYoutubeFeedScanning = true
			});
			browserAppearance = AppearanceSettingsStore.Load(text);
			Require(!browserAppearance.EnableSearchResultScanning && browserAppearance.EnableYoutubeFeedScanning, "search result and YouTube feed scan scopes persist independently");
			AppearanceSettingsStore.Save(text, @default with
			{
				EnablePageContentScanning = true,
				EnableSearchResultScanning = true,
				EnableYoutubeFeedScanning = false
			});
			browserAppearance = AppearanceSettingsStore.Load(text);
			Require(browserAppearance.EnableSearchResultScanning && !browserAppearance.EnableYoutubeFeedScanning, "YouTube scan scope can be disabled without disabling search-result scans");
			string path3 = Path.Combine(AppearanceSettingsStore.AppearanceRoot(text), "appearance.v1.json");
			string text7 = File.ReadAllText(path3);
			BrowserAppearance browserAppearance2 = AppearanceSettingsStore.Load(Path.Combine(text, "first-run-defaults"));
			Require(browserAppearance2.EnableSearchResultScanning && !browserAppearance2.EnableYoutubeFeedScanning, "first-run defaults enforce search-result rules while leaving YouTube feed scans off");
			Dictionary<string, JsonElement> dictionary = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text7) ?? throw new InvalidDataException("Appearance fixture could not be parsed.");
			dictionary.Remove("searchProvider");
			File.WriteAllText(path3, JsonSerializer.Serialize(dictionary));
			Require(AppearanceSettingsStore.Load(text).SearchProvider == "google", "older appearance settings default to Google");
			dictionary.Remove("enableSearchResultScanning");
			dictionary.Remove("enableYoutubeFeedScanning");
			dictionary["enablePageContentScanning"] = JsonSerializer.SerializeToElement(value: false);
			File.WriteAllText(path3, JsonSerializer.Serialize(dictionary));
			browserAppearance = AppearanceSettingsStore.Load(text);
			Require(browserAppearance.EnableSearchResultScanning && !browserAppearance.EnableYoutubeFeedScanning, "legacy settings without per-scope choices default search-result enforcement on and YouTube scans off");
			File.WriteAllText(path3, text7);
			string text8 = FocusFenseResultFilter.CreateScript("{\"revision\":\"deep-check\",\"domains\":[],\"keywords\":[]}");
			Require(text8.Contains("moduleId:'3f.focusfense.result-filter'", StringComparison.Ordinal) && text8.Contains("moduleVersion:cfg.moduleVersion", StringComparison.Ordinal) && text8.Contains("moduleSha256:cfg.moduleSha256", StringComparison.Ordinal), "page filter module reports stable identity, API module version and content hash");
			Require(text8.Contains("window.removeEventListener('popstate',onPopState)", StringComparison.Ordinal) && text8.Contains("document.removeEventListener('yt-navigate-finish',onYoutubeNavigate)", StringComparison.Ordinal) && text8.Contains("if (disposed) return;", StringComparison.Ordinal), "page scan lifecycle removes SPA listeners and ignores work after disable");
			Require(text8.Contains("const rebindObserverRoots = () =>", StringComparison.Ordinal) && text8.Contains("if (!roots) rebindObserverRoots();", StringComparison.Ordinal) && text8.Contains("state.observerRoots=roots.length", StringComparison.Ordinal), "SPA route rescan rebinds mutation observation to the current result/feed root");
			Require(text8.Contains("!cardSelector", StringComparison.Ordinal) && text8.Contains("const observationRootSelector = youtube ? 'ytd-app,#content,#page-manager'", StringComparison.Ordinal) && text8.Contains("roots.forEach(root => observer.observe(root", StringComparison.Ordinal) && text8.Contains("else if (cardSelector) roots.forEach(add)", StringComparison.Ordinal) && text8.Contains("if (++linkCount > 128) break", StringComparison.Ordinal) && !text8.Contains("[...(node.querySelectorAll?.('a[href]')", StringComparison.Ordinal), "disabled card selector cannot throw and link matching is single-pass/bounded");
			Require(text8.Contains("totalScanMilliseconds+=state.lastScanMilliseconds", StringComparison.Ordinal) && text8.Contains("scanCount:0,lastScanMilliseconds:0,totalScanMilliseconds:0", StringComparison.Ordinal), "page filter records scan timings for isolated performance QA");
			string text9 = Path.Combine(text, "image-input");
			Directory.CreateDirectory(text9);
			string text10 = Path.Combine(text9, "qa.png");
			using (Bitmap bitmap = new Bitmap(3, 2))
			{
				bitmap.Save(text10, ImageFormat.Png);
			}
			string text11 = AppearanceSettingsStore.CopyBackgroundImage(text, text10);
			AppearanceSettingsStore.Save(text, @default with
			{
				BackgroundImagePath = text11
			});
			Require(AppearanceSettingsStore.Load(text).BackgroundImagePath == text11, "custom wallpaper copy/hash/reload");
			bool condition4 = false;
			try
			{
				AppearanceSettingsStore.Save(text, @default with
				{
					BackgroundImagePath = text10
				});
			}
			catch (InvalidDataException)
			{
				condition4 = true;
			}
			Require(condition4, "wallpaper outside owned directory rejected");
			File.AppendAllText(text11, "tamper");
			Require(AppearanceSettingsStore.Load(text) == BrowserAppearance.Default, "wallpaper hash mismatch falls back");
			string text12 = Path.Combine(text9, "invalid.jpg");
			File.WriteAllText(text12, "not an image");
			bool condition5 = false;
			try
			{
				AppearanceSettingsStore.CopyBackgroundImage(text, text12);
			}
			catch (Exception ex2) when (((ex2 is ArgumentException || ex2 is InvalidDataException || ex2 is ExternalException) ? 1 : 0) != 0)
			{
				condition5 = true;
			}
			Require(condition5, "invalid image content rejected");
			string path4 = Path.Combine(AppearanceSettingsStore.AppearanceRoot(text), "appearance.v1.json");
			string contents = File.ReadAllText(path4);
			File.WriteAllText(path4, "{\"schemaVersion\":99}");
			Require(AppearanceSettingsStore.Load(text) == BrowserAppearance.Default, "invalid appearance falls back");
			File.WriteAllText(path4, contents);
			using (BrowserDesignTokens browserDesignTokens = BrowserDesignTokens.Create())
			{
				browserDesignTokens.Initialize(text);
				long @int = JsonDocument.Parse(File.ReadAllText(Path.Combine(text, "Modules", "theme.runtime.json"))).RootElement.GetProperty("generation").GetInt64();
				browserDesignTokens.SaveAppearance(text, @default with
				{
					AccentHex = "#224466"
				});
				Require(browserDesignTokens.Accent == ColorTranslator.FromHtml("#224466") && browserDesignTokens.Version == "1.1.1", "theme live apply/version");
				string path5 = Path.Combine(text, "Modules", "theme.v1.json");
				string text13 = File.ReadAllText(path5).Replace("\"version\": \"1.1.1\"", "\"version\": \"1.1.0\"", StringComparison.Ordinal).Replace("\"accent\": \"#224466\"", "\"accent\": \"#AA3300\"", StringComparison.Ordinal);
				File.WriteAllText(path5, text13);
				Thread.Sleep(650);
				Require(browserDesignTokens.Accent == ColorTranslator.FromHtml("#224466"), "stale theme version rejected");
				string text14 = text13.Replace("\"version\": \"1.1.0\"", "\"version\": \"1.1.2\"", StringComparison.Ordinal).Replace("\"accent\": \"#AA3300\"", "\"accent\": \"#336699\"", StringComparison.Ordinal);
				File.WriteAllText(path5, text14);
				Thread.Sleep(650);
				Require(browserDesignTokens.Accent == ColorTranslator.FromHtml("#336699") && browserDesignTokens.Version == "1.1.2", "newer theme version live apply");
				string contents2 = text14.Replace("\"accent\": \"#336699\"", "\"accent\": \"#AA3300\"", StringComparison.Ordinal);
				File.WriteAllText(path5, contents2);
				Thread.Sleep(650);
				Require(browserDesignTokens.Accent == ColorTranslator.FromHtml("#336699"), "same-version changed theme rejected");
				File.WriteAllText(Path.Combine(text, "Modules", "theme.v1.json"), "{\"moduleId\":\"wrong\"}");
				Thread.Sleep(650);
				Require(browserDesignTokens.Accent == ColorTranslator.FromHtml("#336699"), "invalid theme candidate rollback");
				JsonElement rootElement2 = JsonDocument.Parse(File.ReadAllText(Path.Combine(text, "Modules", "theme.runtime.json"))).RootElement;
				Require(rootElement2.GetProperty("state").GetString() == "rejected" && rootElement2.GetProperty("generation").GetInt64() == @int + 2 && rootElement2.GetProperty("version").GetString() == "1.1.2", "theme runtime reports rollback without changing active generation");
				bool condition6 = false;
				try
				{
					browserDesignTokens.SaveAppearance(Path.Combine(text, "other"), @default);
				}
				catch (InvalidOperationException)
				{
					condition6 = true;
				}
				Require(condition6, "theme rejects a different profile root");
			}
			string text15 = Path.Combine(text, "library-profile");
			BrowserLibraryStore library = new BrowserLibraryStore(text15);
			library.RecordVisit("unsafe", "file:///private.txt");
			library.RecordVisit("unsafe", "javascript:alert(1)");
			Require(library.LoadHistory().Count == 0, "library rejects non-web schemes");
			library.RecordVisit("credentials", "https://qauser:secret-QA-credential@example.com/private?q=1#fragment");
			library.AddBookmark("credentials", "https://qauser:secret-QA-credential@example.com/bookmark#fragment");
			Require(!(File.ReadAllText(Path.Combine(text15, "Library", "history.json")) + File.ReadAllText(Path.Combine(text15, "Library", "bookmarks.json"))).Contains("secret-QA-credential", StringComparison.Ordinal) && library.LoadHistory().Single().Url == "https://example.com/private?q=1" && library.LoadBookmarks().Single().Url == "https://example.com/bookmark", "history and bookmarks strip URL credentials");
			library.ClearHistory();
			library.RemoveBookmark("https://example.com/bookmark");
			library.RecordVisit("long", "https://example.com/" + new string('a', 4100));
			Require(library.LoadHistory().Count == 0, "oversized history URL rejected");
			library.RecordVisit(" first ", "https://example.com/path?q=1#fragment");
			library.RecordVisit("duplicate", "https://example.com/path?q=1#another");
			Require(library.LoadHistory().Count == 1 && library.LoadHistory()[0].Url == "https://example.com/path?q=1", "history canonicalization and burst de-duplication");
			library.AddBookmark("one", "https://example.com/bookmark#one");
			library.AddBookmark("two", "https://example.com/bookmark#two");
			Require(library.LoadBookmarks().Count == 1, "bookmark canonicalization and de-duplication");
			Parallel.For(0, 25, delegate(int i)
			{
				library.AddBookmark("parallel", $"https://parallel.example/{i}");
			});
			Require(library.LoadBookmarks().Count == 26, "concurrent bookmark writes");
			string path6 = Path.Combine(text15, "Library", "history.json");
			HistoryEntry[] value8 = (from i in Enumerable.Range(0, 2000)
				select new HistoryEntry("seed", $"https://history.example/{i}", DateTimeOffset.UtcNow.AddSeconds(-i - 1))).ToArray();
			File.WriteAllText(path6, JsonSerializer.Serialize(value8));
			Stopwatch stopwatch = Stopwatch.StartNew();
			library.RecordVisit("history", "https://history.example/new");
			stopwatch.Stop();
			Require(library.LoadHistory().Count == 2000, "history hard cap");
			Console.WriteLine($"deep-check history-at-cap write durationMs={stopwatch.Elapsed.TotalMilliseconds:F1}");
			library.ClearHistory();
			Require(library.LoadHistory().Count == 0, "clear history");
			File.WriteAllText(Path.Combine(text15, "Library", "bookmarks.json"), "not json");
			Require(library.LoadBookmarks().Count == 0, "malformed library JSON recovery");
			string text16 = Path.Combine(text, "extension-source");
			Directory.CreateDirectory(text16);
			File.WriteAllText(Path.Combine(text16, "manifest.json"), "{\"manifest_version\":3,\"name\":\"QA Extension\",\"version\":\"1.0\",\"permissions\":[\"storage\"]}");
			File.WriteAllText(Path.Combine(text16, "worker.js"), "self.qa = true;");
			ExtensionCandidate candidate = ExtensionStore.Inspect(text16);
			ExtensionRegistration extensionRegistration = ExtensionStore.Add(text, text16, candidate);
			Require(ExtensionStore.ReadInstalled(text).Count == 1 && ExtensionStore.LoadPaths(text).Count == 1, "extension inspect/add/index");
			File.AppendAllText(Path.Combine(text, "Extensions", extensionRegistration.RelativePath, "worker.js"), "// pre-existing destination tampered");
			bool condition7 = false;
			try
			{
				ExtensionStore.Add(text, text16, candidate);
			}
			catch (IOException)
			{
				condition7 = true;
			}
			Require(condition7, "tampered existing extension copy rejected during re-add");
			File.AppendAllText(Path.Combine(text16, "worker.js"), "// changed after review");
			bool condition8 = false;
			try
			{
				ExtensionStore.Add(text, text16, candidate);
			}
			catch (IOException)
			{
				condition8 = true;
			}
			Require(condition8, "extension source change after inspection rejected");
			Require(ExtensionStore.ReadInstalled(text).Count == 0, "tampered installed extension excluded");
			string text17 = Path.Combine(text, "extension-invalid");
			Directory.CreateDirectory(text17);
			File.WriteAllText(Path.Combine(text17, "manifest.json"), "{\"manifest_version\":4,\"name\":\"bad\",\"version\":\"1\"}");
			bool condition9 = false;
			try
			{
				ExtensionStore.Inspect(text17);
			}
			catch (InvalidDataException)
			{
				condition9 = true;
			}
			Require(condition9, "unsupported extension manifest rejected");
			string text18 = NewTabPageTemplate.Render(new NewTabPageOptions("<img src=x onerror=alert(1)>", "red;url(javascript:1)", "Arial\" onload=alert(1)", "data:text/html;base64,PHNjcmlwdD4=", ShowShortcuts: false, ShowWidgets: false));
			Require(text18.Contains("&lt;img", StringComparison.Ordinal) && !text18.Contains("data:text/html", StringComparison.Ordinal) && !text18.Contains("red;url(javascript:1)", StringComparison.Ordinal) && text18.Contains(" hidden", StringComparison.Ordinal), "new-tab user input escaping and unsafe values");
			string[] array2 = new string[7] { "#FFFF00", "#00FFFF", "#000000", "#FFFFFF", "#7950D9", "#767676", "#FF0033" };
			foreach (string text19 in array2)
			{
				Color color = ColorTranslator.FromHtml(text19);
				Color color2 = AccessibleColor.ForegroundFor(color);
				Color first = AccessibleColor.EnsureContrastOn(color, Color.White);
				Color first2 = AccessibleColor.EnsureContrastOn(color, Color.White, 3.0);
				string text20 = NewTabPageTemplate.Render(new NewTabPageOptions("contrast", text19, "Segoe UI", null, ShowShortcuts: true, ShowWidgets: true));
				Require(AccessibleColor.ContrastRatio(color2, color) >= 4.5 && AccessibleColor.ContrastRatio(first, Color.White) >= 4.5 && AccessibleColor.ContrastRatio(first2, Color.White) >= 3.0 && text20.Contains("--accent-ink: " + ((color2 == Color.Black) ? "#000000" : "#FFFFFF"), StringComparison.Ordinal) && text20.Contains("--accent-symbol: " + string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", first.R, first.G, first.B), StringComparison.Ordinal), "user accent has contrast-aware new-tab foreground " + text19);
			}
			for (int k = 0; k <= 255; k += 5)
			{
				Color color3 = Color.FromArgb(k, k, k);
				Require(AccessibleColor.ContrastRatio(AccessibleColor.ForegroundFor(color3), color3) >= 4.5, "text contrast remains AA across gray accent range " + k);
			}
			Require(FocusFenseRuleAdapter.HostMatches("sub.example.com", "example.com") && !FocusFenseRuleAdapter.HostMatches("notexample.com", "example.com") && FocusFenseRuleAdapter.HostMatches("192.0.2.1", "192.0.2.1") && !FocusFenseRuleAdapter.HostMatches("192.0.2.10", "192.0.2.1") && FocusFenseRuleAdapter.HostMatches("2001:db8::1", "2001:0db8::1") && FocusFenseRuleAdapter.NormalizeDomain("kyadong*.top") == "kyadong*.top" && FocusFenseRuleAdapter.HostMatches("kyadong22.top", "kyadong*.top") && FocusFenseRuleAdapter.HostMatches("www.kyadong123.top", "kyadong*.top") && FocusFenseRuleAdapter.HostMatches("m.www.kyadong007.top", "kyadong*.top") && !FocusFenseRuleAdapter.HostMatches("evilkyadong22.top", "kyadong*.top") && !FocusFenseRuleAdapter.HostMatches("kyadong22.top.example.org", "kyadong*.top") && !FocusFenseRuleAdapter.HostMatches("kyadong22.org", "kyadong*.top"), "domain/IP/wildcard rule matching boundaries");
			RunWildcardBlockChecks();
			string downloadsRoot = Path.Combine(text, "Downloads");
			Directory.CreateDirectory(downloadsRoot);
			string text21 = BrowserDownloadHandler.SanitizeFileName("..\\..\\escape?.txt");
			Require(text21 == "escape_.txt" && !Path.IsPathRooted(text21) && !text21.Contains(Path.DirectorySeparatorChar), "download filename strips traversal and invalid Windows characters");
			Require(BrowserDownloadHandler.SanitizeFileName("한글-資料.txt") == "한글-資料.txt", "download filename preserves Unicode");
			Require(BrowserDownloadHandler.SanitizeFileName("CON.txt") == "_CON.txt" && BrowserDownloadHandler.SanitizeFileName("name. ") == "name", "download filename protects Windows device names and trailing dots/spaces");
			File.WriteAllText(Path.Combine(downloadsRoot, "report.txt"), "existing");
			string firstCollision = BrowserDownloadHandler.ResolveDestination(downloadsRoot, "report.txt");
			Require(Path.GetFileName(firstCollision) == "report (1).txt", "download collision gets a numbered filename");
			Require(Path.GetFileName(BrowserDownloadHandler.ResolveDestination(downloadsRoot, "report.txt", File.Exists, (string path) => path.Equals(firstCollision, StringComparison.OrdinalIgnoreCase))) == "report (2).txt", "active concurrent download reservation avoids collision");
			File.WriteAllText(Path.Combine(downloadsRoot, "first.txt"), "one");
			DownloadLocationSettings.SetCustomDirectory(downloadsRoot, downloadsRoot);
			using (DownloadsDialog downloadsDialog = new DownloadsDialog(downloadsRoot))
			{
				Require(downloadsDialog.ListedFileCount == 2, "downloads dialog initially lists existing files");
				File.WriteAllText(Path.Combine(downloadsRoot, "second.txt"), "two");
				Button? button2 = downloadsDialog.Controls.OfType<FlowLayoutPanel>().SelectMany((FlowLayoutPanel panel) => panel.Controls.OfType<Button>()).SingleOrDefault((Button button) => button.Text == "Refresh");
				downloadsDialog.RefreshFilesForQa();
				Require(button2 != null && downloadsDialog.ListedFileCount == 3, "downloads dialog refresh operation includes newly completed files and exposes its Refresh action");
			}
			string text22 = Path.Combine(downloadsRoot, "cancel-test.bin");
			File.WriteAllBytes(text22 + ".crdownload", new byte[3] { 1, 2, 3 });
			BrowserDownloadHandler.RemoveCancelledPartialFiles(text22);
			Require(!File.Exists(text22) && !File.Exists(text22 + ".crdownload"), "cancelled download cleanup removes only its exact partial destination");
			int progressId = 9916;
			string progressPath = Path.Combine(downloadsRoot, "progress.bin");
			File.WriteAllBytes(progressPath + ".crdownload", new byte[32768]);
			using (DownloadsDialog downloadsDialog2 = new DownloadsDialog(downloadsRoot, null, () => new _003C_003Ez__ReadOnlySingleElementList<BrowserDownloadHandler.ActiveDownloadSnapshot>(new BrowserDownloadHandler.ActiveDownloadSnapshot(progressId, progressPath, 0, "Paused", 0L, 1000000L, IsPaused: true, CallbackDisposed: false, null))))
			{
				(string, string)? tuple = downloadsDialog2.ActiveRowForQa(progressId);
				int condition10;
				if (tuple.HasValue)
				{
					(string, string) valueOrDefault = tuple.GetValueOrDefault();
					if (valueOrDefault.Item1 == "Paused · 3%")
					{
						condition10 = ((valueOrDefault.Item2 == "32.8 KB") ? 1 : 0);
						goto IL_2f57;
					}
				}
				condition10 = 0;
				goto IL_2f57;
				IL_2f57:
				Require((byte)condition10 != 0, "paused download progress and size fall back to the owned .crdownload length when CefSharp bytes lag");
			}
			File.Delete(progressPath + ".crdownload");
			int activeId = 9917;
			bool cancelDispatched = false;
			using (DownloadsDialog downloadsDialog3 = new DownloadsDialog(downloadsRoot, null, () => new _003C_003Ez__ReadOnlySingleElementList<BrowserDownloadHandler.ActiveDownloadSnapshot>(new BrowserDownloadHandler.ActiveDownloadSnapshot(activeId, Path.Combine(downloadsRoot, "active.bin"), 47, "Paused", 470L, 1000L, IsPaused: true, CallbackDisposed: false, null)), delegate(int id)
			{
				cancelDispatched = id == activeId;
				return Task.FromResult(cancelDispatched);
			}))
			{
				Require(downloadsDialog3.ListedActiveDownloadCount == 1 && downloadsDialog3.ListedFileCount == 3, "downloads dialog separates active transfers from completed files");
				Require(downloadsDialog3.CancelDownloadForQa(activeId).GetAwaiter().GetResult() && cancelDispatched, "downloads dialog cancel action dispatches the selected active id");
				return;
			}
			IL_13c0:
			condition3 = 0;
			goto IL_13c1;
			IL_0630:
			Require((byte)condition2 != 0, "window manifests restore active tabs, track focus, remove individually closed windows, and represent an empty session");
			Require(new Keys[30]
			{
				Keys.F5,
				Keys.F11,
				Keys.Escape,
				Keys.R | Keys.Control,
				Keys.R | Keys.Shift | Keys.Control,
				Keys.L | Keys.Control,
				Keys.E | Keys.Control,
				Keys.F6 | Keys.Control,
				Keys.T | Keys.Control,
				Keys.T | Keys.Shift | Keys.Control,
				Keys.N | Keys.Control,
				Keys.W | Keys.Control,
				Keys.W | Keys.Shift | Keys.Control,
				Keys.Q | Keys.Shift | Keys.Control,
				Keys.Tab | Keys.Control,
				Keys.Tab | Keys.Shift | Keys.Control,
				Keys.D1 | Keys.Control,
				Keys.D9 | Keys.Control,
				Keys.D0 | Keys.Control,
				Keys.F | Keys.Control,
				Keys.H | Keys.Control,
				Keys.Y | Keys.Control,
				Keys.J | Keys.Control,
				Keys.D | Keys.Control,
				Keys.P | Keys.Control,
				Keys.A | Keys.Shift | Keys.Control,
				Keys.Oemplus | Keys.Shift | Keys.Control,
				Keys.OemMinus | Keys.Shift | Keys.Control,
				Keys.Left | Keys.Alt,
				Keys.Right | Keys.Alt
			}.All(BrowserShortcutRouter.IsRouted) && !BrowserShortcutRouter.IsRouted(Keys.L | Keys.Control | Keys.Alt) && !BrowserShortcutRouter.IsRouted(Keys.F4) && !BrowserShortcutRouter.IsRouted(Keys.F4 | Keys.Shift | Keys.Control), "CEF keyboard routing covers browser shortcuts and leaves unrelated/system combinations to the page/OS");
			Require(GoogleSerpPrepaintGuard.IsGoogleSearchResults(new Uri("https://www.google.com/search?q=adult+list")) && GoogleSerpPrepaintGuard.IsGoogleSearchResults(new Uri("https://www.google.co.kr/search?q=adult+list")) && !GoogleSerpPrepaintGuard.IsGoogleSearchResults(new Uri("https://www.google.com/?q=not-results")) && !GoogleSerpPrepaintGuard.IsGoogleSearchResults(new Uri("https://www.google.com/search")) && !GoogleSerpPrepaintGuard.IsGoogleSearchResults(new Uri("https://evilgoogle.com/search?q=x")), "Google prepaint guard matches only HTTPS search-result routes with a query");
			Require("(() => {\r\n  let url;\r\n  try { url = new URL(location.href); } catch (_) { return; }\r\n  const host = url.hostname.toLowerCase().replace(/^www\\./, '').replace(/\\.$/, '');\r\n  const google = host === 'google.com' || /^google\\.(?:[a-z]{2}|co\\.[a-z]{2}|com\\.[a-z]{2})$/.test(host);\r\n  if (!google || url.pathname.toLowerCase() !== '/search' || !url.searchParams.has('q')) return;\r\n  if (window.__3fGoogleSerpPrepaintGuard) return;\r\n  const state = window.__3fGoogleSerpPrepaintGuard = { gated: false, released: false, blockedQuery: false, installedAt: performance.now(), releasedAt: 0, filterScanCount: 0, hiddenCount: 0 };\r\n  const style = document.createElement('style');\r\n  style.setAttribute('data-3f-google-serp-prepaint', '1');\r\n  style.textContent = '#main,#search,#rso,#islmp,#islrg{visibility:hidden!important}';\r\n  let observer = null;\r\n  const install = () => {\r\n    if (!document.documentElement) return false;\r\n    document.documentElement.appendChild(style);\r\n    document.documentElement.setAttribute('data-3f-google-serp-pending', '1');\r\n    state.gated = true;\r\n    if (observer) { observer.disconnect(); observer = null; }\r\n    return true;\r\n  };\r\n  if (!install()) {\r\n    observer = new MutationObserver(() => install());\r\n    observer.observe(document, { childList: true, subtree: true });\r\n  }\r\n  window.__3fGoogleSerpPrepaintRelease = (requireFilter) => {\r\n    if (!state.gated || state.released) return true;\r\n    const filter = window.__3fFocusFenseResultFilter;\r\n    if (requireFilter && (!filter || !['search','google-images'].includes(filter.page) || filter.scanCount < 1)) return false;\r\n    if (requireFilter && filter?.page === 'google-images' && filter.queryBlocked === true) {\r\n      state.blockedQuery = true;\r\n      state.filterScanCount = filter.scanCount;\r\n      state.hiddenCount = filter.hidden || 0;\r\n      return false;\r\n    }\r\n    state.blockedQuery = false;\r\n    state.filterScanCount = filter?.scanCount || 0;\r\n    state.hiddenCount = filter?.hidden || 0;\r\n    state.releasedAt = performance.now();\r\n    state.released = true;\r\n    if (observer) observer.disconnect();\r\n    style.remove();\r\n    document.documentElement?.removeAttribute('data-3f-google-serp-pending');\r\n    return true;\r\n  };\r\n  install();\r\n})();".Contains("data-3f-google-serp-pending", StringComparison.Ordinal) && "(() => {\r\n  let url;\r\n  try { url = new URL(location.href); } catch (_) { return; }\r\n  const host = url.hostname.toLowerCase().replace(/^www\\./, '').replace(/\\.$/, '');\r\n  const google = host === 'google.com' || /^google\\.(?:[a-z]{2}|co\\.[a-z]{2}|com\\.[a-z]{2})$/.test(host);\r\n  if (!google || url.pathname.toLowerCase() !== '/search' || !url.searchParams.has('q')) return;\r\n  if (window.__3fGoogleSerpPrepaintGuard) return;\r\n  const state = window.__3fGoogleSerpPrepaintGuard = { gated: false, released: false, blockedQuery: false, installedAt: performance.now(), releasedAt: 0, filterScanCount: 0, hiddenCount: 0 };\r\n  const style = document.createElement('style');\r\n  style.setAttribute('data-3f-google-serp-prepaint', '1');\r\n  style.textContent = '#main,#search,#rso,#islmp,#islrg{visibility:hidden!important}';\r\n  let observer = null;\r\n  const install = () => {\r\n    if (!document.documentElement) return false;\r\n    document.documentElement.appendChild(style);\r\n    document.documentElement.setAttribute('data-3f-google-serp-pending', '1');\r\n    state.gated = true;\r\n    if (observer) { observer.disconnect(); observer = null; }\r\n    return true;\r\n  };\r\n  if (!install()) {\r\n    observer = new MutationObserver(() => install());\r\n    observer.observe(document, { childList: true, subtree: true });\r\n  }\r\n  window.__3fGoogleSerpPrepaintRelease = (requireFilter) => {\r\n    if (!state.gated || state.released) return true;\r\n    const filter = window.__3fFocusFenseResultFilter;\r\n    if (requireFilter && (!filter || !['search','google-images'].includes(filter.page) || filter.scanCount < 1)) return false;\r\n    if (requireFilter && filter?.page === 'google-images' && filter.queryBlocked === true) {\r\n      state.blockedQuery = true;\r\n      state.filterScanCount = filter.scanCount;\r\n      state.hiddenCount = filter.hidden || 0;\r\n      return false;\r\n    }\r\n    state.blockedQuery = false;\r\n    state.filterScanCount = filter?.scanCount || 0;\r\n    state.hiddenCount = filter?.hidden || 0;\r\n    state.releasedAt = performance.now();\r\n    state.released = true;\r\n    if (observer) observer.disconnect();\r\n    style.remove();\r\n    document.documentElement?.removeAttribute('data-3f-google-serp-pending');\r\n    return true;\r\n  };\r\n  install();\r\n})();".Contains("#main,#search,#rso,#islmp,#islrg{visibility:hidden!important}", StringComparison.Ordinal) && "(() => {\r\n  let url;\r\n  try { url = new URL(location.href); } catch (_) { return; }\r\n  const host = url.hostname.toLowerCase().replace(/^www\\./, '').replace(/\\.$/, '');\r\n  const google = host === 'google.com' || /^google\\.(?:[a-z]{2}|co\\.[a-z]{2}|com\\.[a-z]{2})$/.test(host);\r\n  if (!google || url.pathname.toLowerCase() !== '/search' || !url.searchParams.has('q')) return;\r\n  if (window.__3fGoogleSerpPrepaintGuard) return;\r\n  const state = window.__3fGoogleSerpPrepaintGuard = { gated: false, released: false, blockedQuery: false, installedAt: performance.now(), releasedAt: 0, filterScanCount: 0, hiddenCount: 0 };\r\n  const style = document.createElement('style');\r\n  style.setAttribute('data-3f-google-serp-prepaint', '1');\r\n  style.textContent = '#main,#search,#rso,#islmp,#islrg{visibility:hidden!important}';\r\n  let observer = null;\r\n  const install = () => {\r\n    if (!document.documentElement) return false;\r\n    document.documentElement.appendChild(style);\r\n    document.documentElement.setAttribute('data-3f-google-serp-pending', '1');\r\n    state.gated = true;\r\n    if (observer) { observer.disconnect(); observer = null; }\r\n    return true;\r\n  };\r\n  if (!install()) {\r\n    observer = new MutationObserver(() => install());\r\n    observer.observe(document, { childList: true, subtree: true });\r\n  }\r\n  window.__3fGoogleSerpPrepaintRelease = (requireFilter) => {\r\n    if (!state.gated || state.released) return true;\r\n    const filter = window.__3fFocusFenseResultFilter;\r\n    if (requireFilter && (!filter || !['search','google-images'].includes(filter.page) || filter.scanCount < 1)) return false;\r\n    if (requireFilter && filter?.page === 'google-images' && filter.queryBlocked === true) {\r\n      state.blockedQuery = true;\r\n      state.filterScanCount = filter.scanCount;\r\n      state.hiddenCount = filter.hidden || 0;\r\n      return false;\r\n    }\r\n    state.blockedQuery = false;\r\n    state.filterScanCount = filter?.scanCount || 0;\r\n    state.hiddenCount = filter?.hidden || 0;\r\n    state.releasedAt = performance.now();\r\n    state.released = true;\r\n    if (observer) observer.disconnect();\r\n    style.remove();\r\n    document.documentElement?.removeAttribute('data-3f-google-serp-pending');\r\n    return true;\r\n  };\r\n  install();\r\n})();".Contains("['search','google-images'].includes(filter.page)", StringComparison.Ordinal) && GoogleSerpPrepaintGuard.ReleaseScript(requireFilter: true).Contains("['search','google-images'].includes(filter.page)", StringComparison.Ordinal) && GoogleSerpPrepaintGuard.ReleaseScript(requireFilter: true).Contains("filter.queryBlocked===true", StringComparison.Ordinal), "document-start gate stays closed for FF-blocked image queries and releases only after an allowed scan");
			Require(LinkContextMenuHandler.TryGetHttpLink("https://example.org/article", out string url2) && url2 == "https://example.org/article" && !LinkContextMenuHandler.TryGetHttpLink("javascript:alert(1)", out url) && !LinkContextMenuHandler.TryGetHttpLink("file:///C:/private.txt", out url), "link context actions accept only absolute HTTP(S) targets");
			Require(LinkContextMenuHandler.TryGetOpenMode((CefMenuCommand)50100, out var mode) && mode == LinkOpenMode.NewTab && LinkContextMenuHandler.TryGetOpenMode((CefMenuCommand)50101, out var mode2) && mode2 == LinkOpenMode.NewWindow && LinkContextMenuHandler.TryGetOpenMode((CefMenuCommand)26501, out var mode3) && mode3 == LinkOpenMode.NewTab && !LinkContextMenuHandler.TryGetOpenMode((CefMenuCommand)50102, out var _), "Chromium built-in and localized link menu commands route only to 3F tabs/windows");
			bool openInBackground = default(bool);
			Require(BrowserPopupHandler.TryResolveUserPopup("https://example.org/refuge", userGesture: true, out string url3) && url3 == "https://example.org/refuge" && BrowserPopupHandler.IsTabDisposition(WindowOpenDisposition.NewForegroundTab) && BrowserPopupHandler.IsTabDisposition(WindowOpenDisposition.NewBackgroundTab) && !BrowserPopupHandler.IsTabDisposition(WindowOpenDisposition.NewWindow) && BrowserPopupHandler.TryResolveTabTarget("https://example.org/middle", WindowOpenDisposition.NewForegroundTab, userGesture: false, out string url4) && url4 == "https://example.org/middle" && BrowserPopupHandler.TryResolveTabTarget("https://example.org/background", WindowOpenDisposition.NewBackgroundTab, userGesture: false, out string url5) && url5 == "https://example.org/background" && BrowserPopupHandler.TryResolveTabNavigation("https://example.org/background", WindowOpenDisposition.NewBackgroundTab, userGesture: false, out string url6, out openInBackground) && url6 == "https://example.org/background" && openInBackground && BrowserPopupHandler.TryResolveTabNavigation("https://example.org/foreground", WindowOpenDisposition.NewForegroundTab, userGesture: false, out string url7, out bool openInBackground2) && url7 == "https://example.org/foreground" && !openInBackground2 && !BrowserPopupHandler.TryResolveTabTarget("https://example.org/script", WindowOpenDisposition.NewPopup, userGesture: false, out url), "popup module contract routes a user-click HTTP(S) target to an in-app tab");
			Require(!BrowserPopupHandler.TryResolveUserPopup("https://example.org/automatic", userGesture: false, out url) && !BrowserPopupHandler.TryResolveUserPopup("about:blank", userGesture: true, out url) && !BrowserPopupHandler.TryResolveUserPopup("javascript:alert(1)", userGesture: true, out url) && !BrowserPopupHandler.TryResolveUserPopup("file:///C:/private.txt", userGesture: true, out url) && !BrowserPopupHandler.TryResolveUserPopup("https://user:pass@example.org/", userGesture: true, out url), "popup module rejects automatic, blank, script, local-file, and credential-bearing targets");
			Require(BrowserTabIntentModule.TryReload(out string status) && BrowserTabIntentModule.LoadedVersion == "1.0.0" && BrowserTabIntentModule.LoadedHash == "774b58ca0ba9476019843ea9cb948e85bce2f658d9525ecc8517cbd533199dec" && BrowserTabIntentModule.CreateScript().Contains("window.__3fBrowserTabIntent", StringComparison.Ordinal) && BrowserTabIntentModule.CreateScript().Contains("__3f_background_tab_", StringComparison.Ordinal) && status.StartsWith("loaded 1.0.0", StringComparison.Ordinal), "middle-click page module requires the versioned, hash-verified candidate and matching popup bridge contract");
			WebtoonUsageTracker webtoonUsageTracker = new WebtoonUsageTracker();
			Require(ViewingTimeFormatter.FormatUsage(0L) == "0초" && ViewingTimeFormatter.FormatUsage(30400L) == "30초" && ViewingTimeFormatter.FormatUsage(60000L) == "1분" && ViewingTimeFormatter.FormatUsage(3661000L) == "1시간 1분" && ViewingTimeFormatter.FormatUsage(-1L) == "0초" && ViewingTimeFormatter.FormatLimit(600000L) == "0시간 10분", "viewing-time UI keeps sub-minute YouTube/webtoon usage visible and clamps invalid negative values");
			string text23 = Path.Combine(text, "webtoon-sync");
			long[][] intervals = new long[1][] { new long[2] { 1700000000000L, 1700000000030L } };
			StaticHttpMessageHandler staticHttpMessageHandler = new StaticHttpMessageHandler(HttpStatusCode.OK, JsonSerializer.Serialize(new
			{
				ok = true,
				shared = true,
				accountProofRecorded = true,
				intervals = intervals
			}));
			using (WebtoonBudgetSyncClient webtoonBudgetSyncClient = new WebtoonBudgetSyncClient(text23, staticHttpMessageHandler))
			{
				webtoonBudgetSyncClient.AddVerifiedInterval(1700000000000L, 1700000000030L);
				Require(webtoonBudgetSyncClient.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && webtoonBudgetSyncClient.LastSyncStatus == "intervals-acknowledged" && webtoonBudgetSyncClient.TodayUsageMs(DateTimeOffset.FromUnixTimeMilliseconds(1700000000100L)) == 30, "webtoon interval sync accepts exact account readback and clears only acknowledged outbox rows");
			}
			using (JsonDocument jsonDocument3 = JsonDocument.Parse(staticHttpMessageHandler.CapturedBody ?? "{}"))
			{
				Require(staticHttpMessageHandler.CapturedMethod == HttpMethod.Post && staticHttpMessageHandler.CapturedPathAndQuery == "/webtoon/budget/sync?browser=3f" && (from property in jsonDocument3.RootElement.EnumerateObject()
					select property.Name).SequenceEqual(new _003C_003Ez__ReadOnlySingleElementList<string>("intervals")) && !staticHttpMessageHandler.CapturedBody.Contains("url", StringComparison.OrdinalIgnoreCase) && !staticHttpMessageHandler.CapturedBody.Contains("title", StringComparison.OrdinalIgnoreCase), "webtoon account payload contains only epoch intervals and no URL or title metadata");
			}
			string path7 = Path.Combine(text23, "FocusFense", "webtoon-budget-outbox-v1.json");
			Require(File.Exists(path7) && JsonDocument.Parse(File.ReadAllText(path7)).RootElement.GetProperty("intervals").GetArrayLength() == 0, "webtoon acknowledged outbox is durably empty after verified readback");
			string dataRoot8 = Path.Combine(text, "webtoon-account-read");
			long[][] intervals2 = new long[1][] { new long[2] { 1700000000000L, 1700000000030L } };
			StaticHttpMessageHandler staticHttpMessageHandler2 = new StaticHttpMessageHandler(HttpStatusCode.OK, JsonSerializer.Serialize(new
			{
				ok = true,
				shared = true,
				readOnly = true,
				accountProofRecorded = false,
				intervals = intervals2
			}));
			using (WebtoonBudgetSyncClient webtoonBudgetSyncClient2 = new WebtoonBudgetSyncClient(dataRoot8, staticHttpMessageHandler2))
			{
				Require(webtoonBudgetSyncClient2.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && webtoonBudgetSyncClient2.LastSyncStatus == "account-readback" && webtoonBudgetSyncClient2.TodayUsageMs(DateTimeOffset.FromUnixTimeMilliseconds(1700000000100L)) == 30, "empty webtoon outbox performs read-only shared-account interval readback");
			}
			Require(staticHttpMessageHandler2.CapturedMethod == HttpMethod.Get && staticHttpMessageHandler2.CapturedPathAndQuery == "/webtoon/budget/sync?browser=3f" && staticHttpMessageHandler2.CapturedClientHeader == "3f-budget-sync-v1" && staticHttpMessageHandler2.CapturedBody == null, "webtoon account readback uses the native client header and sends no payload");
			string text24 = Path.Combine(text, "webtoon-partial-sync");
			using (WebtoonBudgetSyncClient webtoonBudgetSyncClient3 = new WebtoonBudgetSyncClient(text24, new StaticHttpMessageHandler(HttpStatusCode.OK, JsonSerializer.Serialize(new
			{
				ok = true,
				shared = true,
				accountProofRecorded = true,
				intervals = Array.Empty<long[]>()
			}))))
			{
				webtoonBudgetSyncClient3.AddVerifiedInterval(1700000000000L, 1700000000030L);
				Require(!webtoonBudgetSyncClient3.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && webtoonBudgetSyncClient3.LastSyncStatus == "interval-readback-unconfirmed", "webtoon sync fails closed when successful HTTP response omits the submitted interval");
			}
			value = JsonDocument.Parse(File.ReadAllText(Path.Combine(text24, "FocusFense", "webtoon-budget-outbox-v1.json"))).RootElement.GetProperty("intervals");
			Require(value.GetArrayLength() == 1, "webtoon interval remains durably queued after incomplete readback");
			using (WebtoonBudgetSyncClient webtoonBudgetSyncClient4 = new WebtoonBudgetSyncClient(Path.Combine(text, "webtoon-missing-proof"), new StaticHttpMessageHandler(HttpStatusCode.OK, JsonSerializer.Serialize(new
			{
				ok = true,
				shared = true,
				intervals = intervals
			}))))
			{
				webtoonBudgetSyncClient4.AddVerifiedInterval(1700000000000L, 1700000000030L);
				Require(!webtoonBudgetSyncClient4.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && webtoonBudgetSyncClient4.LastSyncStatus == "account-proof-unconfirmed", "webtoon sync will not acknowledge intervals without FF account readback proof");
			}
			(string, HttpStatusCode, string, string)[] array3 = new(string, HttpStatusCode, string, string)[2]
			{
				("http", HttpStatusCode.ServiceUnavailable, "{}", "http-503"),
				("malformed", HttpStatusCode.OK, "not-json", "invalid-response")
			};
			for (int j = 0; j < array3.Length; j++)
			{
				(string, HttpStatusCode, string, string) tuple2 = array3[j];
				string text25 = Path.Combine(text, "webtoon-" + tuple2.Item1);
				using WebtoonBudgetSyncClient webtoonBudgetSyncClient5 = new WebtoonBudgetSyncClient(text25, new StaticHttpMessageHandler(tuple2.Item2, tuple2.Item3));
				webtoonBudgetSyncClient5.AddVerifiedInterval(1700000000000L, 1700000000030L);
				Require(!webtoonBudgetSyncClient5.TrySyncAsync(17361, DateTimeOffset.UtcNow).GetAwaiter().GetResult() && webtoonBudgetSyncClient5.LastSyncStatus == tuple2.Item4, $"webtoon sync reports {tuple2.Item4} for isolated {tuple2.Item1} response");
				value = JsonDocument.Parse(File.ReadAllText(Path.Combine(text25, "FocusFense", "webtoon-budget-outbox-v1.json"))).RootElement;
				value = value.GetProperty("intervals");
				Require(value.GetArrayLength() == 1, "webtoon outbox survives " + tuple2.Item1 + " response without loss");
			}
			string text26 = Path.Combine(text, "webtoon-cancelled-sync");
			using (WebtoonBudgetSyncClient webtoonBudgetSyncClient6 = new WebtoonBudgetSyncClient(text26, new StaticHttpMessageHandler(HttpStatusCode.OK, "{}")))
			{
				using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();
				webtoonBudgetSyncClient6.AddVerifiedInterval(1700000000000L, 1700000000030L);
				cancellationTokenSource.Cancel();
				Require(!webtoonBudgetSyncClient6.TrySyncAsync(17361, DateTimeOffset.UtcNow, cancellationTokenSource.Token).GetAwaiter().GetResult() && webtoonBudgetSyncClient6.LastSyncStatus == "timeout", "webtoon sync cancellation is bounded and leaves a retryable status");
				value = JsonDocument.Parse(File.ReadAllText(Path.Combine(text26, "FocusFense", "webtoon-budget-outbox-v1.json"))).RootElement;
				value = value.GetProperty("intervals");
				Require(value.GetArrayLength() == 1, "webtoon pending interval survives cancellation without loss");
			}
			Require(WebtoonUsageTracker.IsSupported(new Uri("https://comic.naver.com/webtoon")) && WebtoonUsageTracker.IsSupported(new Uri("https://webtoon.kakao.com/content")) && WebtoonUsageTracker.IsSupported(new Uri("https://series.naver.com/comic/detail.series?productNo=1")) && WebtoonUsageTracker.IsSupported(new Uri("https://www.lezhin.com/ko/comic/example")) && WebtoonUsageTracker.IsSupported(new Uri("https://www.lezhin.com/ko/bookshome")) && WebtoonUsageTracker.IsSupported(new Uri("https://www.bomtoon.com/comic/episode")) && WebtoonUsageTracker.IsSupported(new Uri("https://toptoon.com/comic/episode")) && WebtoonUsageTracker.IsSupported(new Uri("https://toomics.kr/")) && WebtoonUsageTracker.IsSupported(new Uri("https://global.toomics.com/kr/webtoon/episode")) && WebtoonUsageTracker.IsSupported(new Uri("https://ridibooks.com/webtoon/series")) && !WebtoonUsageTracker.IsSupported(new Uri("http://comic.naver.com/webtoon")) && !WebtoonUsageTracker.IsSupported(new Uri("https://comic.naver.com.example.org/webtoon")) && !WebtoonUsageTracker.IsSupported(new Uri("https://series.naver.com/novel/detail.series?productNo=1")) && !WebtoonUsageTracker.IsSupported(new Uri("https://www.lezhin.com/ko/novel/example")) && !WebtoonUsageTracker.IsSupported(new Uri("https://notbomtoon.com/comic/episode")) && !WebtoonUsageTracker.IsSupported(new Uri("https://ridibooks.com/webtoonish/novel")) && !WebtoonUsageTracker.IsSupported(new Uri("https://ridibooks.com/novel/series")), "webtoon metering matches FF HTTPS site/path allowlist and rejects lookalike hosts, HTTP, and novels");
			if (!webtoonUsageTracker.Observe(active: false, 10000L).HasValue && !webtoonUsageTracker.Observe(active: true, 15000L).HasValue)
			{
				(long, long)? tuple3 = webtoonUsageTracker.Observe(active: true, 20000L);
				bool hasValue = tuple3.HasValue;
				if (hasValue)
				{
					if (hasValue)
					{
						(long, long) valueOrDefault2 = tuple3.GetValueOrDefault();
						if (valueOrDefault2.Item1 != 15000 || valueOrDefault2.Item2 != 20000)
						{
							goto IL_13c0;
						}
					}
					if (!webtoonUsageTracker.Observe(active: true, 40001L).HasValue)
					{
						condition3 = ((!webtoonUsageTracker.Observe(active: true, 45001L).HasValue) ? 1 : 0);
						goto IL_13c1;
					}
				}
			}
			goto IL_13c0;
		}
		finally
		{
			try
			{
				Directory.Delete(text, recursive: true);
			}
			catch (Exception ex7) when (((ex7 is IOException || ex7 is UnauthorizedAccessException) ? 1 : 0) != 0)
			{
			}
		}
		static void Require(bool condition, string scenario)
		{
			QaLog($"deep assertion result={condition} scenario={scenario}");
			if (!condition)
			{
				throw new InvalidDataException("Deep QA failed: " + scenario);
			}
		}
	}

	private static void RunWildcardBlockChecks(bool includeUiDialogs = false, string? tempProfileRoot = null)
	{
		static void Assert(bool condition, string message)
		{
			QaLog($"wildcard assertion result={condition} scenario={message}");
			if (!condition)
			{
				throw new InvalidDataException("Wildcard block QA failed: " + message);
			}
		}

		Assert(!WildcardBlockRule.TryCreate("yandong", matchTitle: false, matchUrl: false, out _, out string? noOptErr)
			&& !string.IsNullOrWhiteSpace(noOptErr),
			"wildcard block rejects selecting zero checkboxes");
		Assert(!WildcardBlockRule.TryCreate("", true, true, out _, out _)
			&& !WildcardBlockRule.TryCreate("a", true, true, out _, out _)
			&& !WildcardBlockRule.TryCreate("*a*", true, true, out _, out _),
			"wildcard block rejects empty or single-character patterns");

		Assert(WildcardBlockRule.TryCreate("*YanDong*", true, true, out WildcardBlockRule? bothRule, out _)
			&& bothRule != null
			&& bothRule.Pattern == "yandong"
			&& bothRule.ToKeywordValue() == "wc:both:yandong",
			"wildcard both-options rule strips outer wildcards and encodes wc:both:");
		Assert(WildcardBlockRule.TryCreate("yan*dong", true, false, out WildcardBlockRule? titleRule, out _)
			&& titleRule != null
			&& titleRule.MatchTitle
			&& !titleRule.MatchUrl
			&& titleRule.ToKeywordValue() == "wc:title:yan*dong",
			"wildcard title-only rule encodes wc:title:");
		Assert(WildcardBlockRule.TryCreate("yandong123", false, true, out WildcardBlockRule? urlRule, out _)
			&& urlRule != null
			&& !urlRule.MatchTitle
			&& urlRule.MatchUrl
			&& urlRule.ToKeywordValue() == "wc:url:yandong123",
			"wildcard url-only rule encodes wc:url:");

		Assert(WildcardBlockRule.TryParseKeyword("WC:TITLE:yandong", out WildcardBlockRule? parsedTitle)
			&& parsedTitle != null && parsedTitle.MatchTitle && !parsedTitle.MatchUrl && parsedTitle.Pattern == "yandong"
			&& !WildcardBlockRule.TryParseKeyword("plainkeyword", out _),
			"wildcard keyword parser round-trips wc: prefixes only");
		Assert(WildcardBlockRule.SuggestPatternFromUrl("https://www.yandong123.com/watch?v=1") == "yandong123"
			&& WildcardBlockRule.SuggestPatternFromUrl("https://sub.yandong.co.kr/path") == "yandong",
			"wildcard URL suggestion extracts primary host label");

		Assert(titleRule.MatchesTitle("테스트 YanDong 검색 결과")
			&& !titleRule.MatchesUrl("https://yandong.com/page"),
			"title-only rule matches title and does not match URL");
		Assert(urlRule.MatchesUrl("https://sub.yandong123.com/video")
			&& urlRule.MatchesUrl("https://example.com/?q=%79%61%6e%64%6f%6e%67%31%32%33")
			&& !urlRule.MatchesTitle("yandong123 제목"),
			"url-only rule matches raw or percent-encoded URLs and does not match title");

		string snapshotJson = JsonSerializer.Serialize(new
		{
			ok = true,
			data = new
			{
				blockedDomains = Array.Empty<string>(),
				keywords = new[] { "normalterm", "wc:title:secretword", "wc:url:badsite", "wc:both:yandong" },
				blockedYoutubeVideoIds = Array.Empty<string>(),
				blockedYoutubeHandles = Array.Empty<string>(),
				blockedYoutubeChannelIds = Array.Empty<string>(),
				protectionEnabled = true,
				forceSafeSearch = false,
				hideSerp = false,
				hideYoutubeResults = false,
				hideYtHomeFeed = false,
				updatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
				rulesRevision = new string('a', 64),
				port = 17361
			}
		});
		using FocusFenseRuleAdapter adapter = new FocusFenseRuleAdapter(
			autoRefresh: false,
			snapshotReader: _ => Task.FromResult(snapshotJson),
			acknowledgeReceipt: false);
		adapter.RefreshNowAsync().GetAwaiter().GetResult();

		Assert(adapter.WildcardRules.Count == 3, "adapter parses all three wildcard rules cleanly");
		Assert(adapter.IsBlocked(new Uri("https://example.com/badsite/page"))
			&& adapter.IsBlocked(new Uri("https://example.com/yandong/page"))
			&& !adapter.IsBlocked(new Uri("https://example.com/secretword/page")),
			"adapter blocks MatchUrl wildcard patterns without blocking title-only patterns");
		Assert(adapter.IsHistoryHidden("숨겨질 secretword 제목", "https://clean.example/1")
			&& adapter.IsHistoryHidden("깨끗한 제목", "https://badsite.example/1")
			&& !adapter.IsHistoryHidden("깨끗한 제목", "https://clean.example/secretword"),
			"adapter enforces MatchTitle and MatchUrl history hiding isolation");

		string? filterScript = adapter.CreateResultFilterScript(new Uri("https://www.google.com/search?q=test"));
		Assert(!string.IsNullOrEmpty(filterScript)
			&& filterScript.Contains("wildcardRules", StringComparison.Ordinal)
			&& filterScript.Contains("yandong", StringComparison.Ordinal)
			&& filterScript.Contains("wildcardTitleRules", StringComparison.Ordinal)
			&& filterScript.Contains("wildcardUrlHits", StringComparison.Ordinal),
			"adapter emits wildcardRules payload into result-filter script");

		(bool okTrue, string _) = FocusFenseWildcardBlockClient.ParseCliResult(0, "{\"ok\":true}", "");
		(bool okFail, string errMsg) = FocusFenseWildcardBlockClient.ParseCliResult(2, "{\"ok\":false,\"error\":\"denied\"}", "");
		Assert(okTrue && !okFail && errMsg.Contains("denied", StringComparison.Ordinal),
			"wildcard CLI result parser distinguishes success and error JSON");

		if (includeUiDialogs)
		{
			Assert(FocusFenseResultFilter.TryReload(out string _)
				&& FocusFenseResultFilter.LoadedVersion == "1.1.5"
				&& FocusFenseResultFilter.LoadedHash == "102e82d89ebff1d19a2879b2f8901d4e0629d247c0e47f94dce12a1ecbb32f70",
				"result-filter page module v1.1.5 loads and hash matches");

			using WildcardBlockDialog dialog = new WildcardBlockDialog("https://www.yandong123.com/watch?v=1", null, adapter.WildcardRules);
			Assert(dialog.PatternTextForQa == "yandong123"
				&& dialog.MatchTitleCheckedForQa
				&& dialog.MatchUrlCheckedForQa
				&& dialog.ConfirmEnabledForQa
				&& dialog.ActiveRuleCountForQa == 3,
				"wildcard dialog seeds host pattern and lists active rules");
			dialog.MatchTitleCheckedForQa = false;
			dialog.MatchUrlCheckedForQa = false;
			Assert(!dialog.ConfirmEnabledForQa, "wildcard dialog disables Confirm when zero checkboxes checked");
			dialog.MatchTitleCheckedForQa = true;
			Assert(dialog.ConfirmEnabledForQa, "wildcard dialog enables Confirm with Title-only checkbox");
			dialog.MatchTitleCheckedForQa = false;
			dialog.MatchUrlCheckedForQa = true;
			Assert(dialog.ConfirmEnabledForQa, "wildcard dialog enables Confirm with URL-only checkbox");

			if (!string.IsNullOrWhiteSpace(tempProfileRoot))
			{
				BrowserLibraryStore filteredStore = new BrowserLibraryStore(tempProfileRoot);
				filteredStore.RecordVisit("공개 페이지", "https://safe.example/page");
				filteredStore.RecordVisit("숨겨진 secretword 제목", "https://other.example/ok");
				filteredStore.RecordVisit("일반 제목", "https://badsite.example/video");
				using BrowserLibraryDialog historyDialog = new BrowserLibraryDialog(
					filteredStore,
					history: true,
					currentTitle: null,
					currentUrl: null,
					navigate: _ => { },
					historyFilter: entry => !adapter.IsHistoryHidden(entry.Title, entry.Url));
				Assert(historyDialog.ListedItemCountForQa == 1,
					"history dialog hides entries matching MatchTitle or MatchUrl wildcard rules");
				filteredStore.ClearHistory();
			}
		}
	}

	internal static IPermissionPromptCallback CreatePermissionCallback(out PermissionPromptCallbackProbe probe)
	{
		IPermissionPromptCallback permissionPromptCallback = DispatchProxy.Create<IPermissionPromptCallback, PermissionPromptCallbackProbe>();
		probe = (PermissionPromptCallbackProbe)permissionPromptCallback;
		return permissionPromptCallback;
	}

	internal static IMediaAccessCallback CreateMediaCallback(out MediaAccessCallbackProbe probe)
	{
		IMediaAccessCallback mediaAccessCallback = DispatchProxy.Create<IMediaAccessCallback, MediaAccessCallbackProbe>();
		probe = (MediaAccessCallbackProbe)mediaAccessCallback;
		return mediaAccessCallback;
	}

	private static bool IsQa(string[] args)
	{
		return args.Any((string value) => value.StartsWith("--qa-", StringComparison.OrdinalIgnoreCase));
	}

	private static async Task<bool> RunCookieSessionProbeAsync(bool seed)
	{
		ICookieManager manager = Cef.GetGlobalRequestContext().GetCookieManager(null);
		if (seed)
		{
			TaskCompletionSource<bool> taskCompletionSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			CefSharp.Cookie cookie2 = new CefSharp.Cookie
			{
				Name = "3f_qa_session",
				Value = "v1",
				Path = "/",
				HttpOnly = true,
				Secure = false
			};
			if (!manager.SetCookie("http://3f-cookie-probe.invalid/", cookie2, new SetCookieCompletion(taskCompletionSource)))
			{
				return false;
			}
			if (!(await taskCompletionSource.Task.WaitAsync(TimeSpan.FromSeconds(5.0))))
			{
				return false;
			}
			TaskCompletionSource<bool> taskCompletionSource2 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			if (!manager.FlushStore(new StoreFlushCompletion(taskCompletionSource2)))
			{
				return false;
			}
			return await taskCompletionSource2.Task.WaitAsync(TimeSpan.FromSeconds(5.0));
		}
		TaskCookieVisitor taskCookieVisitor = new TaskCookieVisitor();
		if (!manager.VisitUrlCookies("http://3f-cookie-probe.invalid/", includeHttpOnly: true, taskCookieVisitor))
		{
			return false;
		}
		return (await taskCookieVisitor.Task.WaitAsync(TimeSpan.FromSeconds(5.0))).Any((CefSharp.Cookie cookie) => cookie.Name == "3f_qa_session" && cookie.Value == "v1" && cookie.HttpOnly && !cookie.Expires.HasValue);
	}

	internal static void QaLog(string message)
	{
		_3F.Browser.Modules.FocusFense.BrowserOpsLog.Write(message);
		if (_qaLogPath == null)
		{
			return;
		}
		try
		{
			File.AppendAllText(_qaLogPath, $"{DateTimeOffset.UtcNow:O} pid={Environment.ProcessId} {message}{Environment.NewLine}");
		}
		catch
		{
		}
	}

	[STAThread]
	private static int Main(string[] args)
	{
		try
		{
			YoutubeBudgetDiagnosticsEnabled = args.Contains<string>("--diagnose-youtube-budget", StringComparer.OrdinalIgnoreCase) || args.Contains<string>("--qa-youtube-account-sync-smoke", StringComparer.OrdinalIgnoreCase) || args.Contains<string>("--qa-youtube-lease-flow-smoke", StringComparer.OrdinalIgnoreCase);
			string text = ResolveDataRoot(args);
			bool num = args.Contains<string>("--qa-youtube-daily-limit", StringComparer.OrdinalIgnoreCase);
			if (num && (!IsQa(args) || !args.Contains<string>("--qa-ui-smoke", StringComparer.OrdinalIgnoreCase) || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase)))
			{
				throw new ArgumentException("--qa-youtube-daily-limit requires --qa-ui-smoke with a disposable --qa-profile-root.");
			}
			if (num)
			{
				string text2 = Path.Combine(text, "FocusFense");
				Directory.CreateDirectory(text2);
				File.WriteAllText(contents: JsonSerializer.Serialize(new
				{
					schemaVersion = 1,
					policySource = "focusfense-shared-policy",
					policy = new
					{
						hourlyEnabled = true,
						hourlyMinutes = 60,
						dailyEnabled = true,
						dailyMinutes = 1,
						offsetMinutes = (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes
					},
					intervals = Array.Empty<long[]>()
				}), path: Path.Combine(text2, "youtube-budget-state-v1.json"));
			}
			if (IsQa(args))
			{
				Directory.CreateDirectory(Path.Combine(text, "Logs"));
				_qaLogPath = Path.Combine(text, "Logs", "qa-startup.log");
				QaLog($"process entry exe={Environment.ProcessPath} args={string.Join(" ", args)} runtime={Environment.Version} windows={Environment.OSVersion}");
				AppDomain.CurrentDomain.UnhandledException += delegate(object _, UnhandledExceptionEventArgs e)
				{
					QaLog($"unhandled terminating={e.IsTerminating} exception={e.ExceptionObject}");
				};
				TaskScheduler.UnobservedTaskException += delegate(object? _, UnobservedTaskExceptionEventArgs e)
				{
					QaLog($"unobserved-task exception={e.Exception}");
				};
			}
			QaLog("CefSharp self-host dispatch begin");
			int num2 = SelfHost.Main(args);
			QaLog($"CefSharp self-host dispatch returned code={num2}");
			if (num2 >= 0)
			{
				QaLog("process recognized as CefSharp subprocess; returning dispatch code");
				return num2;
			}
			_3F.Browser.Modules.FocusFense.BrowserOpsLog.Initialize(text);
			if (IsQa(args) && args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase))
			{
				_3F.Browser.Modules.FocusFense.FocusFenseRuleStore.DirectoryOverride = Path.Combine(text, "FocusFense");
				_3F.Browser.Modules.FocusFense.FocusFenseRuleStore.SimulateOffline = args.Contains<string>("--qa-ff-offline", StringComparer.OrdinalIgnoreCase);
			}
			if (args.Contains<string>("--qa-seed-session", StringComparer.OrdinalIgnoreCase))
			{
				if (!IsQa(args) || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase))
				{
					throw new ArgumentException("--qa-seed-session requires an isolated --qa-profile-root.");
				}
				bool num3 = BrowserSessionStore.Save(text, new _003C_003Ez__ReadOnlyArray<string>(new string[3] { "https://example.com/3f-session-one", null, "https://www.google.com/search?q=3F+session+restore" }), 2);
				Console.WriteLine(num3 ? "Disposable browser session seed written." : "Disposable browser session seed rejected.");
				return (!num3) ? 72 : 0;
			}
			if (args.Contains<string>("--qa-seed-windows", StringComparer.OrdinalIgnoreCase))
			{
				if (!IsQa(args) || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase))
				{
					throw new ArgumentException("--qa-seed-windows requires an isolated --qa-profile-root.");
				}
				BrowserWindowSessionStore.Window window = new BrowserWindowSessionStore.Window(Guid.NewGuid().ToString("N"), new BrowserSessionStore.Snapshot(new string[2] { "https://example.com/window-one", null }, 1));
				BrowserWindowSessionStore.Window window2 = new BrowserWindowSessionStore.Window(Guid.NewGuid().ToString("N"), new BrowserSessionStore.Snapshot(new string[2] { "https://www.google.com/search?q=window+two", "https://example.org/active" }, 1));
				bool num4 = BrowserWindowSessionStore.Save(text, new _003C_003Ez__ReadOnlyArray<BrowserWindowSessionStore.Window>(new BrowserWindowSessionStore.Window[2] { window, window2 }), window2.Id);
				Console.WriteLine(num4 ? "Disposable multi-window session seed written." : "Disposable multi-window session seed rejected.");
				return (!num4) ? 72 : 0;
			}
			if (args.Contains<string>("--qa-webapp-lockdown-smoke", StringComparer.OrdinalIgnoreCase))
			{
				WebAppSpec ytMusic = WebAppInstaller.CreateSpec("https://music.youtube.com/", "YouTube Music");
				bool ok =
					ytMusic.IsTopLevelNavigationAllowed("https://music.youtube.com/")
					&& ytMusic.IsTopLevelNavigationAllowed("https://music.youtube.com/watch?v=test")
					&& ytMusic.IsTopLevelNavigationAllowed("https://accounts.google.com/ServiceLogin")
					&& ytMusic.IsTopLevelNavigationAllowed("https://accounts.youtube.com/")
					&& !ytMusic.IsTopLevelNavigationAllowed("https://www.youtube.com/")
					&& !ytMusic.IsTopLevelNavigationAllowed("https://www.youtube.com/watch?v=aqz-KE-bpKQ")
					&& !ytMusic.IsTopLevelNavigationAllowed("https://m.youtube.com/")
					&& !ytMusic.IsTopLevelNavigationAllowed("https://youtu.be/aqz-KE-bpKQ")
					&& !ytMusic.IsTopLevelNavigationAllowed("https://studio.youtube.com/")
					&& !ytMusic.IsTopLevelNavigationAllowed("https://www.google.com/")
					&& !ytMusic.IsTopLevelNavigationAllowed("https://naver.com/")
					&& !ytMusic.IsTopLevelNavigationAllowed("chrome://settings")
					&& !ytMusic.IsTopLevelNavigationAllowed("devtools://devtools")
					&& !ytMusic.IsTopLevelNavigationAllowed("file:///C:/Windows/win.ini")
					&& !ytMusic.IsTopLevelNavigationAllowed("javascript:alert(1)")
					&& ExternalProtocolLauncher.IsExternalProtocol("microsoft-edge:https://www.youtube.com", out _)
					&& ytMusic.IsSubresourceAllowed("https://i.ytimg.com/vi/abc/hqdefault.jpg")
					&& ytMusic.IsSubresourceAllowed("https://rr1---sn.googlevideo.com/videoplayback")
					&& !ytMusic.IsSubresourceAllowed("https://www.youtube.com/embed/abc")
					&& !ytMusic.IsSubresourceAllowed("devtools://devtools/bundled/inspector.html")
					&& !ytMusic.IsSubresourceAllowed("chrome://settings");
				Console.WriteLine(ok ? "WEBAPP_LOCKDOWN_SMOKE=PASS" : "WEBAPP_LOCKDOWN_SMOKE=FAIL");
				return ok ? 0 : 91;
			}
			QaLog("application configuration begin");
			if (args.Contains<string>("--check-cef-init", StringComparer.OrdinalIgnoreCase))
			{
				CefSettings cefSettings = new CefSettings
				{
					CachePath = Path.Combine(text, "Profile", "Cache"),
					RootCachePath = Path.Combine(text, "Profile"),
					PersistSessionCookies = true,
					BrowserSubprocessPath = Environment.ProcessPath,
					LogFile = Path.Combine(text, "Logs", "cef-init.log"),
					LogSeverity = LogSeverity.Warning
				};
				cefSettings.CefCommandLineArgs["disable-extensions"] = "1";
				cefSettings.CefCommandLineArgs["disable-features"] = "MediaRouter,ExtensionsMenuAccessControl,ExtensionsToolbarMenu";
				Directory.CreateDirectory(Path.GetDirectoryName(cefSettings.LogFile));
				QaLog("CEF init probe begin subprocess=" + cefSettings.BrowserSubprocessPath + " cache=" + cefSettings.CachePath);
				CefInitProbeProcessHandler cefInitProbeProcessHandler = new CefInitProbeProcessHandler();
				try
				{
					Cef.EnableWaitForBrowsersToClose();
					if (!Cef.Initialize(cefSettings, performDependencyCheck: true, cefInitProbeProcessHandler))
					{
						return 51;
					}
					QaLog("CEF init probe returned true; awaiting browser-process context initialization");
					if (!cefInitProbeProcessHandler.ContextInitialized.WaitAsync(TimeSpan.FromSeconds(15.0)).GetAwaiter().GetResult())
					{
						QaLog("CEF init probe context initialization returned false");
						return 53;
					}
					QaLog("CEF init probe browser-process context initialized");
					QaLog("CEF init probe returned true; shutdown begin");
					Cef.WaitForBrowsersToClose();
					Cef.Shutdown();
					QaLog("CEF init probe passed and shut down");
					Console.WriteLine("CEF isolated initialization and shutdown passed.");
					return 0;
				}
				catch (Exception ex)
				{
					QaLog($"CEF init probe failed type={ex.GetType().FullName} hresult=0x{ex.HResult:X8} message={ex.Message}{Environment.NewLine}{ex}");
					Console.Error.WriteLine($"CEF isolated initialization failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
					return 52;
				}
				finally
				{
					((IDisposable)cefInitProbeProcessHandler).Dispose();
				}
			}
			if (args.Contains<string>("--check-focusfense-budget-readonly", StringComparer.OrdinalIgnoreCase))
			{
				string text3 = Path.Combine(Path.GetTempPath(), "3f-focusfense-budget-read-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(text3);
				try
				{
					using FocusFenseRuleAdapter focusFenseRuleAdapter = new FocusFenseRuleAdapter(autoRefresh: false, null, null, acknowledgeReceipt: false);
					focusFenseRuleAdapter.RefreshNowAsync().GetAwaiter().GetResult();
					bool flag = !focusFenseRuleAdapter.HasSnapshot;
					if (!flag)
					{
						int localApiPort = focusFenseRuleAdapter.LocalApiPort;
						bool flag2 = ((localApiPort < 17361 || localApiPort > 17372) ? true : false);
						flag = flag2;
					}
					if (flag)
					{
						Console.Error.WriteLine("FocusFense budget snapshot check failed: current rules endpoint unavailable.");
						return 16;
					}
					using YoutubeBudgetSyncClient youtubeBudgetSyncClient = new YoutubeBudgetSyncClient(text3);
					flag = !youtubeBudgetSyncClient.TrySyncAsync(focusFenseRuleAdapter.LocalApiPort, DateTimeOffset.UtcNow).GetAwaiter().GetResult() || youtubeBudgetSyncClient.PendingCount != 0;
					if (!flag)
					{
						string lastSyncStatus = youtubeBudgetSyncClient.LastSyncStatus;
						bool flag2 = ((lastSyncStatus == "policy-readback" || lastSyncStatus == "shared-usage-readback-policy-default") ? true : false);
						flag = !flag2;
					}
					if (flag)
					{
						Console.Error.WriteLine("FocusFense budget snapshot check failed: " + youtubeBudgetSyncClient.LastSyncStatus + ".");
						return 17;
					}
					using WebtoonBudgetSyncClient webtoonBudgetSyncClient = new WebtoonBudgetSyncClient(text3);
					if (!webtoonBudgetSyncClient.TrySyncAsync(focusFenseRuleAdapter.LocalApiPort, DateTimeOffset.UtcNow).GetAwaiter().GetResult() || webtoonBudgetSyncClient.LastSyncStatus != "account-readback")
					{
						Console.Error.WriteLine("FocusFense webtoon snapshot check failed: " + webtoonBudgetSyncClient.LastSyncStatus + ".");
						return 19;
					}
					Console.WriteLine($"FocusFense budget snapshots OK; youtube={youtubeBudgetSyncClient.LastSyncStatus}; webtoon={webtoonBudgetSyncClient.LastSyncStatus}; readOnly=true; accountProof=false; policySource={youtubeBudgetSyncClient.PolicySource}; intervals=redacted.");
					return 0;
				}
				catch (Exception ex2)
				{
					Console.Error.WriteLine("FocusFense budget snapshot check failed: " + ex2.GetType().Name + ".");
					return 18;
				}
				finally
				{
					try
					{
						if (Directory.Exists(text3))
						{
							Directory.Delete(text3, recursive: true);
						}
					}
					catch (Exception ex3) when (((ex3 is IOException || ex3 is UnauthorizedAccessException) ? 1 : 0) != 0)
					{
					}
				}
			}
			bool flag3 = args.Contains<string>("--check-focusfense-readonly", StringComparer.OrdinalIgnoreCase);
			if (flag3 || args.Contains<string>("--check-focusfense", StringComparer.OrdinalIgnoreCase))
			{
				QaLog("FocusFense snapshot check begin");
				using FocusFenseRuleAdapter focusFenseRuleAdapter2 = new FocusFenseRuleAdapter(autoRefresh: false, null, null, !flag3);
				focusFenseRuleAdapter2.RefreshNowAsync().GetAwaiter().GetResult();
				if (!focusFenseRuleAdapter2.HasSnapshot)
				{
					QaLog("FocusFense snapshot check failed: " + focusFenseRuleAdapter2.Status);
					Console.Error.WriteLine("FocusFense snapshot check failed: " + focusFenseRuleAdapter2.Status);
					return 4;
				}
				Uri uri = new Uri("https://www.google.com/search?q=3F+browser+policy");
				Uri uri2 = new Uri("https://www.google.com/search?tbm=isch&q=3F+browser+policy");
				Uri replacement;
				bool flag4 = focusFenseRuleAdapter2.TryApplySearchPolicy(uri, out replacement);
				bool flag5 = flag4 && (object)replacement == null;
				bool flag6 = focusFenseRuleAdapter2.IsBlocked(new Uri("https://www.google.com/"));
				bool flag7 = focusFenseRuleAdapter2.IsSuppressedResultsPage(new Uri("https://www.youtube.com/results?search_query=3F"));
				bool flag8 = focusFenseRuleAdapter2.IsSuppressedResultsPage(new Uri("https://www.youtube.com/"));
				bool flag9 = focusFenseRuleAdapter2.IsBlocked(new Uri("https://www.youtube.com/"));
				bool flag10 = focusFenseRuleAdapter2.IsBlocked(new Uri("https://www.youtube.com/watch?v=3FQASyntheticProbe"));
				bool flag11 = focusFenseRuleAdapter2.HasMatchingDomainRuleProbe();
				bool flag12 = focusFenseRuleAdapter2.HasMatchingYoutubeRuleProbe();
				if (focusFenseRuleAdapter2.ForceSafeSearch && (flag4 || (object)replacement == null || HttpUtility.ParseQueryString(replacement.Query)["safe"] != "active"))
				{
					return 5;
				}
				if (focusFenseRuleAdapter2.HideSerp && flag5)
				{
					return 6;
				}
				if (focusFenseRuleAdapter2.HideYoutubeResults && flag7)
				{
					return 7;
				}
				if (focusFenseRuleAdapter2.HideYoutubeHomeFeed && flag8)
				{
					return 8;
				}
				if (focusFenseRuleAdapter2.HideSerp && focusFenseRuleAdapter2.CreateResultFilterScript(uri) == null)
				{
					return 9;
				}
				if (focusFenseRuleAdapter2.CreateResultFilterScript(uri2) == null && (focusFenseRuleAdapter2.RulesRevision.Length > 0 || focusFenseRuleAdapter2.HideSerp))
				{
					return 20;
				}
				if (focusFenseRuleAdapter2.HideYoutubeResults && focusFenseRuleAdapter2.CreateResultFilterScript(new Uri("https://www.youtube.com/results?search_query=3F")) == null)
				{
					return 10;
				}
				if (focusFenseRuleAdapter2.HideYoutubeHomeFeed && focusFenseRuleAdapter2.CreateResultFilterScript(new Uri("https://www.youtube.com/")) == null)
				{
					return 11;
				}
				if (!flag11 || !flag12)
				{
					return 12;
				}
				Uri uri3 = new Uri("https://www.youtube.com/results?search_query=3F");
				bool flag13 = focusFenseRuleAdapter2.YoutubeBlockCount > 0 || focusFenseRuleAdapter2.HideYoutubeResults || focusFenseRuleAdapter2.HideYoutubeHomeFeed;
				if (focusFenseRuleAdapter2.CreateResultFilterScript(uri, searchResultScanningEnabled: false) != null)
				{
					return 13;
				}
				if (flag13 && focusFenseRuleAdapter2.CreateResultFilterScript(uri3, searchResultScanningEnabled: true, youtubeFeedScanningEnabled: false) != null)
				{
					return 14;
				}
				if (flag13 && focusFenseRuleAdapter2.CreateResultFilterScript(uri3, searchResultScanningEnabled: false) == null)
				{
					return 15;
				}
				string value2 = $"search={(flag7 ? "hidden" : "selective-filter")},home-feed={(flag8 ? "hidden" : "selective-filter")},home-domain={(flag9 ? "blocked" : "allowed")},video-probe={(flag10 ? "blocked" : "allowed")}";
				string value3 = "google-home=" + (flag6 ? "blocked" : "allowed") + ",google-results=" + (flag5 ? "hidden" : (focusFenseRuleAdapter2.ForceSafeSearch ? "safe-search+selective-filter" : "selective-filter"));
				QaLog($"FocusFense snapshot check passed; {focusFenseRuleAdapter2.Status}; youtubeRuleCount={focusFenseRuleAdapter2.YoutubeBlockCount}; {value3}; youtube={value2}; domainRuleProbe=blocked; youtubeRuleProbe=blocked; revision={focusFenseRuleAdapter2.RulesRevision.Substring(0, Math.Min(12, focusFenseRuleAdapter2.RulesRevision.Length))}");
				Console.WriteLine($"FocusFense snapshot OK; {focusFenseRuleAdapter2.Status}; youtubeRuleCount={focusFenseRuleAdapter2.YoutubeBlockCount}; {value3}; youtube={value2}; revision={focusFenseRuleAdapter2.RulesRevision.Substring(0, Math.Min(12, focusFenseRuleAdapter2.RulesRevision.Length))}");
				return 0;
			}
			ApplicationConfiguration.Initialize();
			QaLog("application configuration ready");
			if (args.Contains<string>("--check", StringComparer.OrdinalIgnoreCase))
			{
				string text4 = Path.Combine(Path.GetTempPath(), "3f-check-" + Guid.NewGuid().ToString("N"));
				try
				{
					FocusFenseDnrController.ValidatePackage(FocusFenseDnrController.ExtensionDirectory);
					BrowserAppearance @default = BrowserAppearance.Default;
					string text5 = NewTabPageTemplate.Render(new NewTabPageOptions("3F QA", @default.AccentHex, @default.FontFamily, null, ShowShortcuts: true, ShowWidgets: true));
					using BrowserDesignTokens browserDesignTokens = BrowserDesignTokens.Create();
					browserDesignTokens.Initialize(text4);
					BrowserAppearance browserAppearance = @default with
					{
						AccentHex = "#8060D0",
						SearchProvider = "bing"
					};
					browserDesignTokens.SaveAppearance(text4, browserAppearance);
					AppearanceSettingsStore.Save(text4, browserAppearance);
					BrowserAppearance browserAppearance2 = AppearanceSettingsStore.Load(text4);
					foreach (SearchProviderOption option in SearchProviderCatalog.Options)
					{
						AppearanceSettingsStore.Save(text4, browserAppearance with
						{
							SearchProvider = option.Id
						});
						BrowserAppearance browserAppearance3 = AppearanceSettingsStore.Load(text4);
						string text6 = NewTabPageTemplate.Render(new NewTabPageOptions("3F QA", browserAppearance3.AccentHex, browserAppearance3.FontFamily, null, ShowShortcuts: true, ShowWidgets: true, browserAppearance3.SearchProvider));
						if (browserAppearance3.SearchProvider != option.Id || !text6.Contains("action=\"" + option.FormAction + "\"", StringComparison.Ordinal))
						{
							return 15;
						}
					}
					AppearanceSettingsStore.Save(text4, browserAppearance);
					if (browserDesignTokens.Accent != ColorTranslator.FromHtml("#8060D0") || browserAppearance2.SearchProvider != "bing" || !text5.Contains("3F QA", StringComparison.Ordinal) || !text5.Contains("Set wallpaper", StringComparison.Ordinal))
					{
						return 3;
					}
					Uri? uri4 = FocusFenseRuleAdapter.CreateSafeSearchUri(new Uri("https://www.google.com/search?q=3F"), "google");
					Uri uri5 = FocusFenseRuleAdapter.CreateSafeSearchUri(new Uri("https://duckduckgo.com/?q=3F"), "duckduckgo");
					Uri uri6 = FocusFenseRuleAdapter.CreateSafeSearchUri(new Uri("https://www.bing.com/search?q=3F"), "bing");
					string text7 = NewTabPageTemplate.Render(new NewTabPageOptions("3F QA", browserAppearance2.AccentHex, browserAppearance2.FontFamily, null, ShowShortcuts: true, ShowWidgets: true, browserAppearance2.SearchProvider));
					if (HttpUtility.ParseQueryString(uri4?.Query ?? string.Empty)["safe"] != "active" || HttpUtility.ParseQueryString(uri5?.Query ?? string.Empty)["kp"] != "1" || uri6?.IdnHost != "strict.bing.com" || !text5.Contains("action=\"https://www.google.com/search\"", StringComparison.Ordinal) || !text7.Contains("action=\"https://www.bing.com/search\"", StringComparison.Ordinal) || (object)FocusFenseRuleAdapter.CreateSafeSearchUri(new Uri("https://search.example/search?q=3F"), "unsupported") != null)
					{
						return 11;
					}
					if (!AddressBarClickBehavior.ShouldSelectAll(leftButton: true, "https://example.com/") || AddressBarClickBehavior.ShouldSelectAll(leftButton: false, "https://example.com/") || !AddressBarClickBehavior.ShouldSelectAll(leftButton: true, "https://example.com/") || !AddressBarClickBehavior.ShouldSelectAllAfterMouseUp(leftButton: true, pendingSelection: true, 0, 20) || !AddressBarClickBehavior.ShouldSelectAllAfterMouseUp(leftButton: true, pendingSelection: true, 20, 20) || AddressBarClickBehavior.ShouldSelectAllAfterMouseUp(leftButton: false, pendingSelection: true, 0, 20))
					{
						return 16;
					}
					if (!SearchProviderCatalog.Resolve("google").CreateSearchUri("3F browser").StartsWith("https://www.google.com/search?q=3F%20browser", StringComparison.Ordinal) || !text5.Contains("method=\"get\" data-3f-search", StringComparison.Ordinal) || text5.Contains("3f-search:", StringComparison.OrdinalIgnoreCase) || !text7.Contains("method=\"get\" data-3f-search", StringComparison.Ordinal))
					{
						return 14;
					}
					if (MainForm.GetDisplayAddress("data:text/html;charset=utf-8,%3Chtml%3Estart%3C/html%3E") != string.Empty || MainForm.GetDisplayAddress("about:blank") != string.Empty || MainForm.GetDisplayAddress("https://www.google.com/search?q=3F") != "https://www.google.com/search?q=3F")
					{
						return 13;
					}
					if (FocusFenseRuleAdapter.NormalizeDomain("192.0.2.7") != "192.0.2.7" || !FocusFenseRuleAdapter.HostMatches("192.0.2.7", "192.0.2.7") || FocusFenseRuleAdapter.HostMatches("192.0.2.70", "192.0.2.7") || FocusFenseRuleAdapter.NormalizeDomain("2001:0db8:0000:0000:0000:0000:0000:0001") != "2001:db8::1" || !FocusFenseRuleAdapter.HostMatches("2001:db8::1", "2001:0db8::1") || FocusFenseRuleAdapter.NormalizeDomain("kyadong*.top") != "kyadong*.top" || !FocusFenseRuleAdapter.HostMatches("kyadong22.top", "kyadong*.top") || !FocusFenseRuleAdapter.HostMatches("www.kyadong123.top", "kyadong*.top") || FocusFenseRuleAdapter.HostMatches("evilkyadong22.top", "kyadong*.top") || FocusFenseRuleAdapter.HostMatches("kyadong22.top.example.org", "kyadong*.top"))
					{
						return 12;
					}
					BrowserLibraryStore browserLibraryStore = new BrowserLibraryStore(text4);
					browserLibraryStore.RecordVisit("3F QA", "https://example.com/path?q=1");
					browserLibraryStore.AddBookmark("3F QA", "https://example.com/path?q=1");
					if (browserLibraryStore.LoadHistory().Count != 1 || browserLibraryStore.LoadBookmarks().Count != 1)
					{
						return 9;
					}
					browserLibraryStore.RemoveHistory("https://example.com/path?q=1");
					browserLibraryStore.RemoveBookmark("https://example.com/path?q=1");
					if (browserLibraryStore.LoadHistory().Count != 0 || browserLibraryStore.LoadBookmarks().Count != 0)
					{
						return 10;
					}
					RunWildcardBlockChecks(includeUiDialogs: true, tempProfileRoot: text4);
					if (_3F.Browser.Modules.BrowserShell.CaptionDragPanel.NativeDragVersion() != 1u)
					{
						throw new InvalidOperationException("threef_drag_host.dll version check failed.");
					}
					if (_3F.Browser.Modules.BrowserShell.CaptionDragPanel.BeginCaptionDrag(IntPtr.Zero))
					{
						throw new InvalidOperationException("threef_begin_caption_drag(0) should return false.");
					}
					string ytPreviewScript = MainForm.BuildYoutubeMainObserverScript("qa-preview-check");
					string ytEmbedScript = MainForm.BuildYoutubeEmbedObserverScript("qa-embed-check");
					if (!ytPreviewScript.Contains("ytd-video-preview", StringComparison.Ordinal) || !ytPreviewScript.Contains("#inline-preview-player", StringComparison.Ordinal) || !ytPreviewScript.Contains("threefFocusFenseBudgetBlocked", StringComparison.Ordinal) || !ytEmbedScript.Contains("threefFocusFenseBudgetBlocked", StringComparison.Ordinal) || !MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://www.youtube.com/"), null) || MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://music.youtube.com/"), null) || !MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://blog.naver.com/post/1"), new Uri("https://www.youtube.com/embed/aqz-KE-bpKQ")) || !MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://band.us/band/1"), new Uri("https://www.youtube-nocookie.com/embed/aqz-KE-bpKQ")) || MainForm.IsYoutubePlaybackOriginAllowed(new Uri("https://blog.naver.com/post/1"), null))
					{
						throw new InvalidOperationException("YouTube preview/embed observer or origin check failed.");
					}
					Console.WriteLine("3F source check OK; appearance, new-tab render, safe-search rewrites, IP rule matching, wildcard blocking, and isolated history/bookmark persistence passed.");
					return 0;
				}
				finally
				{
					try
					{
						Directory.Delete(text4, recursive: true);
					}
					catch (IOException)
					{
					}
				}
			}
			if (args.Contains<string>("--check-deep", StringComparer.OrdinalIgnoreCase))
			{
				try
				{
					QaLog("deep before-call");
					RunDeepChecks();
					Console.WriteLine("3F deep isolated QA passed: settings validation, live theme apply/reject, library bounds/concurrency, extension integrity, and new-tab escaping.");
					return 0;
				}
				catch (Exception ex5)
				{
					QaLog($"deep isolated QA failed type={ex5.GetType().FullName} message={ex5.Message}{Environment.NewLine}{ex5}");
					Console.WriteLine("3F deep isolated QA failed: " + ex5.GetType().Name + ": " + ex5.Message);
					return 41;
				}
			}
			bool flag14 = args.Contains<string>("--qa-ui-smoke", StringComparer.OrdinalIgnoreCase);
			bool youtubeAccountSyncSmoke = args.Contains<string>("--qa-youtube-account-sync-smoke", StringComparer.OrdinalIgnoreCase);
			bool youtubeLeaseFlowSmoke = args.Contains<string>("--qa-youtube-lease-flow-smoke", StringComparer.OrdinalIgnoreCase);
			bool extensionStartupSmoke = args.Contains<string>("--qa-extension-startup-smoke", StringComparer.OrdinalIgnoreCase);
			bool youtubeMeterDisplaySmoke = args.Contains<string>("--qa-youtube-meter-display-smoke", StringComparer.OrdinalIgnoreCase);
			bool shortcutSmoke = args.Contains<string>("--qa-shortcut-smoke", StringComparer.OrdinalIgnoreCase);
			bool downloadSmoke = args.Contains<string>("--qa-download-smoke", StringComparer.OrdinalIgnoreCase);
			bool downloadCancelSmoke = args.Contains<string>("--qa-download-cancel-smoke", StringComparer.OrdinalIgnoreCase);
			bool downloadResumeSmoke = args.Contains<string>("--qa-download-resume-http-smoke", StringComparer.OrdinalIgnoreCase);
			bool externalDownloadResumeSmoke = args.Contains<string>("--qa-download-external-resume", StringComparer.OrdinalIgnoreCase);
			bool downloadInterruptSmoke = args.Contains<string>("--qa-download-interrupt-resume-smoke", StringComparer.OrdinalIgnoreCase);
			bool downloadManualInterruptedResumeSmoke = args.Contains<string>("--qa-download-manual-interrupted-resume", StringComparer.OrdinalIgnoreCase);
			if (externalDownloadResumeSmoke && (!downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke))
			{
				throw new ArgumentException("--qa-download-external-resume requires --qa-download-resume-http-smoke and cannot be combined with interruption fixtures.");
			}
			bool flag15 = args.Contains<string>("--qa-download-cancel-visible", StringComparer.OrdinalIgnoreCase);
			bool popupSmoke = args.Contains<string>("--qa-popup-smoke", StringComparer.OrdinalIgnoreCase);
			bool popupVisibleSmoke = args.Contains<string>("--qa-popup-visible", StringComparer.OrdinalIgnoreCase);
			bool middleClickSmoke = args.Contains<string>("--qa-middle-click-smoke", StringComparer.OrdinalIgnoreCase);
			bool linkContextMenuSmoke = args.Contains<string>("--qa-context-menu-smoke", StringComparer.OrdinalIgnoreCase);
			bool permissionSmoke = args.Contains<string>("--qa-permission-smoke", StringComparer.OrdinalIgnoreCase);
			bool toolbarLayoutSmoke = args.Contains<string>("--qa-toolbar-layout-smoke", StringComparer.OrdinalIgnoreCase);
			bool sessionRestoreSmoke = args.Contains<string>("--qa-session-restore", StringComparer.OrdinalIgnoreCase);
			bool windowSessionRestoreSmoke = args.Contains<string>("--qa-window-session-restore", StringComparer.OrdinalIgnoreCase);
			bool ctrlWSmoke = args.Contains<string>("--qa-ctrl-w-smoke", StringComparer.OrdinalIgnoreCase);
			bool backgroundTabCloseSmoke = args.Contains<string>("--qa-background-tab-close", StringComparer.OrdinalIgnoreCase);
			if (backgroundTabCloseSmoke && !ctrlWSmoke)
			{
				throw new ArgumentException("--qa-background-tab-close requires --qa-ctrl-w-smoke and a disposable --qa-profile-root.");
			}
			bool ctrlNSmoke = args.Contains<string>("--qa-new-window-smoke", StringComparer.OrdinalIgnoreCase);
			bool privateWindowSmoke = args.Contains<string>("--qa-private-window-smoke", StringComparer.OrdinalIgnoreCase);
			bool qaModuleHotReload = args.Contains<string>("--qa-module-hot-reload", StringComparer.OrdinalIgnoreCase);
			bool qaModuleHotReloadOnly = args.Contains<string>("--qa-module-hot-reload-only", StringComparer.OrdinalIgnoreCase);
			bool noActivateQa = args.Contains<string>("--qa-no-activate", StringComparer.OrdinalIgnoreCase);
			if (extensionStartupSmoke && (!IsQa(args) || !noActivateQa || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke || shortcutSmoke || popupSmoke || linkContextMenuSmoke || permissionSmoke || toolbarLayoutSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || privateWindowSmoke || youtubeAccountSyncSmoke || youtubeMeterDisplaySmoke || youtubeLeaseFlowSmoke || qaModuleHotReload || qaModuleHotReloadOnly))
			{
				throw new ArgumentException("--qa-extension-startup-smoke requires an isolated --qa-no-activate disposable profile and cannot be combined with another smoke mode.");
			}
			if (youtubeLeaseFlowSmoke && (!IsQa(args) || !noActivateQa || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || youtubeAccountSyncSmoke || youtubeMeterDisplaySmoke || downloadSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke || shortcutSmoke || popupSmoke || linkContextMenuSmoke || permissionSmoke || toolbarLayoutSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || privateWindowSmoke || qaModuleHotReload || qaModuleHotReloadOnly))
			{
				throw new ArgumentException("--qa-youtube-lease-flow-smoke requires an isolated --qa-no-activate profile and cannot be combined with another smoke mode.");
			}
			bool flag16 = args.Contains<string>("--qa-focusfense-readonly", StringComparer.OrdinalIgnoreCase);
			if (flag16 && (!flag14 || !noActivateQa || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase)))
			{
				throw new ArgumentException("--qa-focusfense-readonly requires an isolated --qa-ui-smoke profile with --qa-no-activate.");
			}
			if (youtubeMeterDisplaySmoke && (!IsQa(args) || !noActivateQa || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke || shortcutSmoke || youtubeAccountSyncSmoke))
			{
				throw new ArgumentException("--qa-youtube-meter-display-smoke requires an isolated --qa-no-activate profile and cannot be combined with another smoke mode.");
			}
			DisableParentFormMessageInterceptorForQa = args.Contains<string>("--qa-disable-parent-form-interceptor", StringComparer.OrdinalIgnoreCase);
			if (DisableParentFormMessageInterceptorForQa && (!IsQa(args) || !noActivateQa || !ctrlWSmoke || !backgroundTabCloseSmoke || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase)))
			{
				throw new ArgumentException("--qa-disable-parent-form-interceptor is limited to the isolated background-tab close smoke.");
			}
			bool flag17 = args.Contains<string>("--qa-cookie-session-seed", StringComparer.OrdinalIgnoreCase);
			bool flag18 = args.Contains<string>("--qa-cookie-session-verify", StringComparer.OrdinalIgnoreCase);
			if ((flag17 || flag18) && (!IsQa(args) || flag17 == flag18 || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke || shortcutSmoke || popupSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || privateWindowSmoke || qaModuleHotReload || qaModuleHotReloadOnly || youtubeAccountSyncSmoke))
			{
				throw new ArgumentException("Cookie session seed/verify requires exactly one cookie probe mode and a dedicated QA profile, and cannot be combined with another QA mode.");
			}
			if (popupVisibleSmoke && !popupSmoke)
			{
				throw new ArgumentException("--qa-popup-visible is valid only with --qa-popup-smoke and a disposable --qa-profile-root.");
			}
			if (middleClickSmoke && (!popupSmoke || popupVisibleSmoke || !noActivateQa || !IsQa(args) || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase)))
			{
				throw new ArgumentException("--qa-middle-click-smoke requires --qa-popup-smoke with --qa-no-activate and a disposable --qa-profile-root.");
			}
			if (linkContextMenuSmoke && (!IsQa(args) || !noActivateQa || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke || shortcutSmoke || popupSmoke || privateWindowSmoke || youtubeAccountSyncSmoke || permissionSmoke))
			{
				throw new ArgumentException("--qa-context-menu-smoke requires --qa-no-activate and a fresh disposable profile, and cannot be combined with another UI smoke mode.");
			}
			if (youtubeAccountSyncSmoke && (!IsQa(args) || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || shortcutSmoke || popupSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || privateWindowSmoke || qaModuleHotReload || qaModuleHotReloadOnly || permissionSmoke))
			{
				throw new ArgumentException("--qa-youtube-account-sync-smoke requires a fresh disposable --qa-profile-root and cannot be combined with other smoke modes.");
			}
			if (permissionSmoke && (!IsQa(args) || !noActivateQa || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || shortcutSmoke || popupSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || privateWindowSmoke || youtubeAccountSyncSmoke || linkContextMenuSmoke))
			{
				throw new ArgumentException("--qa-permission-smoke requires a fresh disposable non-private profile and --qa-no-activate, and cannot be combined with other smoke modes.");
			}
			if (toolbarLayoutSmoke && (!IsQa(args) || !noActivateQa || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke || shortcutSmoke || popupSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || privateWindowSmoke || youtubeAccountSyncSmoke || permissionSmoke || linkContextMenuSmoke))
			{
				throw new ArgumentException("--qa-toolbar-layout-smoke requires --qa-no-activate and a fresh disposable profile, and cannot be combined with another UI smoke mode.");
			}
			if ((noActivateQa || shortcutSmoke || popupSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke || privateWindowSmoke) && !args.Any((string value) => value.Equals("--qa-profile-root", StringComparison.OrdinalIgnoreCase)))
			{
				throw new ArgumentException("--qa-no-activate requires a disposable --qa-profile-root.");
			}
			if ((sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke) && (!IsQa(args) || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || !noActivateQa || flag14 || downloadSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke || shortcutSmoke || popupSmoke || privateWindowSmoke || qaModuleHotReload || qaModuleHotReloadOnly))
			{
				throw new ArgumentException("window session/close smoke requires an isolated QA profile and cannot be combined with other UI smoke modes.");
			}
			if (shortcutSmoke && !noActivateQa)
			{
				throw new ArgumentException("--qa-shortcut-smoke requires --qa-no-activate and a disposable --qa-profile-root.");
			}
			if (privateWindowSmoke && (!IsQa(args) || !noActivateQa || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke || shortcutSmoke || popupSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || qaModuleHotReload || qaModuleHotReloadOnly || youtubeAccountSyncSmoke))
			{
				throw new ArgumentException("--qa-private-window-smoke requires an isolated --qa-no-activate profile and cannot be combined with another smoke mode.");
			}
			if (popupSmoke && (noActivateQa == popupVisibleSmoke || flag14 || downloadSmoke || downloadCancelSmoke || shortcutSmoke || qaModuleHotReload || qaModuleHotReloadOnly))
			{
				throw new ArgumentException("--qa-popup-smoke requires exactly one mode: --qa-no-activate or --qa-popup-visible, plus a disposable profile; it cannot be combined with other smoke modes.");
			}
			if (downloadSmoke && !noActivateQa)
			{
				throw new ArgumentException("--qa-download-smoke requires --qa-no-activate and a disposable --qa-profile-root.");
			}
			if ((downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke) && (!IsQa(args) || !noActivateQa || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke || shortcutSmoke || popupSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || privateWindowSmoke || qaModuleHotReload || qaModuleHotReloadOnly || youtubeAccountSyncSmoke))
			{
				throw new ArgumentException("HTTP download resume/interruption smoke requires an isolated --qa-no-activate profile and cannot be combined with another smoke mode.");
			}
			if (downloadCancelSmoke && !noActivateQa && !flag15)
			{
				throw new ArgumentException("--qa-download-cancel-smoke requires --qa-no-activate or explicit --qa-download-cancel-visible, plus a disposable --qa-profile-root.");
			}
			if (flag15 && (!downloadCancelSmoke || noActivateQa || !args.Any((string value) => value.Equals("--qa-profile-root", StringComparison.OrdinalIgnoreCase))))
			{
				throw new ArgumentException("--qa-download-cancel-visible is valid only with --qa-download-cancel-smoke and a disposable profile, and cannot be combined with --qa-no-activate.");
			}
			if (downloadSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke)
			{
				DownloadLocationSettings.SetCustomDirectory(Path.Combine(text, "Downloads"), Path.Combine(text, "Downloads"));
			}
			if (qaModuleHotReload && (!flag14 || !IsQa(args) || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase)))
			{
				throw new ArgumentException("--qa-module-hot-reload requires an isolated --qa-ui-smoke profile.");
			}
			if (qaModuleHotReloadOnly && (!IsQa(args) || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase) || flag14 || downloadSmoke || downloadCancelSmoke))
			{
				throw new ArgumentException("--qa-module-hot-reload-only requires an isolated QA profile and cannot be combined with another smoke mode.");
			}
			using QaExtensionStartupFixture qaExtensionStartupFixture = (extensionStartupSmoke ? QaExtensionStartupFixture.Create(text) : null);
			WebAppLaunchOptions appLaunch = BrowserLaunchRequest.ResolveAppOptions(args);
			if (!string.IsNullOrWhiteSpace(appLaunch.InstallAppUrl))
			{
				(WebAppSpec installedSpec, string desktopLnk, string startLnk) = WebAppInstaller.InstallWebApp(text, appLaunch.InstallAppUrl, appLaunch.AppName, appLaunch.AppId);
				Console.WriteLine($"INSTALLED_APP id={installedSpec.Id} name={installedSpec.Name} desktop={desktopLnk} start={startLnk}");
				return 0;
			}
			WebAppSpec? initialAppSpec = appLaunch.IsAppMode ? WebAppInstaller.TryLoadSpec(text, appLaunch.AppId, appLaunch.AppUrl, appLaunch.AppName) : null;
			string initialUrl = (extensionStartupSmoke ? qaExtensionStartupFixture.Url : ((flag14 || noActivateQa) ? null : (youtubeMeterDisplaySmoke ? "https://www.youtube.com/watch?v=aqz-KE-bpKQ" : (initialAppSpec?.StartUrl ?? BrowserLaunchRequest.Resolve(args)))));
			Directory.CreateDirectory(text);
			QaLog("single-instance check begin");
			string name = (IsQa(args) ? ("Local\\3F.Browser.QA." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).Substring(0, 12)) : "Local\\3F.Browser.SingleInstance");
			_mutex = new Mutex(initiallyOwned: true, name, out var createdNew);
			if (!createdNew)
			{
				QaLog("single-instance mutex already held; attempting IPC forward");
				string? targetUrl = appLaunch.IsAppMode
					? BrowserInstanceIpc.EncodeAppLaunchPayload(initialAppSpec?.StartUrl ?? appLaunch.AppUrl, initialAppSpec?.Id ?? appLaunch.AppId, initialAppSpec?.Name ?? appLaunch.AppName)
					: (extensionStartupSmoke ? null : ((flag14 || noActivateQa) ? null : BrowserLaunchRequest.Resolve(args)));
				bool forwarded = BrowserInstanceIpc.TrySendUrlToRunningInstance(targetUrl, text);
				QaLog($"single-instance IPC forwarded={forwarded}; exiting secondary process");
				return 0;
			}
			QaLog("single-instance acquired");
			using BrowserStartupIpc? startupIpc = IsQa(args) ? null : BrowserStartupIpc.Start(text);
			CefSettings cefSettings2 = new CefSettings
			{
				CachePath = Path.Combine(text, "Profile", "Cache"),
				RootCachePath = Path.Combine(text, "Profile"),
				PersistSessionCookies = true,
				Locale = "ko",
				AcceptLanguageList = "ko-KR,ko;q=0.9,en-US;q=0.8",
				BrowserSubprocessPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CefSharp.BrowserSubprocess.exe"),
				LogFile = Path.Combine(text, "Logs", "cef.log"),
				LogSeverity = LogSeverity.Info
			};
			cefSettings2.CefCommandLineArgs["disable-features"] = "MediaRouter,DisableLoadExtensionCommandLineSwitch";
			cefSettings2.CefCommandLineArgs["enable-chrome-runtime"] = "1";
			cefSettings2.CefCommandLineArgs["autoplay-policy"] = IsQa(args) ? "no-user-gesture-required" : "user-gesture-required";
			cefSettings2.CefCommandLineArgs["no-startup-window"] = "1";
			cefSettings2.CefCommandLineArgs["enable-webgl"] = "1";
			cefSettings2.CefCommandLineArgs["ignore-gpu-blocklist"] = "1";
			cefSettings2.CefCommandLineArgs["disable-gpu-watchdog"] = "1";
			cefSettings2.CefCommandLineArgs["disable-gpu-sandbox"] = "1";
			CefSharpSettings.RuntimeStyle = CefRuntimeStyle.Chrome;
			QaLog("CEF windowed runtime style configured=Chrome; extension/API behavior requires candidate verification");
			if ((downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke) && !externalDownloadResumeSmoke)
			{
				cefSettings2.CefCommandLineArgs["host-resolver-rules"] = "MAP 3f-resume.qa.invalid 127.0.0.1";
				cefSettings2.CefCommandLineArgs["proxy-bypass-list"] = "3f-resume.qa.invalid";
			}
			if (IsQa(args))
			{
				cefSettings2.CefCommandLineArgs["disable-features"] = "MediaRouter,ExtensionsMenuAccessControl,ExtensionsToolbarMenu,DisableLoadExtensionCommandLineSwitch";
			}
			string value4 = FocusFenseDnrController.ConfigureCef(cefSettings2, IsQa(args));
			IReadOnlyList<string> readOnlyList = ExtensionStore.LoadPaths(text);
			if (readOnlyList.Count > 0)
			{
				string[] value5 = new string[1] { cefSettings2.CefCommandLineArgs["load-extension"] }.Concat(readOnlyList).Distinct<string>(StringComparer.OrdinalIgnoreCase).ToArray();
				cefSettings2.CefCommandLineArgs["load-extension"] = string.Join(",", value5);
				if (IsQa(args))
				{
					cefSettings2.CefCommandLineArgs["disable-extensions-except"] = string.Join(",", value5);
				}
			}
			QaLog($"CEF registered startup extensions count={readOnlyList.Count}; FocusFense DNR retained={cefSettings2.CefCommandLineArgs["load-extension"].Contains(FocusFenseDnrController.ExtensionDirectory, StringComparison.OrdinalIgnoreCase)}");
			Directory.CreateDirectory(Path.GetDirectoryName(cefSettings2.LogFile));
			QaLog($"CEF initialize begin subprocess={cefSettings2.BrowserSubprocessPath} cache={cefSettings2.CachePath} focusFenseDnrExtensionSha256={value4}");
			ResetLocalStateCrashStreak(text);
			ChromiumSessionRestoreBlocker.PurgeBeforeCefInit(text);
			Cef.EnableWaitForBrowsersToClose();
			QaLog("CEF browser-close draining enabled before initialize");
			using ThreeFBrowserProcessHandler browserProcessHandler = new ThreeFBrowserProcessHandler();
			if (!Cef.Initialize((CefSettingsBase)cefSettings2, performDependencyCheck: true, browserProcessHandler))
			{
				QaLog("CEF initialize returned false");
				return 2;
			}
			QaLog("CEF initialize succeeded");
			if (flag17 || flag18)
			{
				bool flag19 = false;
				try
				{
					flag19 = RunCookieSessionProbeAsync(flag17).GetAwaiter().GetResult();
				}
				catch (Exception ex6)
				{
					QaLog("cookie session probe failed type=" + ex6.GetType().Name + " message=" + ex6.Message);
				}
				QaLog($"cookie-session probe={(flag17 ? "seed" : "verify")} passed={flag19} sessionCookieName={"3f_qa_session"} valueLogged=false");
				Cef.WaitForBrowsersToClose();
				Cef.Shutdown();
				return (!flag19) ? 74 : 0;
			}
			_theme = BrowserDesignTokens.Create();
			_theme.Initialize(text);
			BrowserAppearance initialAppearance = AppearanceSettingsStore.Load(text);
			bool flag20 = args.Contains<string>("--qa-scan-search-off", StringComparer.OrdinalIgnoreCase);
			bool flag21 = args.Contains<string>("--qa-scan-youtube-off", StringComparer.OrdinalIgnoreCase);
			bool flag22 = args.Contains<string>("--qa-scan-search-on", StringComparer.OrdinalIgnoreCase);
			bool flag23 = args.Contains<string>("--qa-scan-youtube-on", StringComparer.OrdinalIgnoreCase);
			if (((flag20 || flag21 || flag22 || flag23) && (!IsQa(args) || !args.Contains<string>("--qa-ui-smoke", StringComparer.OrdinalIgnoreCase) || !args.Contains<string>("--qa-profile-root", StringComparer.OrdinalIgnoreCase))) || (flag20 && flag22) || (flag21 && flag23))
			{
				throw new ArgumentException("Scan-scope overrides are allowed only in an isolated QA UI smoke profile, with one choice per scope.");
			}
			if (flag20 || flag21 || flag22 || flag23)
			{
				initialAppearance = initialAppearance with
				{
					EnablePageContentScanning = (initialAppearance.EnableSearchResultScanning || flag22 || !flag20 || initialAppearance.EnableYoutubeFeedScanning || flag23 || !flag21),
					EnableSearchResultScanning = (flag22 || (!flag20 && initialAppearance.EnableSearchResultScanning)),
					EnableYoutubeFeedScanning = (flag23 || (!flag21 && initialAppearance.EnableYoutubeFeedScanning))
				};
				AppearanceSettingsStore.Save(text, initialAppearance);
				QaLog($"isolated scan scope override search={initialAppearance.EnableSearchResultScanning} youtube={initialAppearance.EnableYoutubeFeedScanning}");
			}
			_theme.SaveAppearance(text, initialAppearance);
			_focusFense = new FocusFenseRuleAdapter(autoRefresh: true, null, null, !flag16);
			QaLog("main form construction begin");
			BrowserSessionStore.Snapshot expectedSessionForQa = (sessionRestoreSmoke ? BrowserSessionStore.Load(text) : null);
			if (sessionRestoreSmoke && (object)expectedSessionForQa == null)
			{
				throw new InvalidDataException("--qa-session-restore requires a valid preseeded session snapshot.");
			}
			BrowserWindowSessionStore.Snapshot expectedWindowsForQa = (windowSessionRestoreSmoke ? BrowserWindowSessionStore.Load(text) : null);
			if (windowSessionRestoreSmoke)
			{
				if ((object)expectedWindowsForQa != null)
				{
					IReadOnlyList<BrowserWindowSessionStore.Window> windows = expectedWindowsForQa.Windows;
					if (windows != null && windows.Count > 0)
					{
						goto IL_2800;
					}
				}
				throw new InvalidDataException("--qa-window-session-restore requires a valid preseeded multi-window manifest.");
			}
			goto IL_2800;
			IL_2800:
			MainForm mainForm = new MainForm(text, initialAppearance, _focusFense, _theme, args.Contains<string>("--qa-onlychat-bridge", StringComparer.OrdinalIgnoreCase), initialUrl, flag14 || noActivateQa || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || (popupSmoke && noActivateQa) || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke || privateWindowSmoke || permissionSmoke, null, toolbarLayoutSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || privateWindowSmoke, args.Contains<string>("--qa-youtube-daily-limit", StringComparer.OrdinalIgnoreCase), null, null, youtubeAccountSyncSmoke, ctrlNSmoke || privateWindowSmoke || linkContextMenuSmoke, privateBrowsing: false, linkContextMenuSmoke, permissionSmoke, toolbarLayoutSmoke, youtubeLeaseFlowSmoke, extensionStartupSmoke, appSpec: initialAppSpec);
			_activeMainForm = mainForm;
			startupIpc?.Bind(mainForm);
			mainForm.HandleCreated += delegate
			{
				QaLog($"main form handle created hwnd=0x{((IntPtr)mainForm.Handle).ToInt64():X} visible={mainForm.Visible}");
			};
			mainForm.Load += delegate
			{
				QaLog($"main form Load visible={mainForm.Visible} opacity={mainForm.Opacity}");
			};
			mainForm.Shown += delegate
			{
				QaLog($"main form Shown visible={mainForm.Visible} opacity={mainForm.Opacity}");
			};
			mainForm.VisibleChanged += delegate
			{
				QaLog($"main form VisibleChanged visible={mainForm.Visible} opacity={mainForm.Opacity}");
			};
			if (popupVisibleSmoke)
			{
				mainForm.Text = "3F Popup QA Candidate";
			}
			if (youtubeAccountSyncSmoke)
			{
				mainForm.Text = "3F YouTube Sync QA Candidate";
			}
			if (youtubeMeterDisplaySmoke)
			{
				mainForm.Text = "3F YouTube Meter Display QA Candidate";
			}
			if (youtubeLeaseFlowSmoke)
			{
				mainForm.Text = "3F YouTube Lease Qualification QA Candidate";
			}
			if (extensionStartupSmoke)
			{
				mainForm.Text = "3F Extension Startup QA Candidate";
			}
			bool flag24 = flag14 || downloadSmoke || downloadCancelSmoke || downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke || qaModuleHotReloadOnly || shortcutSmoke || popupSmoke || linkContextMenuSmoke || permissionSmoke || toolbarLayoutSmoke || sessionRestoreSmoke || windowSessionRestoreSmoke || ctrlWSmoke || ctrlNSmoke || privateWindowSmoke || youtubeAccountSyncSmoke || youtubeMeterDisplaySmoke || youtubeLeaseFlowSmoke || extensionStartupSmoke;
			QaLog($"candidate smoke registration uiSmoke={flag14} downloadResume={downloadResumeSmoke} downloadInterrupt={downloadInterruptSmoke} manualInterruptedResume={downloadManualInterruptedResumeSmoke} noActivate={noActivateQa} hasUiSmoke={flag24}");
			TaskCompletionSource<bool> uiSmokeCompletion = (flag24 ? new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously) : null);
			if (flag24)
			{
				mainForm.Shown += async delegate
				{
					bool completed = false;
					QaLog($"candidate UI smoke dispatcher entered resume={downloadResumeSmoke} interrupt={downloadInterruptSmoke} manualInterruptedResume={downloadManualInterruptedResumeSmoke} noActivate={noActivateQa}");
					try
					{
						if (youtubeAccountSyncSmoke)
						{
							await mainForm.RunYoutubeAccountSyncSmokeAsync(QaLog);
							completed = true;
							uiSmokeCompletion.TrySetResult(result: true);
							QaLog("genuine youtube account-sync smoke completed all phases");
						}
						else if (youtubeMeterDisplaySmoke)
						{
							await mainForm.RunYoutubeBudgetMeterDisplaySmokeAsync(QaLog);
							completed = true;
							uiSmokeCompletion.TrySetResult(result: true);
							QaLog("isolated YouTube meter display smoke completed all phases; accountWrite=false");
						}
						else if (youtubeLeaseFlowSmoke)
						{
							await mainForm.RunYoutubeLeaseQualificationSmokeAsync(QaLog);
							completed = true;
							uiSmokeCompletion.TrySetResult(result: true);
							QaLog("isolated CEF YouTube 5-second qualification and fake 30-second lease smoke completed; accountWrite=false");
						}
						else if (extensionStartupSmoke)
						{
							await mainForm.RunExtensionStartupSmokeAsync(QaLog);
							completed = true;
							uiSmokeCompletion.TrySetResult(result: true);
							QaLog("isolated registered extension startup smoke completed; user account write=false");
						}
						else
						{
							if (downloadSmoke)
							{
								await mainForm.RunDownloadSmokeAsync(QaLog);
							}
							else if (downloadCancelSmoke)
							{
								await mainForm.RunDownloadCancelSmokeAsync(QaLog);
							}
							else if (downloadResumeSmoke || downloadInterruptSmoke || downloadManualInterruptedResumeSmoke)
							{
								await mainForm.RunDownloadResumeHttpSmokeAsync(QaLog, downloadInterruptSmoke, downloadManualInterruptedResumeSmoke, externalDownloadResumeSmoke);
							}
							else if (qaModuleHotReloadOnly)
							{
								await mainForm.RunPageModuleHotReloadSmokeAsync(QaLog);
							}
							else if (shortcutSmoke)
							{
								await mainForm.RunShortcutUiSmokeAsync(QaLog);
							}
							else if (popupSmoke)
							{
								await mainForm.RunPopupRoutingSmokeAsync(QaLog, popupVisibleSmoke, middleClickSmoke);
							}
							else
							{
								if (linkContextMenuSmoke)
								{
									await mainForm.RunLinkContextMenuSmokeAsync(QaLog);
									completed = true;
									uiSmokeCompletion.TrySetResult(result: true);
									QaLog("isolated link context-menu smoke completed all phases");
									return;
								}
								if (permissionSmoke)
								{
									await mainForm.RunSitePermissionSmokeAsync(QaLog);
									completed = true;
									uiSmokeCompletion.TrySetResult(result: true);
									QaLog("site permission UI smoke completed all phases");
									return;
								}
								if (toolbarLayoutSmoke)
								{
									await mainForm.RunToolbarLayoutSmokeAsync(QaLog);
									completed = true;
									uiSmokeCompletion.TrySetResult(result: true);
									QaLog("toolbar layout smoke completed all viewport phases");
									return;
								}
								if (sessionRestoreSmoke)
								{
									string result;
									bool flag26 = mainForm.VerifyRestoredSessionForQa(expectedSessionForQa, out result);
									QaLog($"session restore smoke passed={flag26} {result}");
									if (!flag26)
									{
										_uiSmokeExitCode = 72;
									}
									completed = flag26;
									uiSmokeCompletion.TrySetResult(flag26);
									return;
								}
								if (windowSessionRestoreSmoke)
								{
									(bool, string) tuple = await mainForm.WaitForRestoredWindowSetForQaAsync(expectedWindowsForQa);
									QaLog($"multi-window session restore smoke passed={tuple.Item1} {tuple.Item2}");
									if (!tuple.Item1)
									{
										_uiSmokeExitCode = 73;
									}
									(completed, _) = tuple;
									uiSmokeCompletion.TrySetResult(tuple.Item1);
									return;
								}
								if (ctrlWSmoke)
								{
									if (!backgroundTabCloseSmoke)
									{
										await mainForm.RunCtrlWWindowSmokeAsync(QaLog);
									}
									else
									{
										await mainForm.RunBackgroundTabCloseSmokeAsync(QaLog);
									}
									completed = true;
									uiSmokeCompletion.TrySetResult(result: true);
									return;
								}
								if (ctrlNSmoke)
								{
									await mainForm.RunCtrlNWindowSmokeAsync(QaLog);
									completed = true;
									uiSmokeCompletion.TrySetResult(result: true);
									return;
								}
								if (privateWindowSmoke)
								{
									await mainForm.RunPrivateWindowSmokeAsync(QaLog);
									completed = true;
									uiSmokeCompletion.TrySetResult(result: true);
									QaLog("isolated private-window smoke completed all phases");
									return;
								}
								await mainForm.RunPrivateUiSmokeAsync(QaLog, initialAppearance.EnableSearchResultScanning, initialAppearance.EnableYoutubeFeedScanning);
								if (qaModuleHotReload)
								{
									QaLog("page-module-hot-reload phase begin");
									await mainForm.RunPageModuleHotReloadSmokeAsync(QaLog);
									QaLog("page-module-hot-reload phase complete");
								}
							}
							completed = true;
							uiSmokeCompletion.TrySetResult(result: true);
							QaLog(popupSmoke ? "isolated popup smoke completed all phases" : (shortcutSmoke ? "isolated shortcut smoke completed all phases" : (ctrlNSmoke ? "isolated new-window smoke completed all phases" : (downloadManualInterruptedResumeSmoke ? "isolated terminal-interruption manual resume smoke completed all phases" : (downloadInterruptSmoke ? "isolated HTTP interruption/resume smoke completed all phases" : (downloadResumeSmoke ? "isolated HTTP download resume smoke completed all phases" : (downloadCancelSmoke ? "isolated download cancellation smoke completed all phases" : (downloadSmoke ? "isolated download smoke completed all phases" : (qaModuleHotReloadOnly ? "page module hot-reload smoke completed all phases" : "private UI smoke completed all phases")))))))));
						}
					}
					catch (Exception ex8)
					{
						_uiSmokeExitCode = 70;
						uiSmokeCompletion.TrySetResult(result: false);
						QaLog("candidate UI smoke failed type=" + ex8.GetType().Name + " message=" + ex8.Message);
					}
					finally
					{
						if (!completed)
						{
							QaLog("candidate UI smoke ended incomplete");
						}
						if (!mainForm.IsDisposed)
						{
							mainForm.Close();
						}
					}
				};
			}
			UnmanagedChromiumWindowGuard? chromiumWindowGuard = (!IsQa(args) ? new UnmanagedChromiumWindowGuard(text) : null);
			if (chromiumWindowGuard != null)
			{
				mainForm.Shown += delegate { chromiumWindowGuard.Start(); };
				mainForm.FormClosed += delegate { chromiumWindowGuard.Dispose(); };
			}
			try
			{
				Application.Run(mainForm);
			}
			finally
			{
				chromiumWindowGuard?.Dispose();
			}
			QaLog("main message loop exited");
			if (uiSmokeCompletion != null && !uiSmokeCompletion.Task.IsCompleted)
			{
				_uiSmokeExitCode = ((_uiSmokeExitCode == 0) ? 75 : _uiSmokeExitCode);
				uiSmokeCompletion.TrySetResult(result: false);
				QaLog($"candidate UI smoke incomplete because the main message loop exited before a completion signal exitCode={_uiSmokeExitCode}");
			}
			_focusFense.Dispose();
			_theme.Dispose();
			QaLog("CEF waiting for browser close callbacks before shutdown");
			Cef.WaitForBrowsersToClose();
			QaLog("CEF browser close callbacks drained; shutdown begin");
			Cef.Shutdown();
			ResetLocalStateCrashStreak(text);
			ChromiumSessionRestoreBlocker.PurgeBeforeCefInit(text);
			if (downloadSmoke)
			{
				Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
				{
					["3f-download-qa.txt"] = "first-download",
					["3f-download-qa (1).txt"] = "second-download",
					["한글-資料.txt"] = "unicode-download",
					["_.._escape_.txt"] = "traversal-download"
				};
				string path2 = Path.Combine(text, "Downloads");
				string[] actualPaths = (Directory.Exists(path2) ? Directory.GetFiles(path2) : Array.Empty<string>());
				bool flag25 = actualPaths.Length == dictionary.Count && dictionary.All((KeyValuePair<string, string> pair) => actualPaths.Any((string path) => string.Equals(Path.GetFileName(path), pair.Key, StringComparison.OrdinalIgnoreCase) && File.ReadAllText(path) == pair.Value));
				QaLog($"browser-download postShutdownFiles={actualPaths.Length} expectedFiles={dictionary.Count} persistedContentsMatch={flag25}");
				if (!flag25)
				{
					_uiSmokeExitCode = 71;
				}
			}
			_mutex.ReleaseMutex();
			_mutex.Dispose();
			QaLog("normal shutdown completed");
			return flag24 ? _uiSmokeExitCode : 0;
		}
		catch (Exception ex7)
		{
			QaLog($"fatal exception type={ex7.GetType().FullName} hresult=0x{ex7.HResult:X8} message={ex7.Message}{Environment.NewLine}{ex7}");
			return 1;
		}
	}

	private static string ResolveDataRoot(string[] args)
	{
		int num = Array.FindIndex(args, (string value) => value.Equals("--qa-profile-root", StringComparison.OrdinalIgnoreCase));
		if (num < 0)
		{
			if (args.Contains<string>("--qa-onlychat-bridge", StringComparer.OrdinalIgnoreCase))
			{
				throw new ArgumentException("The QA bridge is allowed only with an isolated --qa-profile-root.");
			}
			return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3F");
		}
		if (num + 1 >= args.Length || !Path.IsPathFullyQualified(args[num + 1]))
		{
			throw new ArgumentException("--qa-profile-root requires an absolute temporary directory.");
		}
		string fullPath = Path.GetFullPath(args[num + 1]);
		ReadOnlySpan<char> readOnlySpan = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
		char reference = Path.DirectorySeparatorChar;
		string value2 = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
		if (!fullPath.StartsWith(value2, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar)).StartsWith("3f-qa-", StringComparison.OrdinalIgnoreCase))
		{
			throw new ArgumentException("3F QA data must stay in a dedicated 3f-qa-* folder under the system temporary directory.");
		}
		return fullPath;
	}

	private static void ResetLocalStateCrashStreak(string dataRoot)
	{
		try
		{
			string localStatePath = Path.Combine(dataRoot, "Profile", "Local State");
			if (!File.Exists(localStatePath))
			{
				return;
			}
			string raw = File.ReadAllText(localStatePath);
			System.Text.Json.Nodes.JsonNode? rootNode = System.Text.Json.Nodes.JsonNode.Parse(raw);
			if (rootNode is System.Text.Json.Nodes.JsonObject obj)
			{
				obj["variations_crash_streak"] = 0;
				if (obj["user_experience_metrics"] is System.Text.Json.Nodes.JsonObject uem && uem["stability"] is System.Text.Json.Nodes.JsonObject stab)
				{
					stab["system_crash_count"] = 0;
				}
				string tmp = localStatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
				File.WriteAllText(tmp, obj.ToJsonString());
				File.Move(tmp, localStatePath, overwrite: true);
				QaLog("reset variations_crash_streak in Local State to 0");
			}
		}
		catch (Exception ex)
		{
			QaLog("ResetLocalStateCrashStreak failed: " + ex.Message);
		}
	}
}
