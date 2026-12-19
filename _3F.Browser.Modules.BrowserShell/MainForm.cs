using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CefSharp;
using CefSharp.DevTools;
using CefSharp.WinForms;
using Microsoft.VisualBasic;
using _3F.Browser.Modules.Appearance;
using _3F.Browser.Modules.Downloads;
using _3F.Browser.Modules.Extensions;
using _3F.Browser.Modules.FocusFense;
using _3F.Browser.Modules.Library;
using _3F.Browser.Modules.NewTab;
using _3F.Browser.Modules.Permissions;
using _3F.Browser.Modules.QA;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed partial class MainForm : Form
{
	private struct NativeWindowRect
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private sealed class BrowserTab
	{
		public string Id { get; } = Guid.NewGuid().ToString("N");


		public string Title { get; set; }

		public ChromiumWebBrowser? Browser { get; }

		public bool StartPage { get; set; }

		public bool AgentOwned { get; }

		public bool FocusFensePolicyControl { get; }

		public bool FocusFensePolicyNavigationStarted { get; set; }

		public long NavigationVersion { get; set; }

		public bool InitialNavigationReady { get; set; }

		public bool GooglePrepaintGuardInstalled { get; set; }

		public string? PendingNavigation { get; set; }

		public string? LastSafeUrl { get; set; }

		public Panel Surface { get; }

		public Button Button { get; set; }

		public YoutubePlaybackIntervalTracker YoutubeTracker { get; }

		public YoutubePlaybackQualificationTracker YoutubeQualification { get; }

		public WebtoonUsageTracker WebtoonTracker { get; }

		public string? YoutubeDocumentNonce { get; set; }

		public string? WebtoonDocumentNonce { get; set; }

		public string? PendingAgentUploadFile { get; set; }

		public bool RestoredAutoplayBlocked { get; set; }

		public DateTime LastAgentActivityUtc { get; set; } = DateTime.UtcNow;

		public BrowserTab(string title, ChromiumWebBrowser? browser, bool startPage, bool agentOwned = false, bool focusFensePolicyControl = false)
		{
			Title = title;
			Browser = browser;
			StartPage = startPage;
			AgentOwned = agentOwned;
			FocusFensePolicyControl = focusFensePolicyControl;
			Surface = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = Color.White
			};
			YoutubeTracker = new YoutubePlaybackIntervalTracker();
			YoutubeQualification = new YoutubePlaybackQualificationTracker();
			WebtoonTracker = new WebtoonUsageTracker();
			
		}
	}

	private readonly string _dataRoot;

	private readonly FocusFenseRuleAdapter _rules;

	private readonly YoutubeBudgetSyncClient _youtubeBudgetSync;

	private readonly WebtoonBudgetSyncClient _webtoonBudgetSync;

	private readonly bool _ownsSharedServices;

	private readonly bool _ownsFocusFenseDnrController;

	private readonly MainForm? _sharedWindowOwner;

	private readonly List<MainForm> _childWindows = new List<MainForm>();

	private readonly List<MainForm> _restoredWindowsToShow = new List<MainForm>();

	private string _windowSessionId;

	private bool _closingWindowIndividually;

	private bool _applicationShutdownRequested;

	private bool _hiddenCoordinator;

	private bool _cefCloseDeferralStarted;

	private bool _cefCloseDeferralCompleted;

	private readonly HashSet<int> _cefClosePendingBrowserIds = new HashSet<int>();

	private readonly BrowserLibraryStore _library;

	private readonly FocusFenseDnrController _focusFenseDnrController;

	private readonly string _downloadDirectory;

	private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _qaDownloadCompletions = new ConcurrentDictionary<string, TaskCompletionSource<bool>>(StringComparer.OrdinalIgnoreCase);

	private TaskCompletionSource<(bool UserGesture, WindowOpenDisposition Disposition, bool ManagedBackground)>? _qaPopupAttemptObserved;

	private readonly TableLayoutPanel _layout = new TableLayoutPanel();

	private readonly FlowLayoutPanel _tabs = new FlowLayoutPanel();

	private Panel? _tabRow;

	private readonly Button _newTabButton = new Button();

	private readonly FlowLayoutPanel _windowControls = new FlowLayoutPanel();

	private readonly Button _minimizeWindowButton = new Button();

	private readonly Button _maximizeWindowButton = new Button();

	private readonly Button _closeWindowButton = new Button();

	private readonly FlowLayoutPanel _bookmarks = new FlowLayoutPanel();

	private readonly BufferedTableLayoutPanel _toolbar = new BufferedTableLayoutPanel();

	private readonly AddressBarFrame _addressFrame = new AddressBarFrame();

	private readonly TextBox _address = new TextBox();

	private readonly Label _status = new Label();

	private readonly Panel _content = new Panel();

	private readonly Panel _workspaceHost = new Panel();

	private readonly Panel _aiAsidePanel = new Panel();

	private readonly Splitter _aiAsideSplitter = new Splitter();

	private ChromiumWebBrowser? _aiAsideBrowser;

	private CheckBox? _aiIsolateCheckBox;

	private ComboBox? _aiProviderCombo;

	private Button? _nightModeButton;

	private Label? _aiAsideStatusLabel;

	private string _selectedAiProvider = "onlychat";

	private string? _lastAiOnlyChatSessionId;

	private string? _lastAiExternalUrl;

	private bool _savedAiAsideOpen;

	private bool _aiIsolateToAgentTabOnly = true;

	private List<string> _pendingAsideDragPaths = new List<string>();

	internal bool AiIsolateToAgentTabOnly => _aiIsolateToAgentTabOnly;

	private readonly List<BrowserTab> _browserTabs = new List<BrowserTab>();

	private readonly Dictionary<ChromiumWebBrowser, SitePermissionHandler> _sitePermissionHandlers = new Dictionary<ChromiumWebBrowser, SitePermissionHandler>();

	private BrowserAppearance _appearance;

	private readonly WebAppSpec? _appSpec;

	private BrowserTab? _active;

	private BrowserTab? _tabDragCandidate;

	private Point _tabDragStartScreen;

	private bool _tabDragStarted;

	private BrowserTab? _controlTab;

	private BrowserTab? _focusFenseDnrTab;

	private bool _dnrDegraded;

	private bool _dnrHealing;

	private DateTime _dnrHealNotBeforeUtc;

	private int _tabNumber;

	private bool _showBookmarks = true;

	private bool _showRail = true;

	private bool _addressSelectOnNextMouseUp;

	private bool _pageFullscreen;

	private bool _appFullscreen;

	private bool _chromeFullscreen;

	private FormBorderStyle _savedFullscreenBorderStyle;

	private FormWindowState _savedFullscreenWindowState;

	private Rectangle _savedFullscreenBounds;

	private int[]? _savedFullscreenRowHeights;

	private float _savedFullscreenRailWidth;

	private Padding _savedFullscreenLayoutPadding;

	private bool _savedFullscreenStatusVisible;

	private readonly Stack<string?> _recentlyClosedTabs = new Stack<string>();

	private int _youtubeBudgetMessagesObserved;

	private int _youtubeBudgetEventsReceived;

	private int _youtubeBudgetOriginAccepted;

	private int _youtubeDiagnosticSamplesLogged;

	private string _youtubeDiagnosticLastSyncStatus = string.Empty;

	private readonly object _youtubeDiagnosticGate = new object();

	private string _lastAppliedFocusFenseRevision = string.Empty;

	private readonly ThreeFControlServer _controlServer;

	private readonly bool _backgroundQaMode;

	private readonly bool _qaAllowNewWindowCreation;

	private readonly bool _youtubeAccountSyncSmoke;

	private readonly bool _qaLinkContextMenuSmoke;

	private readonly bool _qaPermissionSmoke;

	private readonly bool _qaToolbarLayoutSmoke;

	private readonly bool _qaYoutubeLeaseFlowSmoke;

	private readonly bool _qaExtensionStartupSmoke;

	private readonly YoutubeLeaseQualificationSmokeHandler? _qaYoutubeLeaseHandler;

	private TaskCompletionSource<(string Url, string TabLabel, string WindowLabel)>? _qaContextMenuObserved;

	private LinkContextMenuHandler? _qaLinkContextMenuHandler;

	private readonly bool _dailyYoutubeBudgetQa;

	private readonly FileSystemWatcher _filterModuleWatcher;

	private readonly System.Windows.Forms.Timer _filterModuleReloadTimer = new System.Windows.Forms.Timer
	{
		Interval = 350
	};

	private readonly FileSystemWatcher _tabIntentModuleWatcher;

	private readonly System.Windows.Forms.Timer _tabIntentModuleReloadTimer = new System.Windows.Forms.Timer
	{
		Interval = 350
	};

	private readonly System.Windows.Forms.Timer _sessionSaveTimer = new System.Windows.Forms.Timer
	{
		Interval = 650
	};

	private readonly System.Windows.Forms.Timer _sharedBudgetSyncTimer = new System.Windows.Forms.Timer
	{
		Interval = 15000
	};

	private readonly bool _sessionPersistenceEnabled;

	private readonly bool _privateBrowsing;

	private readonly RequestContext? _privateRequestContext;

	private readonly SitePermissionStore? _sitePermissionStore;

	private readonly BrowserDesignTokens _theme;

	protected override CreateParams CreateParams
	{
		get
		{
			CreateParams createParams = base.CreateParams;
			createParams.Style |= 983040 | 0x02000000; // WS_CLIPCHILDREN
			if (_backgroundQaMode)
			{
				createParams.ExStyle |= 134217728;
			}
			return createParams;
		}
	}

	protected override bool ShowWithoutActivation => _backgroundQaMode;

	[DllImport("user32.dll", EntryPoint = "SendMessageW")]
	private static extern nint SendWindowMessage(nint hWnd, uint message, nint wParam, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool ReleaseCapture();

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool GetWindowRect(nint hWnd, out NativeWindowRect rect);

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint hWnd);

	[DllImport("user32.dll")]
	private static extern bool ShowWindow(nint hWnd, int nCmdShow);

	private const int SW_RESTORE = 9;

	public void OpenExternalUrl(string? url)
	{
		if (InvokeRequired)
		{
			BeginInvoke(new Action(() => OpenExternalUrl(url)));
			return;
		}
		try
		{
			if (WindowState == FormWindowState.Minimized)
			{
				WindowState = FormWindowState.Normal;
			}
			ShowWindow(Handle, SW_RESTORE);
			BringToFront();
			Activate();
			SetForegroundWindow(Handle);
		}
		catch (Exception ex)
		{
			Program.QaLog($"OpenExternalUrl activation error: {ex.Message}");
		}

		if (!string.IsNullOrWhiteSpace(url))
		{
			if (ExternalProtocolLauncher.TryLaunchExternalProtocol(url))
			{
				Program.QaLog($"OpenExternalUrl routed to external OS protocol: {url}");
				return;
			}
			Program.QaLog($"OpenExternalUrl opening tab: {url}");
			AddTab(url, activate: true);
		}
	}

	private void InstallCurrentPageAsWebApp()
	{
		string? currentUrl = _active?.Browser?.Address;
		if (string.IsNullOrWhiteSpace(currentUrl) || (!currentUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !currentUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
		{
			currentUrl = "https://music.youtube.com/";
		}
		string? pageTitle = _active?.Title;
		if (string.IsNullOrWhiteSpace(pageTitle) || pageTitle.Equals("New Tab", StringComparison.OrdinalIgnoreCase))
		{
			pageTitle = null;
		}
		try
		{
			(WebAppSpec spec, string desktopShortcut, _) = WebAppInstaller.InstallWebApp(_dataRoot, currentUrl, pageTitle);
			DialogResult dr = MessageBox.Show(
				this,
				$"'{spec.Name}' 앱이 설치되었습니다.\n\n바탕화면 바로가기:\n{desktopShortcut}\n\n허용 도메인: {string.Join(", ", spec.AllowedTopLevelHosts)}\n지금 바로 전용 앱 창으로 실행할까요?",
				"3F 앱 설치 완료",
				MessageBoxButtons.YesNo,
				MessageBoxIcon.Information);
			if (dr == DialogResult.Yes)
			{
				OpenWebAppWindow(spec.StartUrl, spec.Id, spec.Name);
			}
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, "앱 설치에 실패했습니다: " + ex.Message, "3F 앱 설치 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
		}
	}

	public void OpenWebAppWindow(string? appUrl, string? appId, string? appName)
	{
		if (InvokeRequired)
		{
			BeginInvoke(new Action(() => OpenWebAppWindow(appUrl, appId, appName)));
			return;
		}
		try
		{
			WebAppSpec? spec = WebAppInstaller.TryLoadSpec(_dataRoot, appId, appUrl, appName);
			if (spec == null)
			{
				return;
			}
			MainForm appWindow = new MainForm(_dataRoot, _appearance, _rules, BrowserDesignTokens.Current, enableOnlyChatBridgeForQa: false, spec.StartUrl, _backgroundQaMode, _sharedWindowOwner ?? this, enableSessionPersistenceForQa: false, dailyYoutubeBudgetQa: false, null, null, youtubeAccountSyncSmoke: false, _qaAllowNewWindowCreation, privateBrowsing: false, appSpec: spec);
			appWindow.Show();
			appWindow.BringToFront();
			appWindow.Activate();
			SetForegroundWindow(appWindow.Handle);
			Program.QaLog($"OpenWebAppWindow opened id={spec.Id} url={spec.StartUrl}");
		}
		catch (Exception ex)
		{
			Program.QaLog($"OpenWebAppWindow failed: {ex.Message}");
		}
	}

	public MainForm(string dataRoot, BrowserAppearance appearance, FocusFenseRuleAdapter rules, BrowserDesignTokens theme, bool enableOnlyChatBridgeForQa = false, string? initialUrl = null, bool backgroundQaMode = false, MainForm? sharedWindowOwner = null, bool enableSessionPersistenceForQa = false, bool dailyYoutubeBudgetQa = false, string? sessionWindowId = null, BrowserSessionStore.Snapshot? restoredSession = null, bool youtubeAccountSyncSmoke = false, bool qaAllowNewWindowCreation = false, bool privateBrowsing = false, bool qaLinkContextMenuSmoke = false, bool qaPermissionSmoke = false, bool qaToolbarLayoutSmoke = false, bool qaYoutubeLeaseFlowSmoke = false, bool qaExtensionStartupSmoke = false, WebAppSpec? appSpec = null)
	{
		_dataRoot = dataRoot;
		_appearance = appearance;
		_appSpec = appSpec;
		_rules = rules;
		_privateBrowsing = privateBrowsing;
		_sharedWindowOwner = sharedWindowOwner?._sharedWindowOwner ?? sharedWindowOwner;
		_windowSessionId = sessionWindowId ?? Guid.NewGuid().ToString("N");
		_ownsSharedServices = _sharedWindowOwner == null;
		_ownsFocusFenseDnrController = _ownsSharedServices || privateBrowsing;
		_focusFenseDnrController = (_ownsFocusFenseDnrController ? new FocusFenseDnrController() : _sharedWindowOwner._focusFenseDnrController);
		if (_sharedWindowOwner == null)
		{
			_qaYoutubeLeaseFlowSmoke = qaYoutubeLeaseFlowSmoke;
			_qaYoutubeLeaseHandler = (qaYoutubeLeaseFlowSmoke ? new YoutubeLeaseQualificationSmokeHandler() : null);
			_youtubeBudgetSync = new YoutubeBudgetSyncClient(dataRoot, _qaYoutubeLeaseHandler);
			_webtoonBudgetSync = new WebtoonBudgetSyncClient(dataRoot);
			_controlServer = new ThreeFControlServer(this, dataRoot);
		}
		else
		{
			_youtubeBudgetSync = _sharedWindowOwner._youtubeBudgetSync;
			_qaYoutubeLeaseFlowSmoke = _sharedWindowOwner._qaYoutubeLeaseFlowSmoke;
			_qaYoutubeLeaseHandler = _sharedWindowOwner._qaYoutubeLeaseHandler;
			_webtoonBudgetSync = _sharedWindowOwner._webtoonBudgetSync;
			_controlServer = _sharedWindowOwner._controlServer;
			_sharedWindowOwner._childWindows.Add(this);
		}
		_rules.SetYoutubeStatsExemptTitleKeywords(_youtubeBudgetSync.StatisticsExemptTitleKeywords);
		_library = _sharedWindowOwner?._library ?? new BrowserLibraryStore(dataRoot);
		_downloadDirectory = Path.Combine(dataRoot, "Downloads");
		_theme = theme;
		_backgroundQaMode = backgroundQaMode;
		_qaAllowNewWindowCreation = qaAllowNewWindowCreation;
		_youtubeAccountSyncSmoke = youtubeAccountSyncSmoke;
		_qaLinkContextMenuSmoke = qaLinkContextMenuSmoke;
		_qaPermissionSmoke = qaPermissionSmoke;
		_qaToolbarLayoutSmoke = qaToolbarLayoutSmoke;
		_qaExtensionStartupSmoke = qaExtensionStartupSmoke;
		_dailyYoutubeBudgetQa = dailyYoutubeBudgetQa;
		_sessionPersistenceEnabled = !privateBrowsing && (!backgroundQaMode || enableSessionPersistenceForQa);
		if (privateBrowsing)
		{
			_privateRequestContext = new RequestContext(new RequestContextSettings
			{
				CachePath = string.Empty,
				PersistSessionCookies = false
			});
		}
		else
		{
			_sitePermissionStore = new SitePermissionStore(dataRoot);
		}
		if (!FocusFenseResultFilter.TryReload(out string status))
		{
			throw new InvalidDataException("FocusFense page module failed validation: " + status);
		}
		Program.QaLog("FocusFense page module startup loaded version=" + FocusFenseResultFilter.LoadedVersion + " sha256=" + FocusFenseResultFilter.LoadedHash);
		FocusFenseResultFilter.ModuleReloaded += OnPageFilterModuleReloaded;
		_filterModuleWatcher = new FileSystemWatcher(FocusFenseResultFilter.ModulePath)
		{
			Filter = "*",
			NotifyFilter = (NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite),
			EnableRaisingEvents = true
		};
		_filterModuleWatcher.Changed += OnFilterModuleFileChanged;
		_filterModuleWatcher.Created += OnFilterModuleFileChanged;
		_filterModuleWatcher.Renamed += OnFilterModuleFileRenamed;
		_filterModuleReloadTimer.Tick += ReloadFilterModule;
		if (!BrowserTabIntentModule.TryReload(out string status2))
		{
			throw new InvalidDataException("BrowserShell tab-intent module failed validation: " + status2);
		}
		Program.QaLog("BrowserShell tab-intent module startup loaded version=" + BrowserTabIntentModule.LoadedVersion + " sha256=" + BrowserTabIntentModule.LoadedHash);
		BrowserTabIntentModule.ModuleReloaded += OnTabIntentModuleReloaded;
		_tabIntentModuleWatcher = new FileSystemWatcher(BrowserTabIntentModule.ModulePath)
		{
			Filter = "*",
			NotifyFilter = (NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite),
			EnableRaisingEvents = true
		};
		_tabIntentModuleWatcher.Changed += OnTabIntentModuleFileChanged;
		_tabIntentModuleWatcher.Created += OnTabIntentModuleFileChanged;
		_tabIntentModuleWatcher.Renamed += OnTabIntentModuleFileRenamed;
		_tabIntentModuleReloadTimer.Tick += ReloadTabIntentModule;
		Text = (privateBrowsing ? "3F Browser · Private" : "3F Browser");
		base.AutoScaleMode = AutoScaleMode.Dpi;
		MinimumSize = new Size(760, 520);
		base.Size = new Size(1480, 960);
		base.StartPosition = FormStartPosition.CenterScreen;
		BackColor = _theme.Canvas;
		Font = new Font(_theme.FontFamily, _theme.FontSize);
		base.FormBorderStyle = FormBorderStyle.None;
		if (_backgroundQaMode)
		{
			base.ShowInTaskbar = false;
			base.Opacity = 0.0;
		}
		SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
		BuildChrome();
		_theme.ThemeChanged += ApplyTheme;
		_rules.StatusChanged += OnFocusFenseStatusChanged;
		_controlServer.StatusChanged += SetRuleStatus;
		_sessionSaveTimer.Tick += delegate
		{
			SaveSessionSnapshot();
		};
		_sharedBudgetSyncTimer.Tick += delegate
		{
			SyncSharedViewingBudgetsAsync();
			ReapStaleAgentTabs();
		};
		base.Shown += delegate
		{
			if (_tabRow != null && !_tabRow.IsDisposed)
			{
				LayoutTabStrip(_tabRow);
				BeginInvoke(new Action(delegate
				{
					if (!base.IsDisposed && _tabRow != null && !_tabRow.IsDisposed)
					{
						LayoutTabStrip(_tabRow);
						_tabs.Invalidate(invalidateChildren: true);
					}
				}));
			}
			if (_ownsSharedServices || _privateBrowsing)
			{
				EnsureFocusFenseDnrControlTab();
			}
			foreach (BrowserTab item in _browserTabs.ToArray())
			{
				EnsureBackgroundTabInitialized(item);
			}
			if (_ownsSharedServices)
			{
				foreach (MainForm item in _restoredWindowsToShow)
				{
					if (!item.IsDisposed && !item.Visible)
					{
						item.Show();
					}
				}
				_restoredWindowsToShow.Clear();
				if (!_backgroundQaMode)
				{
					ThreeFAutoUpdater.StartBackgroundCheck(this);
					Activate();
				}
			}
			if (_ownsSharedServices && !_backgroundQaMode)
			{
				_sharedBudgetSyncTimer.Start();
				SyncSharedViewingBudgetsAsync(force: true);
				if (_savedAiAsideOpen && !_aiAsidePanel.Visible)
				{
					BeginInvoke(delegate
					{
						if (!base.IsDisposed && !_aiAsidePanel.Visible)
						{
							OpenOnlyChatAi();
						}
					});
				}
			}
		};
		base.Activated += delegate
		{
			if (!(_sharedWindowOwner ?? this)._applicationShutdownRequested && !_privateBrowsing)
			{
				BrowserWindowSessionStore.SetActiveWindow(_dataRoot, _windowSessionId);
			}
		};
		RestoreSessionOrOpen(initialUrl, restoredSession);
		if (enableOnlyChatBridgeForQa || !backgroundQaMode)
		{
			_controlServer.EnableForOnlyChat(null);
		}
		ApplyTheme();
	}

	private bool _isMovingOrSizing;

	protected override void WndProc(ref Message message)
	{
		if (message.Msg == 0x0014 && _isMovingOrSizing) // WM_ERASEBKGND
		{
			message.Result = new IntPtr(1);
			return;
		}
		if (message.Msg == 0x0231) // WM_ENTERSIZEMOVE
		{
			if (!_isMovingOrSizing)
			{
				_isMovingOrSizing = true;
				_layout.SuspendLayout();
				try
				{
					_active?.Browser?.GetBrowserHost()?.NotifyMoveOrResizeStarted();
				}
				catch
				{
				}
			}
		}
		else if (message.Msg == 0x0232) // WM_EXITSIZEMOVE
		{
			if (_isMovingOrSizing)
			{
				_isMovingOrSizing = false;
				_layout.ResumeLayout(performLayout: true);
				if (_tabRow != null && !_tabRow.IsDisposed)
				{
					LayoutTabStrip(_tabRow);
				}
			}
		}
		if (message.Msg == 132 && !_chromeFullscreen && base.WindowState != FormWindowState.Maximized && GetWindowRect(base.Handle, out var rect))
		{
			short num = (short)message.LParam;
			short num2 = (short)((long)message.LParam >> 16);
			int num3 = Math.Max(6, (int)Math.Round((double)(8 * base.DeviceDpi) / 96.0));
			bool num4 = num >= rect.Left && num < rect.Left + num3;
			bool flag = num < rect.Right && num >= rect.Right - num3;
			bool flag2 = num2 >= rect.Top && num2 < rect.Top + num3;
			bool flag3 = num2 < rect.Bottom && num2 >= rect.Bottom - num3;
			int num5 = (num4 ? (flag2 ? 13 : ((!flag3) ? 10 : 16)) : (flag2 ? ((!flag) ? 12 : 14) : (flag ? ((!flag3) ? 11 : 17) : (flag3 ? 15 : 0))));
			int num6 = num5;
			if (num6 != 0)
			{
				message.Result = num6;
				return;
			}
		}
		if (message.Msg == 132 && !_chromeFullscreen && (base.WindowState == FormWindowState.Normal || base.WindowState == FormWindowState.Maximized))
		{
			short x = (short)message.LParam;
			short y = (short)((long)message.LParam >> 16);
			if (IsTabRowCaptionPoint(new Point(x, y)))
			{
				message.Result = 2;
				return;
			}
		}
		base.WndProc(ref message);
	}

	private bool IsTabRowCaptionPoint(Point screenPoint)
	{
		Panel tabRow = _tabRow;
		if (tabRow == null || !tabRow.IsHandleCreated || !tabRow.Visible)
		{
			return false;
		}
		Point rowPoint = tabRow.PointToClient(screenPoint);
		if (!tabRow.ClientRectangle.Contains(rowPoint))
		{
			return false;
		}
		foreach (Control control in tabRow.Controls)
		{
			if (control.Visible && control.Bounds.Contains(rowPoint))
			{
				return false;
			}
		}
		return true;
	}

	private int GetQaWindowHitTest(Point screenPoint)
	{
		int value = (ushort)(short)screenPoint.X | ((ushort)(short)screenPoint.Y << 16);
		Message m = Message.Create(base.Handle, 132, IntPtr.Zero, new IntPtr(value));
		WndProc(ref m);
		return ((IntPtr)m.Result).ToInt32();
	}

	protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
	{
		if ((keyData & Keys.KeyCode) == Keys.ProcessKey)
		{
			return base.ProcessCmdKey(ref msg, keyData);
		}
		if (keyData == (Keys.Control | Keys.V) && _aiAsidePanel.Visible && _aiAsideBrowser != null && (_aiAsideBrowser.ContainsFocus || _aiAsidePanel.ContainsFocus))
		{
			if (Clipboard.ContainsFileDropList())
			{
				System.Collections.Specialized.StringCollection files = Clipboard.GetFileDropList();
				if (files != null && files.Count > 0)
				{
					HandleAiAsideFileDropPaste(files);
					return true;
				}
			}
			if (Clipboard.ContainsImage())
			{
				SaveAiAsideClipboardImageHint();
			}
			return false;
		}
		if (!HandleBrowserShortcut(keyData))
		{
			return base.ProcessCmdKey(ref msg, keyData);
		}
		return true;
	}

	private bool DispatchCefShortcut(Keys keyData)
	{
		Program.QaLog($"CEF shortcut dispatch begin key={keyData} fullscreen={_appFullscreen}/{_pageFullscreen} loading={(_active?.Browser?.IsLoading).GetValueOrDefault()}");
		if (keyData == Keys.Escape && !_pageFullscreen && !_appFullscreen && !(_active?.Browser?.IsLoading).GetValueOrDefault())
		{
			return false;
		}
		if (base.IsDisposed || !base.IsHandleCreated)
		{
			return false;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (base.IsDisposed)
				{
					return;
				}
				try
				{
					Program.QaLog($"CEF shortcut dispatch execute key={keyData} handled={HandleBrowserShortcut(keyData)}");
				}
				catch (Exception ex2)
				{
					Program.QaLog($"CEF shortcut dispatch failed key={keyData} type={ex2.GetType().Name} message={ex2.Message}");
				}
			});
			return true;
		}
		catch (InvalidOperationException)
		{
			return false;
		}
	}

	private bool HandleBrowserShortcut(Keys keyData)
	{
		bool flag = (keyData & Keys.Control) != 0;
		bool flag2 = (keyData & Keys.Shift) != 0;
		Keys keys = keyData & Keys.KeyCode;
		if (BrowserShortcutRouter.TryGetZoomDelta(keyData, out double zoomDelta))
		{
			ChangeZoom(zoomDelta);
			return true;
		}
		if (_appSpec != null)
		{
			if (keys == Keys.F12 || (flag && flag2 && (keys == Keys.I || keys == Keys.J || keys == Keys.C || keys == Keys.N || keys == Keys.T)) || (flag && !flag2 && (keys == Keys.T || keys == Keys.N || keys == Keys.L || keys == Keys.E || keys == Keys.U || keys == Keys.F6)))
			{
				return true;
			}
		}
		if (!BrowserShortcutRouter.IsRouted(keyData))
		{
			return false;
		}
		if (keys == Keys.Escape && !flag && !flag2)
		{
			if (_pageFullscreen)
			{
				_appFullscreen = false;
				_active?.Browser?.ExecuteScriptAsync("(() => { if (document.fullscreenElement) document.exitFullscreen?.(); else if (document.webkitFullscreenElement) document.webkitExitFullscreen?.(); })()", "3f://exit-page-fullscreen.js", 1);
				ApplyFullscreenState();
				return true;
			}
			if (_appFullscreen)
			{
				_appFullscreen = false;
				ApplyFullscreenState();
				return true;
			}
			BrowserTab? active = _active;
			if (active != null && (active.Browser?.IsLoading).GetValueOrDefault())
			{
				_active.Browser.GetBrowser()?.StopLoad();
				return true;
			}
			return false;
		}
		if (keys == Keys.F11 && !flag && !flag2)
		{
			_appFullscreen = !_appFullscreen;
			ApplyFullscreenState();
			return true;
		}
		if (keys == Keys.F5 && !flag)
		{
			_active?.Browser?.Reload();
			return true;
		}
		if (flag && !flag2 && (keys == Keys.L || keys == Keys.E || keys == Keys.F6))
		{
			_address.Focus();
			_address.SelectAll();
			return true;
		}
		if (flag && !flag2 && keys == Keys.T)
		{
			AddTab();
			return true;
		}
		if (flag && flag2 && keys == Keys.T)
		{
			if (_recentlyClosedTabs.TryPop(out string result))
			{
				AddTab(result);
			}
			else
			{
				AddTab();
			}
			return true;
		}
		if (flag && !flag2 && keys == Keys.N)
		{
			OpenNewBrowserWindow();
			return true;
		}
		if (flag && flag2 && keys == Keys.N)
		{
			OpenPrivateBrowserWindow();
			return true;
		}
		if (flag && !flag2 && keys == Keys.W)
		{
			BrowserTab active2 = _active;
			if (active2 != null && !active2.AgentOwned)
			{
				CloseTab(active2);
				return true;
			}
			return _active?.AgentOwned ?? false;
		}
		if (flag && flag2 && keys == Keys.W)
		{
			CloseWindowIndividually();
			return true;
		}
		if (flag && flag2 && keys == Keys.Q)
		{
			RequestApplicationExit();
			return true;
		}
		if (keys == Keys.R && flag)
		{
			if (flag2)
			{
				_active?.Browser?.GetBrowser()?.Reload(ignoreCache: true);
			}
			else
			{
				_active?.Browser?.Reload();
			}
			return true;
		}
		if (flag && !flag2 && keys == Keys.F)
		{
			FindInPage();
			return true;
		}
		if (flag && !flag2 && (keys == Keys.H || keys == Keys.Y))
		{
			ShowHistory();
			return true;
		}
		if (flag && !flag2 && keys == Keys.D)
		{
			BrowserTab active3 = _active;
			if (active3 != null && !active3.AgentOwned)
			{
				_library.AddBookmark(active3.Title, active3.Browser?.Address);
				RefreshBookmarksBar();
				_status.Text = "Bookmark saved";
			}
			return true;
		}
		if (flag && !flag2 && keys == Keys.J)
		{
			using (DownloadsDialog downloadsDialog = new DownloadsDialog(_downloadDirectory))
			{
				downloadsDialog.ShowDialog(this);
				return true;
			}
		}
		if (flag && !flag2 && keys == Keys.P)
		{
			_active?.Browser?.GetBrowser()?.GetHost()?.Print();
			return true;
		}
		if (flag && flag2 && keys == Keys.A)
		{
			ShowExtensions();
			return true;
		}
		if (flag && keys == Keys.Tab)
		{
			CycleUserTab((!flag2) ? 1 : (-1));
			return true;
		}
		if (flag && !flag2 && keys >= Keys.D1 && keys <= Keys.D9)
		{
			ActivateUserTabByIndex((int)(keys - 49));
			return true;
		}
		if (flag && !flag2 && keys >= Keys.NumPad1 && keys <= Keys.NumPad9)
		{
			ActivateUserTabByIndex((int)(keys - 97));
			return true;
		}
		bool flag3 = flag && !flag2;
		if (flag3)
		{
			bool flag4 = ((keys == Keys.D0 || keys == Keys.NumPad0) ? true : false);
			flag3 = flag4;
		}
		if (flag3)
		{
			_active?.Browser?.GetBrowser()?.GetHost()?.SetZoomLevel(0.0);
			return true;
		}
		switch (keyData)
		{
		case Keys.Left | Keys.Alt:
			NavigateBackActive();
			return true;
		case Keys.Right | Keys.Alt:
			NavigateForwardActive();
			return true;
		default:
			return false;
		}
	}

	private void CycleUserTab(int delta)
	{
		BrowserTab[] array = _browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ToArray();
		if (array.Length != 0)
		{
			int num = Array.IndexOf<BrowserTab>(array, _active);
			ActivateTab(array[(num + delta + array.Length) % array.Length]);
		}
	}

	private void ActivateUserTabByIndex(int index)
	{
		BrowserTab[] array = _browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ToArray();
		if (array.Length != 0)
		{
			ActivateTab(array[Math.Min(index, array.Length - 1)]);
		}
	}

	private void ApplyFullscreenState()
	{
		bool flag = _appFullscreen || _pageFullscreen;
		if (flag == _chromeFullscreen || base.IsDisposed)
		{
			return;
		}
		if (flag)
		{
			_savedFullscreenBorderStyle = base.FormBorderStyle;
			_savedFullscreenWindowState = base.WindowState;
			_savedFullscreenBounds = base.Bounds;
			_savedFullscreenRowHeights = (from RowStyle row in _layout.RowStyles
				select (int)row.Height).ToArray();
			_savedFullscreenRailWidth = _layout.ColumnStyles[0].Width;
			_savedFullscreenLayoutPadding = _layout.Padding;
			_savedFullscreenStatusVisible = _status.Visible;
			_chromeFullscreen = true;
			base.WindowState = FormWindowState.Normal;
			base.FormBorderStyle = FormBorderStyle.None;
			base.Bounds = Screen.FromControl(this).Bounds;
			_layout.SuspendLayout();
			for (int i = 0; i < _layout.RowStyles.Count; i++)
			{
				_layout.RowStyles[i].Height = ((i == 3) ? 100 : 0);
			}
			_layout.RowStyles[3].SizeType = SizeType.Percent;
			_layout.ColumnStyles[0].Width = 0f;
			_layout.Padding = Padding.Empty;
			_status.Visible = false;
			_layout.ResumeLayout(performLayout: true);
			return;
		}
		_chromeFullscreen = false;
		_layout.SuspendLayout();
		int[] savedFullscreenRowHeights = _savedFullscreenRowHeights;
		if (savedFullscreenRowHeights != null)
		{
			for (int j = 0; j < Math.Min(savedFullscreenRowHeights.Length, _layout.RowStyles.Count); j++)
			{
				_layout.RowStyles[j].SizeType = ((j != 3) ? SizeType.Absolute : SizeType.Percent);
				_layout.RowStyles[j].Height = savedFullscreenRowHeights[j];
			}
		}
		_layout.ColumnStyles[0].Width = _savedFullscreenRailWidth;
		_layout.Padding = _savedFullscreenLayoutPadding;
		_status.Visible = false;
		base.FormBorderStyle = _savedFullscreenBorderStyle;
		base.Bounds = _savedFullscreenBounds;
		if (_savedFullscreenWindowState == FormWindowState.Maximized)
		{
			base.WindowState = FormWindowState.Maximized;
		}
		_layout.ResumeLayout(performLayout: true);
		_savedFullscreenRowHeights = null;
	}

	private void BuildChrome()
	{
		_layout.Dock = DockStyle.Fill;
		_layout.Margin = Padding.Empty;
		_layout.Padding = new Padding(1, 0, 1, 1);
		_layout.ColumnCount = 2;
		_layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48f));
		_layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		_layout.RowCount = 4;
		_layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
		_layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
		_layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35f));
		_layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		base.Controls.Add(_layout);
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			Dock = DockStyle.Fill,
			FlowDirection = FlowDirection.TopDown,
			WrapContents = false,
			Padding = new Padding(5, 7, 4, 4),
			BackColor = Color.Transparent
		};
		AddGlyph(flowLayoutPanel, "▤", "Toggle side panel", delegate
		{
			_showRail = !_showRail;
			_layout.ColumnStyles[0].Width = (_showRail ? 48 : 0);
		});
		AddGlyph(flowLayoutPanel, "☆", "Bookmarks", ShowBookmarks);
		AddGlyph(flowLayoutPanel, "◷", "History", ShowHistory);
		AddGlyph(flowLayoutPanel, "⊘", "와일드카드 차단하기", () =>
		{
			ShowWildcardBlockDialog();
		});
		AddGlyph(flowLayoutPanel, "✦", "Only Chat", delegate
		{
			OpenOnlyChat();
		});
		AddGlyph(flowLayoutPanel, "⚙", "Appearance", OpenAppearance);
		_layout.Controls.Add(flowLayoutPanel, 0, 0);
		_layout.SetRowSpan(flowLayoutPanel, 4);
		CaptionDragPanel.AttachDragSurface(flowLayoutPanel);
		if (_appSpec != null)
		{
			_layout.ColumnStyles[0].Width = 0f;
			flowLayoutPanel.Visible = false;
			Text = $"{_appSpec.Name} — 3F App";
			try
			{
				if (!string.IsNullOrWhiteSpace(_appSpec.IconPath) && File.Exists(_appSpec.IconPath))
				{
					Icon = new Icon(_appSpec.IconPath);
				}
			}
			catch
			{
			}
		}
		Panel obj = new CaptionDragPanel
		{
			Dock = DockStyle.Fill,
			Padding = new Padding(8, 0, 8, 0)
		};
		Panel panel = obj;
		_tabRow = obj;
		Panel tabRow = panel;
		_tabs.Dock = DockStyle.None;
		_tabs.WrapContents = false;
		_tabs.AutoScroll = false;
		_tabs.Margin = Padding.Empty;
		_tabs.FlowDirection = FlowDirection.LeftToRight;
		_newTabButton.Text = "+";
		_newTabButton.Width = 38;
		_newTabButton.Height = 34;
		_newTabButton.FlatStyle = FlatStyle.Flat;
		_newTabButton.FlatAppearance.BorderSize = 0;
		_newTabButton.Font = new Font("Segoe UI", 15f);
		_newTabButton.Margin = new Padding(3, 0, 0, 0);
		_newTabButton.BackColor = Color.Transparent;
		_newTabButton.ForeColor = BrowserDesignTokens.Current.Muted;
		_newTabButton.Cursor = Cursors.Hand;
		_newTabButton.AccessibleName = "New tab";
		new ToolTip().SetToolTip(_newTabButton, "New tab (Ctrl+T)");
		_newTabButton.Click += delegate
		{
			AddTab();
		};
		ConfigureWindowButton(_minimizeWindowButton, "—", "Minimize window", delegate
		{
			base.WindowState = FormWindowState.Minimized;
		});
		ConfigureWindowButton(_maximizeWindowButton, "□", "Maximize window", ToggleMaximizedState);
		ConfigureWindowButton(_closeWindowButton, "×", "Close window", base.Close);
		_closeWindowButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(196, 43, 28);
		_closeWindowButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(160, 35, 24);
		_windowControls.FlowDirection = FlowDirection.LeftToRight;
		_windowControls.WrapContents = false;
		_windowControls.Margin = Padding.Empty;
		_windowControls.Padding = Padding.Empty;
		_windowControls.BackColor = Color.Transparent;
		_windowControls.Controls.Add(_minimizeWindowButton);
		_windowControls.Controls.Add(_maximizeWindowButton);
		_windowControls.Controls.Add(_closeWindowButton);
		float num = Math.Max(1f, (float)base.DeviceDpi / 96f);
		int num2 = Math.Max(18, (int)Math.Ceiling((float)SystemInformation.HorizontalScrollBarHeight / num));
		int num3 = _newTabButton.Height + num2 + 8;
		_layout.RowStyles[0].Height = Math.Max(num3, Math.Max(_layout.RowStyles[0].Height, _windowControls.Controls.Cast<Control>().Max((Control control) => control.PreferredSize.Height + control.Margin.Vertical)));
		if (_appSpec != null)
		{
			_tabs.Visible = false;
			_newTabButton.Visible = false;
			_toolbar.Visible = false;
			_bookmarks.Visible = false;
			_layout.RowStyles[0].Height = 36f;
			_layout.RowStyles[1].Height = 0f;
			_layout.RowStyles[2].Height = 0f;
			Label appTitleLabel = new Label
			{
				Text = $"  {_appSpec.Name}  ·  3F App (잠금 모드)",
				Dock = DockStyle.Left,
				AutoSize = true,
				ForeColor = BrowserDesignTokens.Current.Text,
				BackColor = Color.Transparent,
				Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
				TextAlign = ContentAlignment.MiddleLeft,
				Padding = new Padding(4, 8, 8, 0)
			};
			CaptionDragPanel.AttachDragSurface(appTitleLabel);
			tabRow.Controls.Add(appTitleLabel);
		}
		tabRow.Controls.Add(_tabs);
		tabRow.Controls.Add(_newTabButton);
		tabRow.Controls.Add(_windowControls);
		tabRow.Resize += delegate
		{
			LayoutTabStrip(tabRow);
		};
		_layout.Controls.Add(tabRow, 1, 0);
		CaptionDragPanel.AttachDragSurface(_tabs);
		CaptionDragPanel.AttachDragSurface(_windowControls);
		CaptionDragPanel.AttachDragSurface(_toolbar);
		CaptionDragPanel.AttachDragSurface(_layout);
		LayoutTabStrip(tabRow);
		base.SizeChanged += delegate
		{
			UpdateMaximizeButton();
		};
		BufferedTableLayoutPanel toolbar = _toolbar;
		toolbar.Dock = DockStyle.Fill;
		toolbar.ColumnCount = 10;
		toolbar.RowCount = 1;
		toolbar.Padding = new Padding(8, 4, 8, 5);
		toolbar.BackColor = BrowserDesignTokens.Current.Canvas;
		toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 38f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 38f));
		toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36f));
		Button button = IconButton("‹", "Back (Alt+Left)");
		button.Click += delegate
		{
			NavigateBackActive();
		};
		Button button2 = IconButton("›", "Forward (Alt+Right)");
		button2.Click += delegate
		{
			NavigateForwardActive();
		};
		Button button3 = IconButton("↻", "Reload (Ctrl+R / F5)");
		button3.Click += delegate
		{
			_active?.Browser?.Reload();
		};
		Button button4 = IconButton("×", "Stop loading (Esc)");
		button4.Click += delegate
		{
			_active?.Browser?.GetBrowser()?.StopLoad();
		};
		toolbar.Controls.Add(button, 0, 0);
		toolbar.Controls.Add(button2, 1, 0);
		toolbar.Controls.Add(button3, 2, 0);
		toolbar.Controls.Add(button4, 3, 0);
		AddressBarFrame addressFrame = _addressFrame;
		addressFrame.Dock = DockStyle.Fill;
		addressFrame.Margin = new Padding(5, 0, 5, 0);
		addressFrame.Padding = new Padding(10, 5, 10, 4);
		addressFrame.BorderColor = BrowserDesignTokens.Current.Border;
		_address.BorderStyle = BorderStyle.None;
		_address.Dock = DockStyle.Fill;
		_address.Margin = new Padding(0);
		_address.Font = new Font(BrowserDesignTokens.Current.FontFamily, 11f);
		_address.TextAlign = HorizontalAlignment.Left;
		_address.PlaceholderText = "Search or enter address";
		_address.KeyDown += AddressKeyDown;
		_address.MouseDown += delegate(object? _, MouseEventArgs e)
		{
			_addressSelectOnNextMouseUp = AddressBarClickBehavior.ShouldSelectAll(e.Button == MouseButtons.Left, _address.Text);
		};
		_address.MouseUp += delegate(object? _, MouseEventArgs e)
		{
			if (AddressBarClickBehavior.ShouldSelectAllAfterMouseUp(e.Button == MouseButtons.Left, _addressSelectOnNextMouseUp, _address.SelectionLength, _address.TextLength))
			{
				_addressSelectOnNextMouseUp = false;
				_address.SelectAll();
			}
		};
		_address.Leave += delegate
		{
			SyncAddressFromActiveTab();
		};
		addressFrame.Controls.Add(_address);
		toolbar.Controls.Add(addressFrame, 4, 0);
		Button button5 = IconButton("♧", "Extensions (Ctrl+Shift+A)");
		button5.Click += delegate
		{
			ShowExtensions();
		};
		toolbar.Controls.Add(button5, 5, 0);
		Button button6 = IconButton("◉", "Only Chat plugin panel");
		button6.Click += delegate
		{
			OpenOnlyChat();
		};
		toolbar.Controls.Add(button6, 6, 0);
		Button menu = IconButton("☰", "Main menu");
		menu.Click += delegate
		{
			ShowMainMenu(menu);
		};
		toolbar.Controls.Add(menu, 7, 0);
		Button button7 = IconButton("AI", "Open Only Chat AI");
		button7.Font = new Font("Segoe UI Semibold", 9.5f);
		button7.AccessibleName = "Open Only Chat AI";
		button7.Click += delegate
		{
			OpenOnlyChatAi();
		};
		toolbar.Controls.Add(button7, 8, 0);
		_nightModeButton = IconButton(_appearance.NightMode ? "☀" : "🌙", "밤 모드 켜기/끄기");
		_nightModeButton.Click += delegate
		{
			ToggleNightMode();
		};
		toolbar.Controls.Add(_nightModeButton, 9, 0);
		_layout.Controls.Add(toolbar, 1, 1);
		Panel panel2 = new Panel
		{
			Dock = DockStyle.Fill,
			Padding = new Padding(9, 2, 9, 2)
		};
		_bookmarks.Dock = DockStyle.Fill;
		_bookmarks.WrapContents = false;
		_bookmarks.AutoScroll = true;
		_bookmarks.Visible = _showBookmarks;
		RefreshBookmarksBar();
		panel2.Controls.Add(_bookmarks);
		_layout.Controls.Add(panel2, 1, 2);
		_content.Dock = DockStyle.Fill;
		_content.Margin = Padding.Empty;
		_content.Padding = Padding.Empty;
		_workspaceHost.Dock = DockStyle.Fill;
		_workspaceHost.Margin = Padding.Empty;
		_workspaceHost.Padding = Padding.Empty;
		InitializeAiAsidePanel();
		_workspaceHost.Controls.Add(_content);
		_workspaceHost.Controls.Add(_aiAsideSplitter);
		_workspaceHost.Controls.Add(_aiAsidePanel);
		_layout.Controls.Add(_workspaceHost, 1, 3);
		_status.Text = "3F · preparing";
		_status.Dock = DockStyle.Bottom;
		_status.Height = 22;
		_status.TextAlign = ContentAlignment.MiddleLeft;
		_status.Padding = new Padding(8, 0, 0, 0);
		_status.Visible = false;
		base.Controls.Add(_status);
		_status.BringToFront();
	}

	internal async Task RunToolbarLayoutSmokeAsync(Action<string> report)
	{
		Action<string> report2 = report;
		if (!_qaToolbarLayoutSmoke || !_backgroundQaMode || base.IsDisposed)
		{
			throw new InvalidOperationException("Toolbar layout smoke requires its isolated no-activate QA mode.");
		}
		(int, int, int)[] source = new(int, int, int)[4]
		{
			(96, 38, 16),
			(120, 48, 20),
			(144, 57, 24),
			(192, 76, 32)
		};
		bool flag = source.All(((int Dpi, int AddButtonWidth, int RightDragGap) testCase) => ScaleChromeMetricForDpi(38, testCase.Dpi) == testCase.AddButtonWidth && ScaleChromeMetricForDpi(16, testCase.Dpi) == testCase.RightDragGap);
		report2($"toolbar-dpi-metric-arithmetic passed={flag} cases={string.Join(';', source.Select(((int Dpi, int AddButtonWidth, int RightDragGap) testCase) => $"{testCase.Dpi}:{ScaleChromeMetricForDpi(38, testCase.Dpi)}/{ScaleChromeMetricForDpi(16, testCase.Dpi)}"))}");
		if (!flag)
		{
			throw new InvalidOperationException("DPI-scaled tab-row metrics did not match expected logical dimensions.");
		}
		AddTab(null, activate: false);
		AddTab(null, activate: false);
		for (int i = 0; i < 8; i++)
		{
			AddTab(null, activate: false);
		}
		await Task.Delay(250);
		Panel tabRow = (_tabs.Parent as Panel) ?? throw new InvalidOperationException("Tab strip has no row container.");
		bool flag2 = base.FormBorderStyle == FormBorderStyle.None;
		bool flag3 = _newTabButton.Parent == tabRow && _windowControls.Parent == tabRow && _windowControls.Controls.Contains(_minimizeWindowButton) && _windowControls.Controls.Contains(_maximizeWindowButton) && _windowControls.Controls.Contains(_closeWindowButton);
		bool flag4 = (from Control control in _windowControls.Controls
			orderby control.Left
			select control.AccessibleName).SequenceEqual<string>(new string[3] { "Minimize window", "Maximize window", "Close window" });
		report2($"tab-row-chrome borderless={flag2} sharedRow={flag3} windowControls={_windowControls.Controls.Count} expectedButtonOrder={flag4}");
		if (!flag2 || !flag3 || _windowControls.Controls.Count != 3 || !flag4)
		{
			throw new InvalidOperationException("Native title bar was not replaced by one complete tab-row chrome.");
		}
		Size[] sizes = new Size[4]
		{
			new Size(1280, 800),
			new Size(960, 720),
			new Size(800, 560),
			MinimumSize
		};
		Size[] array = sizes;
		for (int j = 0; j < array.Length; j++)
		{
			Size size = (base.Size = array[j]);
			PerformLayout();
			_layout.PerformLayout();
			tabRow.PerformLayout();
			LayoutTabStrip(tabRow);
			await Task.Delay(40);
			bool flag5 = _newTabButton.Visible && _newTabButton.Width >= 30 && tabRow.ClientRectangle.Contains(_newTabButton.Bounds);
			bool flag6 = _tabs.Visible && _tabs.Width > 0 && _tabs.Height > 0;
			bool flag7 = _tabs.Controls.Cast<Control>().All((Control control) => control.Top >= _tabs.ClientRectangle.Top && control.Bottom <= _tabs.ClientRectangle.Bottom);
			bool visible = _tabs.HorizontalScroll.Visible;
			bool flag8 = tabRow.ClientRectangle.Contains(_tabs.Bounds) && tabRow.ClientRectangle.Contains(_newTabButton.Bounds) && tabRow.ClientRectangle.Contains(_windowControls.Bounds);
			bool flag9 = !_tabs.Bounds.IntersectsWith(_newTabButton.Bounds) && !_newTabButton.Bounds.IntersectsWith(_windowControls.Bounds) && !_tabs.Bounds.IntersectsWith(_windowControls.Bounds);
			int num = _tabs.Height - _tabs.ClientSize.Height;
			bool flag10 = visible && num > 0 && _tabs.Controls.Cast<Control>().All((Control control) => control.Bottom <= _tabs.ClientRectangle.Bottom);
			bool num2 = _tabs.Controls.Cast<Control>().Sum((Control control) => control.Width + control.Margin.Horizontal) <= _tabs.Width;
			Control control2 = _tabs.Controls.Cast<Control>().LastOrDefault();
			int num3 = ((control2 == null) ? (-1) : (_newTabButton.Left - (_tabs.Left + control2.Right)));
			bool flag11 = !num2 || (num3 >= 0 && num3 <= 12);
			bool flag12 = _windowControls.Visible && tabRow.ClientRectangle.Contains(_windowControls.Bounds) && _windowControls.Controls.Cast<Control>().All((Control control) => control.Visible && _windowControls.ClientRectangle.Contains(control.Bounds));
			int num4 = _tabs.Left - tabRow.ClientRectangle.Left;
			int num5 = _windowControls.Left - _newTabButton.Right;
			bool flag13 = num4 >= 6 && num5 >= 6;
			Point screenPoint = tabRow.PointToScreen(new Point(tabRow.ClientRectangle.Left + num4 / 2, Math.Max(10, tabRow.ClientSize.Height / 2)));
			Point screenPoint2 = tabRow.PointToScreen(new Point(_newTabButton.Right + num5 / 2, Math.Max(10, tabRow.ClientSize.Height / 2)));
			Point screenPoint3 = tabRow.PointToScreen(new Point(_tabs.Left + Math.Min(20, Math.Max(1, _tabs.Width / 2)), Math.Max(10, tabRow.ClientSize.Height / 2)));
			Point screenPoint4 = tabRow.PointToScreen(new Point(_newTabButton.Left + Math.Max(1, _newTabButton.Width / 2), _newTabButton.Top + Math.Max(1, _newTabButton.Height / 2)));
			int qaWindowHitTest = GetQaWindowHitTest(screenPoint);
			int qaWindowHitTest2 = GetQaWindowHitTest(screenPoint2);
			int qaWindowHitTest3 = GetQaWindowHitTest(screenPoint3);
			int qaWindowHitTest4 = GetQaWindowHitTest(screenPoint4);
			bool flag14 = num4 > 0 && qaWindowHitTest == 2;
			bool flag15 = num5 > 0 && qaWindowHitTest2 == 2;
			bool flag16 = qaWindowHitTest3 != 2;
			bool flag17 = qaWindowHitTest4 != 2;
			bool flag18 = _addressFrame.Visible && _addressFrame.Width >= 100 && _toolbar.Controls.Contains(_addressFrame) && _toolbar.ClientRectangle.Contains(_addressFrame.Bounds);
			bool flag19 = _toolbar.Controls.Cast<Control>().All((Control control) => control.Visible && _toolbar.ClientRectangle.Contains(control.Bounds));
			report2($"toolbar-layout size={size.Width}x{size.Height} deviceDpi={base.DeviceDpi} tabs={_tabs.Controls.Count} addButtonVisible={flag5} plusAdjacent={flag11} plusGap={num3} tabViewportVisible={flag6} tabViewportUsable={flag7} tabRowControlsFit={flag8} tabRowControlsSeparated={flag9} tabViewportClient={_tabs.ClientRectangle} horizontalTabsScrollable={visible} scrollBarReservedHeight={num} scrollBarBelowTabButtons={flag10} addressVisible={flag18} toolbarChildrenFit={flag19} windowControlsFit={flag12} windowControlsBounds={_windowControls.Bounds} windowControlsClient={_windowControls.ClientRectangle} buttonBounds={string.Join(";", from Control control in _windowControls.Controls
				select $"{control.AccessibleName}:{control.Bounds}")} leftDragGap={num4} rightDragGap={num5} leftCaptionHitTest={qaWindowHitTest} rightCaptionHitTest={qaWindowHitTest2} leftDragHit={flag14} rightDragHit={flag15} tabButtonHitTest={qaWindowHitTest3} newTabButtonHitTest={qaWindowHitTest4} tabClickAreaExcludedFromDrag={flag16} newTabClickAreaExcludedFromDrag={flag17} dragGapsReady={flag13} tabViewportWidth={_tabs.Width} addLeft={_newTabButton.Left} rowWidth={tabRow.ClientSize.Width}");
			if (!flag5 || !flag11 || !flag6 || !flag7 || !flag8 || !flag9 || !visible || !flag10 || !flag16 || !flag17 || !flag18 || !flag19 || !flag12 || !flag13 || !flag14 || !flag15)
			{
				throw new InvalidOperationException($"Browser chrome controls clipped at {size.Width}x{size.Height}.");
			}
		}
		BrowserTab[] userTabsBeforeSelection = _browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ToArray();
		if (userTabsBeforeSelection.Length < 10)
		{
			throw new InvalidOperationException("Multi-tab interaction QA requires at least ten user tabs.");
		}
		bool flag20 = userTabsBeforeSelection.All((BrowserTab tab) => !string.IsNullOrWhiteSpace(tab.Button.Text) && tab.Button.Text == tab.Title);
		report2($"tab-labels initialized={flag20} total={userTabsBeforeSelection.Length} empty={userTabsBeforeSelection.Count((BrowserTab tab) => string.IsNullOrWhiteSpace(tab.Button.Text))}");
		if (!flag20)
		{
			throw new InvalidOperationException("An inactive tab has no visible label before selection.");
		}
		BrowserTab browserTab = userTabsBeforeSelection[0];
		bool flag21 = _tabs.ClientRectangle.Contains(browserTab.Button.Bounds);
		report2($"first-tab-scroll fullyVisible={flag21} bounds={browserTab.Button.Bounds} viewport={_tabs.ClientRectangle}");
		if (!flag21)
		{
			throw new InvalidOperationException("The first tab is not fully visible before horizontal scrolling.");
		}
		SaveTabRowPreview("qa-tab-row-first-tabs.png");
		BrowserTab[] array2 = userTabsBeforeSelection.ToArray();
		BrowserTab active = _active;
		string[] array3 = array2.Select((BrowserTab tab, int index) => tab.LastSafeUrl = $"https://qa-tab-{index}.example.net/").ToArray();
		ExerciseTabDragHandlersForQa(browserTab, userTabsBeforeSelection[1]);
		bool flag22 = _browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ElementAt(1) == browserTab && _tabs.Controls.GetChildIndex(browserTab.Button) == 1 && _active == active;
		report2($"tab-reorder simulatedDrag={flag22} oldIndex=0 newIndex={_tabs.Controls.GetChildIndex(browserTab.Button)} activePreserved={_active == active}");
		if (!flag22)
		{
			throw new InvalidOperationException("Dragging a tab did not reorder the tab strip while preserving the active tab.");
		}
		SaveSessionSnapshot();
		BrowserWindowSessionStore.Window window2 = BrowserWindowSessionStore.Load(_dataRoot)?.Windows.FirstOrDefault((BrowserWindowSessionStore.Window window) => window.Id == _windowSessionId);
		string[] array4 = array3.ToArray();
		ref string reference = ref array4[0];
		ref string reference2 = ref array4[1];
		string text = array4[1];
		string text2 = array4[0];
		reference = text;
		reference2 = text2;
		int num6 = Array.FindIndex(_browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ToArray(), (BrowserTab tab) => tab == _active);
		bool flag23 = (object)window2 != null && window2.Session.Tabs.SequenceEqual<string>(array4) && window2.Session.ActiveIndex == num6;
		report2($"tab-reorder-session persisted={flag23} activeIndex={window2?.Session.ActiveIndex} expectedActiveIndex={num6}");
		if (!flag23)
		{
			throw new InvalidOperationException("The reordered tab order or active index was not persisted to the isolated session manifest.");
		}
		ExerciseTabDragHandlersForQa(browserTab, userTabsBeforeSelection[1]);
		if (!_browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).SequenceEqual(array2) || _tabs.Controls.GetChildIndex(browserTab.Button) != 0 || _active != active)
		{
			throw new InvalidOperationException("Dragging a tab back did not restore the original tab order.");
		}
		SaveSessionSnapshot();
		bool flag24 = (BrowserWindowSessionStore.Load(_dataRoot)?.Windows.FirstOrDefault((BrowserWindowSessionStore.Window window) => window.Id == _windowSessionId))?.Session.Tabs.SequenceEqual<string>(array3) ?? false;
		report2($"tab-reorder-session-restored persisted={flag24}");
		if (!flag24)
		{
			throw new InvalidOperationException("Restoring the original tab order did not persist to the isolated session manifest.");
		}
		BrowserTab browserTab2 = userTabsBeforeSelection[^1];
		_tabs.ScrollControlIntoView(browserTab2.Button);
		_tabs.PerformLayout();
		bool flag25 = _tabs.ClientRectangle.Contains(browserTab2.Button.Bounds);
		report2($"last-tab-scroll fullyVisible={flag25} bounds={browserTab2.Button.Bounds} viewport={_tabs.ClientRectangle}");
		if (!flag25)
		{
			throw new InvalidOperationException("The last tab is not reachable by horizontal scrolling.");
		}
		SaveTabRowPreview("qa-tab-row-last-tab.png");
		browserTab2.Button.PerformClick();
		bool flag26 = _active == browserTab2;
		report2($"tab-selection clickWorked={flag26} selectedTabActive={_active == browserTab2}");
		if (!flag26)
		{
			throw new InvalidOperationException("Clicking a tab did not activate it.");
		}
		BrowserTab browserTab3 = userTabsBeforeSelection[0];
		(browserTab3.Button.Controls.OfType<Button>().FirstOrDefault() ?? throw new InvalidOperationException("A user tab has no close button.")).PerformClick();
		bool flag27 = !_browserTabs.Contains(browserTab3) && !_tabs.Controls.Contains(browserTab3.Button) && _active == browserTab2 && !base.IsDisposed;
		report2($"tab-close clickWorked={flag27} activeTabPreserved={_active == browserTab2} windowPreserved={!base.IsDisposed}");
		if (!flag27)
		{
			throw new InvalidOperationException("Closing a background tab did not preserve the selected tab and window.");
		}
		int count = _tabs.Controls.Count;
		_newTabButton.PerformClick();
		bool flag28 = _tabs.Controls.Count == count + 1;
		report2($"new-tab-button clickWorked={flag28} tabsBefore={count} tabsAfter={_tabs.Controls.Count}");
		if (!flag28)
		{
			throw new InvalidOperationException("New Tab button click did not create a tab.");
		}
		_maximizeWindowButton.PerformClick();
		bool flag29 = base.WindowState == FormWindowState.Maximized && _maximizeWindowButton.Text == "❐";
		_maximizeWindowButton.PerformClick();
		bool flag30 = base.WindowState == FormWindowState.Normal && _maximizeWindowButton.Text == "□";
		_minimizeWindowButton.PerformClick();
		bool flag31 = base.WindowState == FormWindowState.Minimized;
		base.WindowState = FormWindowState.Normal;
		report2($"window-controls maximize={flag29} restore={flag30} minimize={flag31} closeVisible={_closeWindowButton.Visible} closeEnabled={_closeWindowButton.Enabled}");
		if (!flag29 || !flag30 || !flag31 || !_closeWindowButton.Visible || !_closeWindowButton.Enabled)
		{
			throw new InvalidOperationException("A tab-row window control did not respond correctly.");
		}
		int[] array5 = new int[2] { 20, 32 };
		foreach (int targetTabCount in array5)
		{
			while (_browserTabs.Count((BrowserTab tab) => !tab.AgentOwned) < targetTabCount)
			{
				AddTab(null, activate: false);
			}
			await Task.Delay(100);
			BrowserTab[] stressTabs = _browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ToArray();
			if (stressTabs.Length != targetTabCount)
			{
				throw new InvalidOperationException($"Expected {targetTabCount} user tabs, found {stressTabs.Length}.");
			}
			array = sizes;
			for (int k = 0; k < array.Length; k++)
			{
				Size size = (base.Size = array[k]);
				PerformLayout();
				_layout.PerformLayout();
				tabRow.PerformLayout();
				LayoutTabStrip(tabRow);
				await Task.Delay(30);
				bool flag32 = tabRow.ClientRectangle.Contains(_tabs.Bounds) && tabRow.ClientRectangle.Contains(_newTabButton.Bounds) && tabRow.ClientRectangle.Contains(_windowControls.Bounds);
				bool flag33 = !_tabs.Bounds.IntersectsWith(_newTabButton.Bounds) && !_newTabButton.Bounds.IntersectsWith(_windowControls.Bounds) && !_tabs.Bounds.IntersectsWith(_windowControls.Bounds);
				bool flag34 = _tabs.Controls.Cast<Control>().All((Control control) => control.Top >= _tabs.ClientRectangle.Top && control.Bottom <= _tabs.ClientRectangle.Bottom);
				bool flag35 = _tabs.HorizontalScroll.Visible && _tabs.Height > _tabs.ClientSize.Height && _tabs.Controls.Cast<Control>().All((Control control) => control.Bottom <= _tabs.ClientRectangle.Bottom);
				bool flag36 = _toolbar.Controls.Cast<Control>().All((Control control) => control.Visible && _toolbar.ClientRectangle.Contains(control.Bounds));
				bool flag37 = _windowControls.Controls.Cast<Control>().All((Control control) => control.Visible && _windowControls.ClientRectangle.Contains(control.Bounds));
				BrowserTab browserTab4 = stressTabs[0];
				BrowserTab browserTab5 = stressTabs[^1];
				_tabs.ScrollControlIntoView(browserTab4.Button);
				_tabs.PerformLayout();
				bool flag38 = _tabs.ClientRectangle.Contains(browserTab4.Button.Bounds);
				_tabs.ScrollControlIntoView(browserTab5.Button);
				_tabs.PerformLayout();
				bool flag39 = _tabs.ClientRectangle.Contains(browserTab5.Button.Bounds);
				bool flag40 = _tabs.HorizontalScroll.Visible && stressTabs.Sum((BrowserTab tab) => tab.Button.Width + tab.Button.Margin.Horizontal) > _tabs.ClientSize.Width;
				report2($"toolbar-layout-stress size={size.Width}x{size.Height} deviceDpi={base.DeviceDpi} tabs={targetTabCount} horizontalScroll={_tabs.HorizontalScroll.Visible} overflowMatchesScroll={flag40} firstReachable={flag38} lastReachable={flag39} tabsInsideViewport={flag34} scrollbarSeparateBand={flag35} rowChildrenFit={flag32} controlsSeparated={flag33} toolbarFits={flag36} windowControlsFit={flag37}");
				if (base.DeviceDpi <= 96 && (!flag40 || !flag38 || !flag39 || !flag34 || !flag35 || !flag32 || !flag33 || !flag36 || !flag37))
				{
					throw new InvalidOperationException($"Multi-tab layout failed at {targetTabCount} tabs and {size.Width}x{size.Height}.");
				}
			}
		}
		void SaveTabRowPreview(string name)
		{
			using Bitmap bitmap = new Bitmap(Math.Max(1, tabRow.Width), Math.Max(1, tabRow.Height));
			tabRow.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
			string text3 = Path.Combine(_dataRoot, "Logs", name);
			bitmap.Save(text3, ImageFormat.Png);
			report2($"tab-row-preview saved={Path.GetFileName(text3)} dimensions={bitmap.Width}x{bitmap.Height} tabs={userTabsBeforeSelection.Length} horizontalScrollVisible={_tabs.HorizontalScroll.Visible}");
		}
	}

	internal async Task RunExtensionStartupSmokeAsync(Action<string> report)
	{
		if (!_qaExtensionStartupSmoke || !_backgroundQaMode || base.IsDisposed)
		{
			throw new InvalidOperationException("Extension startup smoke requires its isolated no-activate QA mode.");
		}
		BrowserTab tab = _browserTabs.FirstOrDefault((BrowserTab candidate) => !candidate.AgentOwned && !candidate.FocusFensePolicyControl && candidate.Browser != null) ?? throw new InvalidOperationException("The extension startup fixture tab was not created.");
		ChromiumWebBrowser browser = tab.Browser;
		DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(20.0);
		string observed = null;
		string address = null;
		while (DateTimeOffset.UtcNow < deadline && !browser.IsDisposed)
		{
			if (browser.IsBrowserInitialized && browser.CanExecuteJavascriptInMainFrame)
			{
				address = browser.Address;
				if (!string.Equals(address, tab.PendingNavigation, StringComparison.OrdinalIgnoreCase) && !string.Equals(address, tab.LastSafeUrl, StringComparison.OrdinalIgnoreCase))
				{
					await Task.Delay(200).ConfigureAwait(continueOnCapturedContext: true);
					continue;
				}
				JavascriptResponse result;
				try
				{
					result = await browser.EvaluateScriptAsync("document.documentElement.getAttribute('data-3f-startup-extension')").ConfigureAwait(continueOnCapturedContext: true);
				}
				catch (InvalidOperationException)
				{
					await Task.Delay(200).ConfigureAwait(continueOnCapturedContext: true);
					continue;
				}
				if (result.Success && result.Result is string text)
				{
					observed = text;
					if (text == "loaded")
					{
						break;
					}
				}
			}
			await Task.Delay(200).ConfigureAwait(continueOnCapturedContext: true);
		}
		report($"extension-startup urlHost={(Uri.TryCreate(address, UriKind.Absolute, out Uri result2) ? result2.IdnHost : "unavailable")} marker={observed ?? "missing"} source=startup-load-extension");
		if (observed != "loaded")
		{
			throw new InvalidOperationException("The registered synthetic content script did not mark the loopback page within 20 seconds.");
		}
	}

	private void LayoutTabStrip(Panel tabRow)
	{
		if (!tabRow.IsDisposed && !_tabs.IsDisposed && !_newTabButton.IsDisposed)
		{
			Rectangle displayRectangle = tabRow.DisplayRectangle;
			int val = ScaleChromeMetricForDpi(38, base.DeviceDpi);
			int num = Math.Min(val2: _windowControls.Controls.Cast<Control>().Sum((Control control) => control.Width + control.Margin.Horizontal), val1: displayRectangle.Width);
			_windowControls.SetBounds(Math.Max(displayRectangle.Left, displayRectangle.Right - num), displayRectangle.Top, num, displayRectangle.Height);
			int num2 = Math.Max(0, displayRectangle.Width - num);
			int num3 = Math.Min(val, num2);
			int num4 = Math.Max(0, num2 - num3);
			int num5 = Math.Min(ScaleChromeMetricForDpi(16, base.DeviceDpi), num4);
			int val3 = Math.Max(0, num4 - num5);
			List<Control> tabButtons = _tabs.Controls.Cast<Control>().Where((Control c) => c != _newTabButton && c.Visible).ToList();
			_tabs.SuspendLayout();
			if (tabButtons.Count > 0)
			{
				int maxTabWidth = ScaleChromeMetricForDpi(238, base.DeviceDpi);
				int minTabWidth = ScaleChromeMetricForDpi(84, base.DeviceDpi);
				int perTabGap = tabButtons[0].Margin.Horizontal;
				int availablePerTab = Math.Max(minTabWidth, (val3 / tabButtons.Count) - perTabGap);
				int targetTabWidth = Math.Clamp(availablePerTab, minTabWidth, maxTabWidth);
				foreach (Control tb in tabButtons)
				{
					if (tb.Width != targetTabWidth)
					{
						tb.Width = targetTabWidth;
					}
				}
			}
			int val4 = tabButtons.Sum((Control control) => control.Width + control.Margin.Horizontal);
			int width = Math.Min(val3, val4);
			_tabs.SetBounds(displayRectangle.Left, displayRectangle.Top, width, displayRectangle.Height);
			_tabs.ResumeLayout(performLayout: true);
			_tabs.PerformLayout();
			int height = Math.Min(displayRectangle.Height, (int)Math.Round((double)(34 * base.DeviceDpi) / 96.0));
			_newTabButton.SetBounds(_tabs.Right + _newTabButton.Margin.Left, displayRectangle.Top, Math.Max(0, num3 - _newTabButton.Margin.Left), height);
			_tabs.BringToFront();
			_windowControls.BringToFront();
			_newTabButton.BringToFront();
		}
	}

	private static int ScaleChromeMetricForDpi(int logicalPixels, int deviceDpi)
	{
		if (logicalPixels <= 0)
		{
			throw new ArgumentOutOfRangeException("logicalPixels");
		}
		double num = Math.Max(1.0, (double)deviceDpi / 96.0);
		return Math.Max(logicalPixels, (int)Math.Round((double)logicalPixels * num, MidpointRounding.AwayFromZero));
	}

	private static void ConfigureWindowButton(Button button, string glyph, string accessibleName, Action action)
	{
		Action action2 = action;
		button.Text = glyph;
		button.Width = 46;
		button.Height = 40;
		button.AccessibleName = accessibleName;
		button.TabStop = false;
		button.FlatStyle = FlatStyle.Flat;
		button.FlatAppearance.BorderSize = 0;
		button.FlatAppearance.MouseOverBackColor = Color.FromArgb(52, 52, 58);
		button.Font = new Font("Segoe UI", (glyph == "×") ? 16f : 12f, FontStyle.Regular);
		button.ForeColor = BrowserDesignTokens.Current.Text;
		button.BackColor = Color.Transparent;
		button.Margin = Padding.Empty;
		button.Padding = Padding.Empty;
		button.Cursor = Cursors.Hand;
		button.Click += delegate
		{
			action2();
		};
		new ToolTip().SetToolTip(button, accessibleName);
	}

	private void ToggleMaximizedState()
	{
		if (base.WindowState == FormWindowState.Maximized)
		{
			base.WindowState = FormWindowState.Normal;
		}
		else
		{
			base.WindowState = FormWindowState.Maximized;
		}
	}

	private void UpdateMaximizeButton()
	{
		if (!_maximizeWindowButton.IsDisposed)
		{
			bool flag = base.WindowState == FormWindowState.Maximized;
			_maximizeWindowButton.Text = (flag ? "❐" : "□");
			_maximizeWindowButton.AccessibleName = (flag ? "Restore window" : "Maximize window");
			if (_windowControls.IsHandleCreated)
			{
				_windowControls.PerformLayout();
			}
		}
	}

	private void AddTab(string? url = null, bool activate = true, bool agentOwned = false, bool focusFensePolicyControl = false)
	{
		if (_cefCloseDeferralStarted && !_cefCloseDeferralCompleted)
		{
			Program.QaLog("tab creation ignored while browser close callbacks are draining");
			return;
		}
		if (!string.IsNullOrWhiteSpace(url) && ExternalProtocolLauncher.TryLaunchExternalProtocol(url))
		{
			Program.QaLog($"AddTab routed to external OS protocol: {url}");
			return;
		}
		BrowserTab tab;
		if (url == null)
		{
			ChromiumWebBrowser browser;
			Control value = BuildStartPage(out browser);
			tab = new BrowserTab("New Tab", browser, startPage: true, agentOwned, focusFensePolicyControl);
			tab.Surface.Controls.Add(value);
			AttachBrowserEvents(tab, browser, BuildStartPageUrl());
		}
		else
		{
			ChromiumWebBrowser chromiumWebBrowser = CreateBrowser();
			tab = new BrowserTab("Loading…", chromiumWebBrowser, startPage: false, agentOwned, focusFensePolicyControl);
			tab.PendingNavigation = url;
			tab.LastSafeUrl = BrowserSessionStore.NormalizeUrl(url);
			AttachBrowserEvents(tab, chromiumWebBrowser, url);
			tab.Surface.Controls.Add(chromiumWebBrowser);
		}
		tab.Button = new Button
		{
			Text = tab.Title,
			Width = 238,
			Height = 34,
			TextAlign = ContentAlignment.MiddleLeft,
			FlatStyle = FlatStyle.Flat,
			Margin = new Padding(2, 0, 3, 0),
			Padding = new Padding(10, 0, 6, 0),
			Font = new Font(BrowserDesignTokens.Current.FontFamily, 9.5f),
			UseVisualStyleBackColor = false,
			Visible = !agentOwned
		};
		if (!agentOwned)
		{
			tab.Button.FlatAppearance.BorderSize = 0;
			tab.Button.Click += delegate
			{
				ActivateTab(tab);
			};
			tab.Button.MouseDown += delegate(object? _, MouseEventArgs e)
			{
				BeginUserTabDrag(tab, e);
			};
			tab.Button.MouseMove += delegate(object? _, MouseEventArgs e)
			{
				ContinueUserTabDrag(tab, e);
			};
			tab.Button.MouseUp += delegate
			{
				EndUserTabDrag(tab);
			};
			Button button = new Button
			{
				Text = "×",
				Width = 26,
				Height = 26,
				FlatStyle = FlatStyle.Flat,
				Anchor = (AnchorStyles.Top | AnchorStyles.Right),
				Location = new Point(207, 4),
				Font = new Font("Segoe UI", 11f),
				TabStop = false,
				UseVisualStyleBackColor = false
			};
			button.FlatAppearance.BorderSize = 0;
			button.Click += delegate
			{
				CloseTab(tab);
			};
			tab.Button.Controls.Add(button);
			_tabs.Controls.Add(tab.Button);
			if (_tabs.Parent is Panel tabRow)
			{
				LayoutTabStrip(tabRow);
			}
		}
		_browserTabs.Add(tab);
		if (url == null)
		{
			_tabNumber++;
		}
		_content.Controls.Add(tab.Surface);
		tab.Surface.Visible = false;
		if (focusFensePolicyControl)
		{
			_focusFenseDnrTab = tab;
			Program.QaLog("FocusFense DNR controller tab created outside user tab strip and session snapshot");
		}
		else if (agentOwned)
		{
			_controlTab = tab;
			Program.QaLog($"AI browser tab created outside user tab strip={_tabs.Controls.Contains(tab.Button)} userActivePreserved={tab != _active}");
		}
		if (activate)
		{
			ActivateTab(tab);
		}
		else if (!agentOwned && !focusFensePolicyControl)
		{
			EnsureBackgroundTabInitialized(tab);
		}
		if (!agentOwned)
		{
			MarkSessionDirty();
		}
	}

	private void EnsureBackgroundTabInitialized(BrowserTab tab)
	{
		if (base.IsDisposed || !base.IsHandleCreated || tab.AgentOwned || tab.FocusFensePolicyControl)
		{
			return;
		}
		ChromiumWebBrowser browser = tab.Browser;
		if (browser == null || browser.IsDisposed)
		{
			return;
		}
		if (tab.Surface.Size != _content.ClientSize && _content.ClientSize.Width > 0 && _content.ClientSize.Height > 0)
		{
			tab.Surface.Size = _content.ClientSize;
		}
		if (!tab.Surface.IsHandleCreated)
		{
			_ = tab.Surface.Handle;
		}
		if (!browser.IsHandleCreated)
		{
			_ = browser.Handle;
		}
	}

	private void EnsureFocusFenseDnrControlTab()
	{
		if (_ownsFocusFenseDnrController && !base.IsDisposed && _focusFenseDnrTab == null)
		{
			AddTab("chrome-extension://jihaffpcabhjidbhehagcnmmebhmokkp/control.html", activate: false, agentOwned: true, focusFensePolicyControl: true);
			BrowserTab focusFenseDnrTab = _focusFenseDnrTab;
			if (focusFenseDnrTab?.Browser != null)
			{
				focusFenseDnrTab.Surface.CreateControl();
				focusFenseDnrTab.Browser.CreateControl();
			}
		}
	}

	private void ActivateTab(BrowserTab tab)
	{
		if (tab.AgentOwned)
		{
			return;
		}
		_active = tab;
		foreach (BrowserTab browserTab in _browserTabs)
		{
			browserTab.Surface.Visible = browserTab == tab;
			if (browserTab == tab)
			{
				browserTab.Surface.BringToFront();
			}
		}
		if (!_address.Focused)
		{
			SyncAddressFromActiveTab();
		}
		foreach (BrowserTab browserTab2 in _browserTabs)
		{
			RefreshTabLabel(browserTab2);
		}
		MarkSessionDirty();
	}

	private void BeginUserTabDrag(BrowserTab tab, MouseEventArgs e)
	{
		if (!tab.AgentOwned && e.Button == MouseButtons.Left)
		{
			_tabDragCandidate = tab;
			_tabDragStartScreen = tab.Button.PointToScreen(e.Location);
			_tabDragStarted = false;
		}
	}

	private void ContinueUserTabDrag(BrowserTab tab, MouseEventArgs e)
	{
		if (_tabDragCandidate != tab || (e.Button & MouseButtons.Left) == 0)
		{
			return;
		}
		Point screenPoint = tab.Button.PointToScreen(e.Location);
		if (!_tabDragStarted)
		{
			Size size = new Size(Math.Abs(screenPoint.X - _tabDragStartScreen.X), Math.Abs(screenPoint.Y - _tabDragStartScreen.Y));
			Size dragSize = SystemInformation.DragSize;
			if (size.Width < dragSize.Width && size.Height < dragSize.Height)
			{
				return;
			}
			_tabDragStarted = true;
		}
		int userTabCount = _browserTabs.Count((BrowserTab item) => !item.AgentOwned);
		Point tabsPointer = _tabs.PointToClient(screenPoint);
		bool draggedOutsideTabsVertically = tabsPointer.Y < -4 || tabsPointer.Y > _tabs.Height + 4;
		if (!_chromeFullscreen && (userTabCount <= 1 || draggedOutsideTabsVertically))
		{
			EndUserTabDrag(tab);
			ReleaseCapture();
			SendWindowMessage(base.Handle, 0x00A1u, 2, 0);
			return;
		}
		ReorderUserTabAtPointer(tab, screenPoint);
	}

	private void EndUserTabDrag(BrowserTab tab)
	{
		if (_tabDragCandidate == tab)
		{
			_tabDragCandidate = null;
			_tabDragStarted = false;
		}
	}

	private void ReorderUserTabAtPointer(BrowserTab tab, Point screenPoint)
	{
		BrowserTab tab2 = tab;
		Point pointer = _tabs.PointToClient(screenPoint);
		if (!_tabs.ClientRectangle.Contains(pointer))
		{
			return;
		}
		List<BrowserTab> list = _browserTabs.Where((BrowserTab item) => !item.AgentOwned).ToList();
		if (list.Contains(tab2))
		{
			int value = list.Where((BrowserTab item) => item != tab2).Count((BrowserTab item) => _tabs.ClientRectangle.Contains(_tabs.PointToClient(item.Button.PointToScreen(new Point(item.Button.Width / 2, item.Button.Height / 2)))) && _tabs.PointToClient(item.Button.PointToScreen(new Point(item.Button.Width / 2, item.Button.Height / 2))).X < pointer.X);
			ReorderUserTab(tab2, Math.Clamp(value, 0, list.Count - 1));
		}
	}

	private bool ReorderUserTab(BrowserTab tab, int targetIndex)
	{
		List<BrowserTab> list = _browserTabs.Where((BrowserTab item) => !item.AgentOwned).ToList();
		int num = list.IndexOf(tab);
		if (num < 0 || targetIndex < 0 || targetIndex >= list.Count || num == targetIndex)
		{
			return false;
		}
		list.RemoveAt(num);
		list.Insert(targetIndex, tab);
		for (int i = 0; i < _browserTabs.Count; i++)
		{
			if (!_browserTabs[i].AgentOwned)
			{
				BrowserTab value = list.First();
				_browserTabs[i] = value;
				list.RemoveAt(0);
			}
		}
		_tabs.Controls.SetChildIndex(tab.Button, targetIndex);
		_tabs.PerformLayout();
		_tabs.ScrollControlIntoView(tab.Button);
		MarkSessionDirty();
		return true;
	}

	private void ExerciseTabDragHandlersForQa(BrowserTab source, BrowserTab target)
	{
		Point point = new Point(source.Button.Width / 2, source.Button.Height / 2);
		List<BrowserTab> list = _browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ToList();
		bool flag = list.IndexOf(target) > list.IndexOf(source);
		Point p = target.Button.PointToScreen(new Point(target.Button.Width * ((!flag) ? 1 : 3) / 4, target.Button.Height / 2));
		Point point2 = source.Button.PointToClient(p);
		BeginUserTabDrag(source, new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0));
		ContinueUserTabDrag(source, new MouseEventArgs(MouseButtons.Left, 0, point2.X, point2.Y, 0));
		EndUserTabDrag(source);
	}

	private void CloseTab(BrowserTab tab)
	{
		int num = _browserTabs.IndexOf(tab);
		if (num < 0)
		{
			return;
		}
		Program.QaLog($"CloseTab begin index={num} agentOwned={tab.AgentOwned} total={_browserTabs.Count} userTabs={_browserTabs.Count((BrowserTab item) => !item.AgentOwned)}");
		bool flag = tab == _active;
		if (!tab.AgentOwned)
		{
			_recentlyClosedTabs.Push(tab.StartPage ? null : tab.Browser?.Address);
			if (_recentlyClosedTabs.Count > 10)
			{
				string?[] array = _recentlyClosedTabs.Take(10).Reverse().ToArray();
				_recentlyClosedTabs.Clear();
				string[] array2 = array;
				foreach (string item2 in array2)
				{
					_recentlyClosedTabs.Push(item2);
				}
			}
		}
		_browserTabs.Remove(tab);
		_tabs.Controls.Remove(tab.Button);
		if (_tabs.Parent is Panel tabRow)
		{
			LayoutTabStrip(tabRow);
		}
		ChromiumWebBrowser browser = tab.Browser;
		if (browser != null && _sitePermissionHandlers.Remove(browser, out SitePermissionHandler value))
		{
			value.Dispose();
		}
		CleanupControlTabResources(tab);
		tab.Surface.Dispose();
		tab.Button.Dispose();
		BrowserTab[] array3 = _browserTabs.Where((BrowserTab item) => !item.AgentOwned).ToArray();
		if (array3.Length == 0)
		{
			Program.QaLog("CloseTab leaves no user tabs; closing browser window");
			CloseWindowIndividually();
			return;
		}
		Program.QaLog($"CloseTab preserving window remainingUserTabs={array3.Length} activeTabWillRestore={flag}");
		if (flag)
		{
			ActivateTab(array3[Math.Clamp(num - 1, 0, array3.Length - 1)]);
		}
		else
		{
			MarkSessionDirty();
		}
	}

	private Control BuildStartPage(out ChromiumWebBrowser browser)
	{
		Panel obj = new Panel
		{
			Dock = DockStyle.Fill,
			BackColor = Color.FromArgb(241, 235, 250)
		};
		ChromiumWebBrowser value = (browser = CreateBrowser(delegate
		{
			BeginInvoke(OpenAppearance);
		}));
		obj.Controls.Add(value);
		return obj;
	}

	private string BuildStartPageUrl()
	{
		string stringToEscape = NewTabPageTemplate.Render(new NewTabPageOptions("3F", _appearance.AccentHex, _appearance.FontFamily, ReadBackgroundDataUri(), _appearance.ShowShortcuts, _appearance.ShowWidgets, _appearance.SearchProvider));
		return "data:text/html;charset=utf-8," + Uri.EscapeDataString(stringToEscape);
	}

	private void AttachBrowserEvents(BrowserTab tab, ChromiumWebBrowser browser, string initialUrl)
	{
		BrowserTab tab2 = tab;
		ChromiumWebBrowser browser2 = browser;
		string initialUrl2 = initialUrl;
		browser2.KeyboardHandler = new BrowserKeyboardHandler(DispatchCefShortcut);
		browser2.DisplayHandler = new BrowserDisplayHandler(delegate(bool fullscreen)
		{
			if (tab2.AgentOwned || base.IsDisposed || !base.IsHandleCreated)
			{
				return;
			}
			try
			{
				BeginInvoke(delegate
				{
					if (!base.IsDisposed)
					{
						_pageFullscreen = fullscreen;
						ApplyFullscreenState();
					}
				});
			}
			catch (InvalidOperationException)
			{
			}
		});
		browser2.JavascriptMessageReceived += delegate(object? _, JavascriptMessageReceivedEventArgs e)
		{
			object _2 = _;
			Interlocked.Increment(ref _youtubeBudgetEventsReceived);
			string text6;
			try
			{
				text6 = e.Message?.ToString();
			}
			catch
			{
				return;
			}
			if (string.IsNullOrWhiteSpace(text6) || text6.Length > 4096)
			{
				return;
			}
			try
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(text6);
				JsonElement rootElement = jsonDocument.RootElement;
				string @string = rootElement.GetProperty("type").GetString();
				if (@string == "3f-webtoon-usage-v1")
				{
					string? a = rootElement.GetProperty("documentId").GetString() ?? "";
					long timestamp = rootElement.GetProperty("timestampMs").GetInt64();
					bool pageActive = rootElement.GetProperty("active").GetBoolean();
					if (string.Equals(a, tab2.WebtoonDocumentNonce, StringComparison.Ordinal))
					{
						if (!Uri.TryCreate(browser2.GetBrowser()?.MainFrame?.Url, UriKind.Absolute, out Uri result6) || !WebtoonUsageTracker.IsSupported(result6))
						{
							tab2.WebtoonTracker.Observe(active: false, timestamp);
						}
						else
						{
							BeginInvoke(delegate
							{
								if (!base.IsDisposed && !browser2.IsDisposed)
								{
									bool flag5 = !_backgroundQaMode && tab2 == _active && base.Visible && base.WindowState != FormWindowState.Minimized;
									(long, long)? tuple = tab2.WebtoonTracker.Observe(pageActive && flag5, timestamp);
									if (tuple.HasValue)
									{
										(long, long) valueOrDefault = tuple.GetValueOrDefault();
										_webtoonBudgetSync.AddVerifiedInterval(valueOrDefault.Item1, valueOrDefault.Item2);
										_2 = _webtoonBudgetSync.TrySyncAsync(_rules.LocalApiPort, DateTimeOffset.UtcNow);
									}
								}
							});
						}
					}
				}
else if (string.Equals(@string, "3f-youtube-exemption-keyword-remove-v1", StringComparison.Ordinal))
				{
				    if (!rootElement.TryGetProperty("documentId", out JsonElement removeDocumentId)
				        || removeDocumentId.ValueKind != JsonValueKind.String
				        || !rootElement.TryGetProperty("keyword", out JsonElement removeKeyword)
				        || removeKeyword.ValueKind != JsonValueKind.String
				        || !rootElement.TryGetProperty("title", out JsonElement removeTitle)
				        || removeTitle.ValueKind != JsonValueKind.String
				        || e.Frame?.IsMain != true)
				    {
				        return;
				    }
				    string documentId = removeDocumentId.GetString() ?? string.Empty;
				    string keyword = removeKeyword.GetString() ?? string.Empty;
				    string title = removeTitle.GetString() ?? string.Empty;
				    if (documentId.Length > 64 || keyword.Length < 2 || keyword.Length > 120 || title.Length == 0 || title.Length > 2048
				        || !string.Equals(documentId, tab2.YoutubeDocumentNonce, StringComparison.Ordinal))
				    {
				        return;
				    }
				    Uri? mainFrameUri = Uri.TryCreate(browser2.GetBrowser()?.MainFrame?.Url, UriKind.Absolute, out Uri parsedMain) ? parsedMain : null;
				    Uri? senderFrameUri = Uri.TryCreate(e.Frame?.Url, UriKind.Absolute, out Uri parsedSender) ? parsedSender : null;
				    if (!IsYoutubePlaybackOriginAllowed(mainFrameUri, senderFrameUri))
				    {
				        return;
				    }
				    BeginInvoke(delegate
				    {
				        if (base.IsDisposed || browser2.IsDisposed || tab2 != _active || !base.Visible || base.WindowState == FormWindowState.Minimized
				            || !string.Equals(documentId, tab2.YoutubeDocumentNonce, StringComparison.Ordinal))
				        {
				            return;
				        }
				        Uri? currentMainFrameUri = Uri.TryCreate(browser2.GetBrowser()?.MainFrame?.Url, UriKind.Absolute, out Uri currentMain) ? currentMain : null;
				        if (!IsYoutubePlaybackOriginAllowed(currentMainFrameUri, currentMainFrameUri)
				            || !_youtubeBudgetSync.CanRemoveStatisticsExemptTitleKeyword(keyword, title))
				        {
				            return;
				        }
				        DialogResult confirmation = MessageBox.Show(this, keyword + "를 없애겠습니까?", "FocusFence 키워드 삭제", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
				        if (confirmation != DialogResult.Yes)
				        {
				            return;
				        }
				        if (!_youtubeBudgetSync.RemoveStatisticsExemptTitleKeyword(keyword, title))
				        {
				            MessageBox.Show(this, "프로필에 저장하지 못해 키워드를 삭제하지 않았습니다.", "FocusFence 키워드", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				            return;
				        }
				        if (_rules.SetYoutubeStatsExemptTitleKeywords(_youtubeBudgetSync.StatisticsExemptTitleKeywords))
				        {
				            RefreshYoutubeResultFilters();
				        }
				    });
				}
				else if (!(@string != "3f-youtube-playback-v1"))
				{
					string documentId = rootElement.GetProperty("documentId").GetString() ?? "";
					string videoId = rootElement.GetProperty("videoId").GetString() ?? "";
					long monotonic = rootElement.GetProperty("monotonicMs").GetInt64();
					double position = rootElement.GetProperty("positionSeconds").GetDouble();
					double rate = rootElement.GetProperty("playbackRate").GetDouble();
					bool visible = rootElement.GetProperty("visible").GetBoolean();
					bool playing = rootElement.GetProperty("playing").GetBoolean();
					bool seeking = rootElement.GetProperty("seeking").GetBoolean();
					bool ad = rootElement.GetProperty("adShowing").GetBoolean();
					bool ready = rootElement.GetProperty("ready").GetBoolean();
					JsonElement value;
					bool statisticsExempt = rootElement.TryGetProperty("statisticsExempt", out value) && value.ValueKind == JsonValueKind.True;
					bool isPreview = rootElement.TryGetProperty("isPreview", out JsonElement previewProp) && previewProp.ValueKind == JsonValueKind.True;
					if (string.Equals(documentId, tab2.YoutubeDocumentNonce, StringComparison.Ordinal))
					{
						Uri? mainFrameUri = Uri.TryCreate(browser2.GetBrowser()?.MainFrame?.Url, UriKind.Absolute, out Uri parsedMain) ? parsedMain : null;
						Uri? senderFrameUri = Uri.TryCreate(e.Frame?.Url, UriKind.Absolute, out Uri parsedSender) ? parsedSender : null;
						if (IsYoutubePlaybackOriginAllowed(mainFrameUri, senderFrameUri, _qaYoutubeLeaseFlowSmoke))
						{
							Interlocked.Increment(ref _youtubeBudgetOriginAccepted);
							Interlocked.Increment(ref _youtubeBudgetMessagesObserved);
							int diagnosticSequence = Interlocked.Increment(ref _youtubeDiagnosticSamplesLogged);
							if (Program.YoutubeBudgetDiagnosticsEnabled && diagnosticSequence <= 240)
							{
								LogYoutubeBudgetDiagnostic($"sample-received visible={visible} playing={playing} seeking={seeking} ad={ad} ready={ready} rate={rate:0.###}");
							}
							BeginInvoke(delegate
							{
								if (!base.IsDisposed && !browser2.IsDisposed)
								{
									if (statisticsExempt)
									{
										tab2.YoutubeTracker.Reset();
										tab2.YoutubeQualification.Reset();
										_youtubeBudgetSync.EndLocalPlaybackLease();
										UpdateYoutubeBudgetMeter(tab2, browser2);
									}
									else
									{
										bool flag3 = !_backgroundQaMode && tab2 == _active && base.Visible && base.WindowState != FormWindowState.Minimized;
										bool flag4 = playing && visible && !ad;
										if (!flag4)
										{
											tab2.YoutubeQualification.Reset();
											_youtubeBudgetSync.EndLocalPlaybackLease();
										}
										long num2 = tab2.YoutubeTracker.Observe(new YoutubePlaybackIntervalTracker.PlaybackSample(documentId, videoId, monotonic, position, rate, flag3, visible, playing, seeking, ad, ready));
										if (Program.YoutubeBudgetDiagnosticsEnabled && diagnosticSequence <= 240)
										{
											LogYoutubeBudgetDiagnostic($"sample-evaluated foreground={flag3} isPreview={isPreview} outcome={tab2.YoutubeTracker.LastObservationOutcome} elapsedMs={num2}");
										}
										long num3;
										if (isPreview)
										{
											// Thumbnail hover previews are typically brief; count verified playback directly without requiring the 5s watch-lease threshold.
											if (flag4 && num2 > 0)
											{
												tab2.YoutubeQualification.Reset();
												num3 = num2;
											}
											else
											{
												num3 = 0L;
											}
										}
										else
										{
											num3 = tab2.YoutubeQualification.Observe(documentId, videoId, num2, flag4, tab2.YoutubeTracker.LastObservationOutcome);
										}
										if (num3 > 0)
										{
											long num4 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
											_youtubeBudgetSync.AddVerifiedInterval(num4 - num3, num4);
											LogYoutubeBudgetDiagnostic($"interval-added durationMs={num3} isPreview={isPreview} pendingCount={_youtubeBudgetSync.PendingCount}");
										}
										if (!isPreview && flag4 && tab2.YoutubeQualification.IsQualified)
										{
											_2 = EnsureYoutubePlaybackLeaseAsync(tab2, browser2);
										}
										UpdateYoutubeBudgetMeter(tab2, browser2);
										if (!_youtubeAccountSyncSmoke && !_qaYoutubeLeaseFlowSmoke)
										{
											_2 = SyncYoutubeBudgetAndEnforceAsync(tab2, browser2, allowAccountSyncInQa: false, !playing && _youtubeBudgetSync.PendingCount > 0);
										}
									}
								}
							});
						}
					}
				}
			}
			catch (Exception ex6) when (((ex6 is JsonException || ex6 is InvalidOperationException || ex6 is KeyNotFoundException || ex6 is FormatException || ex6 is ArgumentException) ? 1 : 0) != 0)
			{
			}
		};
		browser2.FrameLoadStart += delegate(object? _, FrameLoadStartEventArgs e)
		{
			if (e.Frame.IsMain && _appearance.NightMode)
			{
				SetEmulatedColorScheme(browser2, dark: true);
			}
		};
		browser2.FrameLoadEnd += delegate(object? _, FrameLoadEndEventArgs e)
		{
			if (e.Frame.IsMain && Uri.TryCreate(e.Url, UriKind.Absolute, out Uri result5))
			{
				if (tab2.RestoredAutoplayBlocked)
				{
					tab2.RestoredAutoplayBlocked = false;
					try
					{
						e.Frame.ExecuteJavaScriptAsync(@"(() => {
  if (window.__3fRestorePauseInstalled) return;
  window.__3fRestorePauseInstalled = true;
  let userActivated = false;
  const unlock = () => { userActivated = true; };
  for (const ev of ['pointerdown', 'mousedown', 'keydown', 'touchstart']) {
    window.addEventListener(ev, unlock, { capture: true, once: true });
  }
  const origPlay = HTMLMediaElement.prototype.play;
  HTMLMediaElement.prototype.play = function (...args) {
    if (!userActivated) {
      try { this.pause(); } catch {}
      return Promise.reject(new DOMException('Restored tab autoplay blocked until user gesture', 'NotAllowedError'));
    }
    return origPlay.apply(this, args);
  };
  const pauseAll = () => {
    if (userActivated) return;
    document.querySelectorAll('video, audio').forEach((m) => {
      if (!m.paused) { try { m.pause(); } catch {} }
    });
  };
  pauseAll();
  for (const evt of ['play', 'playing', 'canplay']) {
    document.addEventListener(evt, (ev) => {
      if (!userActivated && ev.target instanceof HTMLMediaElement) {
        try { ev.target.pause(); } catch {}
      }
    }, true);
  }
})();", "3f://restore-pause-guard.js");
					}
					catch
					{
					}
				}
				if (result5.Scheme == Uri.UriSchemeHttp || result5.Scheme == Uri.UriSchemeHttps)
				{
					if (_appearance.NightMode)
					{
						_ = ApplyNightModeToBrowserAsync(browser2);
					}
				}
				bool flag;
				switch (result5.Scheme)
				{
				case "http":
				case "https":
				case "about":
				case "data":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (flag)
				{
					Program.QaLog("BrowserShell tab-intent frame-load host=" + result5.IdnHost);
					_ = ApplyTabIntentModuleAsync(e.Frame, "frame-load");
				}
				if ((result5.Scheme == Uri.UriSchemeHttps && (result5.IdnHost.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || result5.IdnHost.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase))) || (_qaYoutubeLeaseFlowSmoke && result5.Scheme == "data"))
				{
					string text3 = Guid.NewGuid().ToString("N");
					tab2.YoutubeDocumentNonce = text3;
					string code = BuildYoutubeMainObserverScript(text3, _youtubeBudgetSync.StatisticsExemptTitleKeywords);
					try
					{
						e.Frame.ExecuteJavaScriptAsync(code, "3f://youtube-budget-observer.js");
					}
					catch
					{
					}
					try
					{
						_ = InstallYoutubeBudgetPageModuleAsync(tab2, browser2, e.Url);
						_ = SyncYoutubeBudgetAndEnforceAsync(tab2, browser2, allowAccountSyncInQa: false, urgentFlush: true);
					}
					catch (Exception ex2)
					{
						Program.QaLog("youtube budget meter load failed type=" + ex2.GetType().Name);
					}
				}
				else if (WebtoonUsageTracker.IsSupported(result5))
				{
					string text4 = Guid.NewGuid().ToString("N");
					tab2.WebtoonDocumentNonce = text4;
					string code2 = "(() => {\r\n  if (window.__3fWebtoonUsageObserverInstalled) return;\r\n  window.__3fWebtoonUsageObserverInstalled = true;\r\n  const documentId = '" + text4 + "';\r\n  const sample = () => {\r\n    try { CefSharp.PostMessage(JSON.stringify({type:'3f-webtoon-usage-v1',documentId,timestampMs:Date.now(),active:document.visibilityState==='visible'&&document.hasFocus()})); } catch {}\r\n  };\r\n  for (const event of ['visibilitychange','focus','blur','pageshow','pagehide']) document.addEventListener(event, sample, true);\r\n  setInterval(sample, 5000); sample();\r\n})();";
					try
					{
						e.Frame.ExecuteJavaScriptAsync(code2, "3f://webtoon-usage-observer.js");
					}
					catch
					{
					}
				}
				string text5 = _rules.CreateResultFilterScript(result5, _appearance.EnableSearchResultScanning, _appearance.EnableYoutubeFeedScanning, _appearance.HideYoutubeResultsWhenBudgetExceeded);
				if (GoogleSerpPrepaintGuard.IsGoogleSearchResults(result5))
				{
					_ = ApplyGoogleSearchFilterAndRevealAsync(browser2, text5, e.Url);
				}
				else if (text5 != null)
				{
					try
					{
						e.Frame.ExecuteJavaScriptAsync(text5, "focusfense://3f-result-filter.js");
					}
					catch (Exception ex3)
					{
						Exception ex4 = ex3;
						Exception ex = ex4;
						try
						{
							BeginInvoke(delegate
							{
								if (!base.IsDisposed)
								{
									SetRuleStatus("FocusFense result filter failed · " + ex.GetType().Name);
								}
							});
						}
						catch (InvalidOperationException)
						{
						}
					}
				}
			}
			else if (!e.Frame.IsMain && Uri.TryCreate(e.Url, UriKind.Absolute, out Uri embedUri) && IsYoutubeEmbedSubframeUrl(embedUri))
			{
				try
				{
					string embedDocId = string.IsNullOrEmpty(tab2.YoutubeDocumentNonce) ? Guid.NewGuid().ToString("N") : tab2.YoutubeDocumentNonce;
					tab2.YoutubeDocumentNonce ??= embedDocId;
					e.Frame.ExecuteJavaScriptAsync(BuildYoutubeEmbedObserverScript(embedDocId, _youtubeBudgetSync.StatisticsExemptTitleKeywords), "3f://youtube-embed-observer.js");
					if (_rules.ProtectionEnabled && _youtubeBudgetSync.IsBudgetExceeded(DateTimeOffset.UtcNow))
					{
						e.Frame.ExecuteJavaScriptAsync("if (!window.__3fIsVideoExempt?.()) { document.querySelector('video')?.pause(); document.documentElement.dataset.threefFocusFenseBudgetBlocked='true'; }", "3f://youtube-embed-pause.js");
					}
				}
				catch
				{
				}
			}
		};
		browser2.TitleChanged += delegate(object? _, TitleChangedEventArgs e)
		{
			BeginInvoke(delegate
			{
				if (!base.IsDisposed && !tab2.Button.IsDisposed)
				{
					tab2.Title = (string.IsNullOrWhiteSpace(e.Title) ? "3F" : e.Title);
					RefreshTabLabel(tab2);
					if (_active == tab2)
					{
						UpdateHostWindowTitle();
					}
				}
			});
		};
		browser2.AddressChanged += delegate(object? _, AddressChangedEventArgs e)
		{
			BeginInvoke(delegate
			{
				if (!base.IsDisposed && !tab2.Button.IsDisposed)
				{
					string text2 = BrowserSessionStore.NormalizeUrl(e.Address);
					if (text2 != null)
					{
						NavigationPolicyDecision navigationPolicyDecision = (_rules.HasSnapshot ? FocusFenseNavigationPolicy.DecideNavigation(text2, _rules) : null);
						if ((object)navigationPolicyDecision == null || navigationPolicyDecision.Action == NavigationPolicyAction.Allow)
						{
							tab2.LastSafeUrl = text2;
						}
						else if (navigationPolicyDecision.Action == NavigationPolicyAction.Rewrite)
						{
							tab2.LastSafeUrl = navigationPolicyDecision.Replacement?.AbsoluteUri;
						}
					}
					if (_active == tab2 && (!_address.Focused || _address.Text.Length == 0))
					{
						_address.Text = GetDisplayAddress(e.Address);
						if (_status.Text.Contains("FocusFense blocked", StringComparison.OrdinalIgnoreCase))
						{
							SetRuleStatus(_rules.Status);
						}
					}
					if (_active == tab2)
					{
						UpdateHostWindowTitle();
					}
					if (!tab2.AgentOwned)
					{
						MarkSessionDirty();
					}
				}
			});
		};
		browser2.LoadingStateChanged += delegate(object? _, LoadingStateChangedEventArgs e)
		{
			if (tab2.AgentOwned)
			{
				Program.QaLog($"CEF loading state agentOwned=true loading={e.IsLoading} addressHost={(Uri.TryCreate(browser2.GetBrowser()?.MainFrame?.Url, UriKind.Absolute, out Uri result3) ? result3.IdnHost : "invalid")}");
			}
			if (!e.IsLoading)
			{
				string text = browser2.GetBrowser()?.MainFrame?.Url;
				if (Uri.TryCreate(text, UriKind.Absolute, out Uri result4) && (result4.IdnHost.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || result4.IdnHost.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)))
				{
					_ = InstallYoutubeBudgetPageModuleAsync(tab2, browser2, text);
				}
				_ = RecordSettledVisitAsync(tab2, browser2);
			}
		};
		browser2.LoadError += delegate(object? _, LoadErrorEventArgs e)
		{
			if (tab2.AgentOwned)
			{
				Program.QaLog($"CEF load error agentOwned=true code={e.ErrorCode} failedHost={(Uri.TryCreate(e.FailedUrl, UriKind.Absolute, out Uri result2) ? result2.IdnHost : "invalid")}");
			}
			if (e.ErrorCode != CefErrorCode.Aborted)
			{
				if (!tab2.AgentOwned)
				{
					Program.QaLog($"CEF load error code={e.ErrorCode} failedUrl={e.FailedUrl}");
				}
				BeginInvoke(delegate
				{
					if (!base.IsDisposed)
					{
						SetRuleStatus($"Page load failed · {e.ErrorCode}");
					}
				});
			}
		};
		browser2.IsBrowserInitializedChanged += delegate
		{
			Program.QaLog($"CEF browser initialized changed agentOwned={tab2.AgentOwned} initialized={browser2.IsBrowserInitialized}");
			if (browser2.IsBrowserInitialized && !browser2.IsDisposed)
			{
				LoadExtensionsThenNavigate(tab2, initialUrl2);
			}
		};
		browser2.FrameLoadStart += delegate(object? _, FrameLoadStartEventArgs e)
		{
			if (e.Frame.IsMain && _appearance.NightMode)
			{
				SetEmulatedColorScheme(browser2, dark: true);
			}
		};
		browser2.FrameLoadEnd += delegate(object? _, FrameLoadEndEventArgs e)
		{
			if (e.Frame.IsMain)
			{
				Program.QaLog($"CEF main-frame load ended agentOwned={tab2.AgentOwned} host={(Uri.TryCreate(e.Url, UriKind.Absolute, out Uri result) ? result.IdnHost : "invalid")}");
			}
			if (tab2.FocusFensePolicyControl && e.Frame.IsMain)
			{
				_ = InitializeFocusFenseDnrControlPageAsync(browser2, e.Url);
			}
		};
	}

	private async Task InitializeFocusFenseDnrControlPageAsync(ChromiumWebBrowser browser, string url)
	{
		if (!FocusFenseDnrController.IsControlUrl(url))
		{
			if (_focusFenseDnrController.IsRegisteredFor(browser))
			{
				string currentMainFrameUrl = (browser.IsDisposed ? null : browser.GetBrowser()?.MainFrame?.Url);
				if (FocusFenseDnrControlLoadGuard.IsStaleCompletion(url, currentMainFrameUrl, registered: true))
				{
					Program.QaLog("FocusFense DNR ignored stale control-frame load completion; current frame remains registered");
					return;
				}
				SetRuleStatus("FocusFense DNR control page left its extension origin");
				Program.QaLog("FocusFense DNR current control frame left its expected URL; pending refresh will fail closed");
			}
			else
			{
				Program.QaLog("FocusFense DNR ignored a pre-registration non-control frame load");
			}
		}
		else if (!(await _focusFenseDnrController.RegisterControlPageAsync(browser, url).ConfigureAwait(continueOnCapturedContext: true)))
		{
			SetRuleStatus("FocusFense DNR extension control module failed validation");
			Program.QaLog("FocusFense DNR control page registration rejected reason=" + _focusFenseDnrController.LastRegistrationDiagnostic);
		}
		else
		{
			Program.QaLog("FocusFense DNR control module loaded id=focusfense.websocket.dnr api=1 version=1.0.0");
			await _rules.InitialRefreshTask.ConfigureAwait(continueOnCapturedContext: true);
			await ApplyFocusFenseDnrPolicyAsync().ConfigureAwait(continueOnCapturedContext: true);
			if (_rules.HasSnapshot)
			{
				ResumePendingInitialNavigations();
			}
		}
	}

	private async Task SyncYoutubeBudgetAndEnforceAsync(BrowserTab tab, ChromiumWebBrowser browser, bool allowAccountSyncInQa = false, bool urgentFlush = false)
	{
		if (_backgroundQaMode && !(_youtubeAccountSyncSmoke && allowAccountSyncInQa))
		{
			return;
		}
		EnforceYoutubeBudget(tab, browser);
		UpdateYoutubeBudgetMeter(tab, browser);
		YoutubeBudgetSyncClient youtubeBudgetSync = _youtubeBudgetSync;
		int localApiPort = _rules.LocalApiPort;
		DateTimeOffset utcNow = DateTimeOffset.UtcNow;
		bool force = urgentFlush;
		bool flag = await youtubeBudgetSync.TrySyncAsync(localApiPort, utcNow, default(CancellationToken), force);
		if (_rules.SetYoutubeStatsExemptTitleKeywords(_youtubeBudgetSync.StatisticsExemptTitleKeywords))
		{
			RefreshYoutubeResultFilters();
		}
		if (Program.YoutubeBudgetDiagnosticsEnabled)
		{
			string lastSyncStatus = _youtubeBudgetSync.LastSyncStatus;
			lock (_youtubeDiagnosticGate)
			{
				if (lastSyncStatus != _youtubeDiagnosticLastSyncStatus || _youtubeBudgetSync.PendingCount > 0)
				{
					_youtubeDiagnosticLastSyncStatus = lastSyncStatus;
					LogYoutubeBudgetDiagnostic($"sync-result requested={flag} status={lastSyncStatus} pendingCount={_youtubeBudgetSync.PendingCount} policySource={_youtubeBudgetSync.PolicySource}");
				}
			}
		}
		force = !flag;
		string lastSyncStatus2;
		if (force)
		{
			lastSyncStatus2 = _youtubeBudgetSync.LastSyncStatus;
			if (lastSyncStatus2 != null)
			{
				int length = lastSyncStatus2.Length;
				if (length <= 8)
				{
					if (length != 7)
					{
						if (length == 8)
						{
							switch (lastSyncStatus2[7])
							{
							case '2':
								break;
							case '3':
								goto IL_02a7;
							case '4':
								goto IL_02b7;
							default:
								goto IL_02da;
							}
							if (lastSyncStatus2 == "http-502")
							{
								goto IL_02d5;
							}
						}
					}
					else if (lastSyncStatus2 == "timeout")
					{
						goto IL_02d5;
					}
				}
				else if (length != 16)
				{
					if (length == 29 && lastSyncStatus2 == "interval-readback-unconfirmed")
					{
						goto IL_02d5;
					}
				}
				else
				{
					char c = lastSyncStatus2[0];
					if (c != 'c')
					{
						if (c == 'i' && lastSyncStatus2 == "invalid-response")
						{
							goto IL_02d5;
						}
					}
					else if (lastSyncStatus2 == "connection-error")
					{
						goto IL_02d5;
					}
				}
			}
			goto IL_02da;
		}
		goto IL_02e1;
		IL_02a7:
		if (lastSyncStatus2 == "http-503")
		{
			goto IL_02d5;
		}
		goto IL_02da;
		IL_02e1:
		if (force && !base.IsDisposed && tab == _active)
		{
			try
			{
				BeginInvoke(delegate
				{
					if (!base.IsDisposed)
					{
						SetRuleStatus("FocusFense YouTube sync · " + _youtubeBudgetSync.LastSyncStatus);
					}
				});
			}
			catch (InvalidOperationException)
			{
			}
		}
		UpdateYoutubeBudgetMeter(tab, browser);
		EnforceYoutubeBudget(tab, browser);
		return;
		IL_02b7:
		if (lastSyncStatus2 == "http-504")
		{
			goto IL_02d5;
		}
		goto IL_02da;
		IL_02d5:
		bool flag2 = true;
		goto IL_02dd;
		IL_02da:
		flag2 = false;
		goto IL_02dd;
		IL_02dd:
		force = flag2;
		goto IL_02e1;
	}

	private void RefreshYoutubeResultFilters()
	{
		string text = JsonSerializer.Serialize(_youtubeBudgetSync.StatisticsExemptTitleKeywords);
		foreach (BrowserTab item in _browserTabs.Where(delegate(BrowserTab tab)
		{
			ChromiumWebBrowser browser2 = tab.Browser;
			return browser2 != null && browser2.IsBrowserInitialized && !browser2.IsDisposed;
		}))
		{
			ChromiumWebBrowser browser = item.Browser;
			IFrame frame = browser.GetBrowser()?.MainFrame;
			if (frame == null || !Uri.TryCreate(frame.Url, UriKind.Absolute, out Uri result) || result.Scheme != Uri.UriSchemeHttps || (!result.IdnHost.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) && !result.IdnHost.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}
			try
			{
				frame.ExecuteJavaScriptAsync("window.__3fYoutubeBudgetExemptTitleKeywords=" + text + ";", "3f://youtube-budget-exemption-keywords.js");
				if (result.AbsolutePath.Equals("/results", StringComparison.OrdinalIgnoreCase))
				{
					frame.ExecuteJavaScriptAsync("(() => { const s=window.__3fFocusFenseResultFilter; if(s?.dispose) s.dispose(); for(const n of document.querySelectorAll('[data-3f-focusfense-hidden=\"1\"]')) { try { const b=JSON.parse(n.getAttribute('data-3f-focusfense-before')||'[]'); if(b[0]) n.style.setProperty('display',b[0],b[1]); else n.style.removeProperty('display'); } catch(_) {} n.removeAttribute('data-3f-focusfense-hidden'); n.removeAttribute('data-3f-focusfense-before'); } document.querySelectorAll('[data-3f-youtube-stat-exempt=\"1\"]').forEach(n=>n.removeAttribute('data-3f-youtube-stat-exempt')); document.getElementById('threef-youtube-stat-exempt-style')?.remove(); delete window.__3fSetYoutubeBudgetVisibility; delete window.__3fFocusFenseResultFilter; })();", "3f://refresh-youtube-result-filter.js");
					string text2 = _rules.CreateResultFilterScript(result, _appearance.EnableSearchResultScanning, _appearance.EnableYoutubeFeedScanning, _appearance.HideYoutubeResultsWhenBudgetExceeded);
					if (text2 != null)
					{
						frame.ExecuteJavaScriptAsync(text2, "focusfense://3f-result-filter.js");
						UpdateYoutubeBudgetMeter(item, browser);
					}
				}
			}
			catch (Exception ex) when (ex is InvalidOperationException)
			{
			}
		}
	}

	private static bool IsYouTubeMusicHost(string? host) =>
		!string.IsNullOrWhiteSpace(host)
		&& (host.Equals("music.youtube.com", StringComparison.OrdinalIgnoreCase)
			|| host.EndsWith(".music.youtube.com", StringComparison.OrdinalIgnoreCase));

	private async Task EnsureYoutubePlaybackLeaseAsync(BrowserTab tab, ChromiumWebBrowser browser)
	{
		if (_backgroundQaMode && !_youtubeAccountSyncSmoke && !_qaYoutubeLeaseFlowSmoke)
		{
			return;
		}
		if (Uri.TryCreate(browser.Address, UriKind.Absolute, out Uri? curUri) && IsYouTubeMusicHost(curUri.IdnHost))
		{
			return;
		}
		bool flag;
		try
		{
			flag = await _youtubeBudgetSync.EnsurePlaybackLeaseAsync(_qaYoutubeLeaseFlowSmoke ? 17361 : _rules.LocalApiPort, DateTimeOffset.UtcNow).ConfigureAwait(continueOnCapturedContext: true);
		}
		catch (Exception ex) when (((ex is InvalidOperationException || ex is HttpRequestException) ? 1 : 0) != 0)
		{
			Program.QaLog("FocusFense YouTube lease failed type=" + ex.GetType().Name);
			flag = false;
		}
		if (flag || base.IsDisposed || browser.IsDisposed)
		{
			return;
		}
		if (!_youtubeBudgetSync.IsBudgetExceeded(DateTimeOffset.UtcNow))
		{
			Program.QaLog("FocusFense YouTube lease unavailable but local budget not exceeded; allowing playback.");
			return;
		}
		try
		{
			browser.GetBrowser()?.MainFrame?.ExecuteJavaScriptAsync("if (!window.__3fIsVideoExempt?.()) { for (const v of document.querySelectorAll('video')) { try { v.pause(); } catch {} } document.documentElement.dataset.threefFocusFenseLeaseBlocked='true'; } else { document.documentElement.dataset.threefFocusFenseLeaseBlocked='false'; }", "3f://focusfense-youtube-lease.js");
		}
		catch (Exception ex2) when (ex2 is InvalidOperationException)
		{
			Program.QaLog("FocusFense YouTube lease pause failed type=" + ex2.GetType().Name);
		}
		if (tab == _active && !base.IsDisposed)
		{
			SetRuleStatus("FocusFense YouTube allowance unavailable · playback paused");
		}
	}

	internal async Task RunYoutubeLeaseQualificationSmokeAsync(Action<string> report)
	{
		if (!_qaYoutubeLeaseFlowSmoke || !_backgroundQaMode || _qaYoutubeLeaseHandler == null)
		{
			throw new InvalidOperationException("The YouTube lease qualification smoke requires its isolated in-memory QA mode.");
		}
		BrowserTab tab = _active ?? throw new InvalidOperationException("The qualification smoke has no active tab.");
		ChromiumWebBrowser browser = tab.Browser ?? throw new InvalidOperationException("The qualification smoke has no active CEF browser.");
		browser.Load("data:text/html,%3Chtml%3E%3Cbody%3Eisolated%20YouTube%20lease%20qualification%20QA%3C/body%3E%3C/html%3E");
		DateTime pageDeadline = DateTime.UtcNow.AddSeconds(10.0);
		while (DateTime.UtcNow < pageDeadline)
		{
			if (tab.YoutubeDocumentNonce != null && browser.CanExecuteJavascriptInMainFrame)
			{
				IBrowser browser2 = browser.GetBrowser();
				object a;
				if (browser2 == null)
				{
					a = null;
				}
				else
				{
					IFrame mainFrame = browser2.MainFrame;
					if (mainFrame == null)
					{
						a = null;
					}
					else
					{
						string url = mainFrame.Url;
						a = ((url != null) ? url.Split(':')[0] : null);
					}
				}
				if (string.Equals((string?)a, "data", StringComparison.OrdinalIgnoreCase))
				{
					break;
				}
			}
			await Task.Delay(25);
		}
		string documentId = tab.YoutubeDocumentNonce;
		if (documentId == null)
		{
			throw new TimeoutException("The isolated QA document did not install its playback message nonce.");
		}
		await PostSampleAsync(0L, 0.0, playing: true);
		await PostSampleAsync(2499L, 2.499, playing: true);
		await PostSampleAsync(2500L, 2.5, playing: false);
		bool num = !tab.YoutubeQualification.IsQualified && tab.YoutubeQualification.VerifiedMilliseconds == 0L && _qaYoutubeLeaseHandler.RequestCount == 0 && _youtubeBudgetSync.PendingCount == 0;
		report($"youtube-lease-qualification preThresholdPauseResets=true verifiedMs={tab.YoutubeQualification.VerifiedMilliseconds} fakeLeaseRequests={_qaYoutubeLeaseHandler.RequestCount} pendingIntervals={_youtubeBudgetSync.PendingCount}");
		if (!num)
		{
			throw new InvalidOperationException("A pre-threshold pause retained qualification time or created usage.");
		}
		await PostSampleAsync(2501L, 2.5, playing: true);
		await PostSampleAsync(7500L, 7.499, playing: true);
		bool num2 = !tab.YoutubeQualification.IsQualified && tab.YoutubeQualification.VerifiedMilliseconds == 4999 && _qaYoutubeLeaseHandler.RequestCount == 0 && _youtubeBudgetSync.PendingCount == 0;
		report($"youtube-lease-qualification resumedElapsedMs=4999 qualified={tab.YoutubeQualification.IsQualified} fakeLeaseRequests={_qaYoutubeLeaseHandler.RequestCount} pendingIntervals={_youtubeBudgetSync.PendingCount}");
		if (!num2)
		{
			throw new InvalidOperationException("Playback resumed from a pause with less than five fresh seconds but qualified or reported usage.");
		}
		await PostSampleAsync(7501L, 7.5, playing: true);
		DateTime leaseDeadline = DateTime.UtcNow.AddSeconds(3.0);
		while (DateTime.UtcNow < leaseDeadline && (_qaYoutubeLeaseHandler.RequestCount < 1 || _youtubeBudgetSync.LastSyncStatus != "account-lease-active"))
		{
			await Task.Delay(20);
		}
		bool capturedLease = _qaYoutubeLeaseHandler.RequestCount == 1 && _qaYoutubeLeaseHandler.CapturedPathAndQuery == "/youtube/budget/lease?browser=3f" && _qaYoutubeLeaseHandler.CapturedClientHeader == "3f-budget-sync-v1" && _qaYoutubeLeaseHandler.CapturedBody != null;
		bool qualificationDeclared = false;
		if (capturedLease)
		{
			string capturedBody = _qaYoutubeLeaseHandler.CapturedBody;
			if (capturedBody != null)
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(capturedBody);
				qualificationDeclared = jsonDocument.RootElement.TryGetProperty("qualificationMs", out var value) && value.TryGetInt32(out var value2) && value2 == 5000 && (from property in jsonDocument.RootElement.EnumerateObject()
					select property.Name).Order<string>(StringComparer.Ordinal).SequenceEqual(new string[3] { "deviceId", "qualificationMs", "requestId" });
			}
		}
		bool flag = tab.YoutubeQualification.IsQualified && tab.YoutubeQualification.VerifiedMilliseconds == 5000 && _youtubeBudgetSync.PendingCount == 0;
		if (!capturedLease || !qualificationDeclared || !flag || _youtubeBudgetSync.LastSyncStatus != "account-lease-active")
		{
			throw new InvalidOperationException("Five verified seconds did not produce exactly one valid fake schema-3 lease without backdating usage.");
		}
		await PostSampleAsync(14501L, 14.5, playing: true);
		string path = Path.Combine(_dataRoot, "FocusFense", "youtube-budget-outbox-v1.json");
		bool flag2 = false;
		if (File.Exists(path))
		{
			using JsonDocument jsonDocument2 = JsonDocument.Parse(File.ReadAllText(path));
			if (jsonDocument2.RootElement.TryGetProperty("intervals", out var value3) && value3.GetArrayLength() == 1 && value3[0].GetArrayLength() == 2)
			{
				flag2 = value3[0][1].GetInt64() - value3[0][0].GetInt64() == 7000;
			}
		}
		bool num3 = _youtubeBudgetSync.PendingCount == 1 && _qaYoutubeLeaseHandler.RequestCount == 1 && flag2;
		report($"youtube-lease-qualification postQualificationIntervalMs={(flag2 ? 7000 : 0)} pendingIntervals={_youtubeBudgetSync.PendingCount} fakeLeaseRequests={_qaYoutubeLeaseHandler.RequestCount} qualificationDeclared={qualificationDeclared} requestMetadataMinimal={capturedLease}");
		if (!num3)
		{
			throw new InvalidOperationException("Verified post-qualification playback was not recorded separately from the 30-second lease.");
		}
		await PostSampleAsync(14502L, 14.501, playing: false);
		if (tab.YoutubeQualification.IsQualified || _qaYoutubeLeaseHandler.RequestCount != 1)
		{
			throw new InvalidOperationException("Pausing did not reset the qualified playback state or triggered a duplicate lease.");
		}
		report($"youtube-lease-qualification pauseResets=true fakeLeaseRequests={_qaYoutubeLeaseHandler.RequestCount} accountHttpRequests=0");
		async Task PostSampleAsync(long monotonicMs, double positionSeconds, bool playing)
		{
			int before = Volatile.Read(ref _youtubeBudgetMessagesObserved);
			string value4 = positionSeconds.ToString("R", CultureInfo.InvariantCulture);
			string value5 = (playing ? "true" : "false");
			string script = $"CefSharp.PostMessage(JSON.stringify({{type:'3f-youtube-playback-v1',documentId:'{documentId}',videoId:'qa-video',monotonicMs:{monotonicMs},positionSeconds:{value4},playbackRate:1,visible:true,playing:{value5},seeking:false,adShowing:false,ready:true}})); true";
			JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync(script);
			if (javascriptResponse.Success)
			{
				object result = javascriptResponse.Result;
				if (result is bool && (bool)result)
				{
					DateTime messageDeadline = DateTime.UtcNow.AddSeconds(2.0);
					while (DateTime.UtcNow < messageDeadline && Volatile.Read(ref _youtubeBudgetMessagesObserved) <= before)
					{
						await Task.Delay(10);
					}
					if (Volatile.Read(ref _youtubeBudgetMessagesObserved) <= before)
					{
						throw new TimeoutException("CEF playback sample did not reach the host message handler.");
					}
					await Task.Delay(75);
					return;
				}
			}
			throw new InvalidOperationException("CEF did not post the isolated playback sample: " + javascriptResponse.Message);
		}
	}

	private async Task SyncSharedViewingBudgetsAsync(bool force = false)
	{
		if (!_ownsSharedServices || _backgroundQaMode || base.IsDisposed)
		{
			return;
		}
		BrowserTab? usageTab = _active;
		ChromiumWebBrowser? usageBrowser = usageTab?.Browser;
		bool isForegroundUsage = !_privateBrowsing && base.Visible && base.WindowState != FormWindowState.Minimized && base.ContainsFocus && usageTab != null && !usageTab.AgentOwned && !usageTab.FocusFensePolicyControl && usageBrowser != null && !usageBrowser.IsDisposed;
		_ = _youtubeBudgetSync.RecordForegroundSiteSampleAsync(isForegroundUsage ? usageBrowser?.Address : null, isForegroundUsage, _rules.LocalApiPort, DateTimeOffset.UtcNow);
		Task<bool> task = _youtubeBudgetSync.TrySyncAsync(_rules.LocalApiPort, DateTimeOffset.UtcNow, default(CancellationToken), force);
		Task<bool> task2 = _webtoonBudgetSync.TrySyncAsync(_rules.LocalApiPort, DateTimeOffset.UtcNow);
		try
		{
			bool[] array = await Task.WhenAll<bool>(task, task2);
			if (base.IsDisposed)
			{
				return;
			}
			if (array[0])
			{
				foreach (BrowserTab browserTab in _browserTabs)
				{
					ChromiumWebBrowser browser = browserTab.Browser;
					if (browser != null && browser.IsBrowserInitialized && !browser.IsDisposed && Uri.TryCreate(browser.Address, UriKind.Absolute, out Uri result) && (result.IdnHost.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || result.IdnHost.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)))
					{
						UpdateYoutubeBudgetMeter(browserTab, browser);
						EnforceYoutubeBudget(browserTab, browser);
					}
				}
			}
			Program.QaLog("FocusFense shared budget sync youtube=" + _youtubeBudgetSync.LastSyncStatus + " webtoon=" + _webtoonBudgetSync.LastSyncStatus);
		}
		catch (Exception ex) when (((ex is InvalidOperationException || ex is HttpRequestException) ? 1 : 0) != 0)
		{
			Program.QaLog("FocusFense shared budget sync failed type=" + ex.GetType().Name);
		}
	}

	private void LogYoutubeBudgetDiagnostic(string message)
	{
		if (!Program.YoutubeBudgetDiagnosticsEnabled)
		{
			return;
		}
		try
		{
			string text = Path.Combine(_dataRoot, "Logs", "youtube-budget-diagnostics.log");
			Directory.CreateDirectory(Path.GetDirectoryName(text));
			lock (_youtubeDiagnosticGate)
			{
				FileInfo fileInfo = new FileInfo(text);
				if (fileInfo.Exists && fileInfo.Length > 65536)
				{
					string text2 = text + ".1";
					if (File.Exists(text2))
					{
						File.Delete(text2);
					}
					File.Move(text, text2);
				}
				File.AppendAllText(text, $"{DateTimeOffset.UtcNow:O} pid={Environment.ProcessId} {message}{Environment.NewLine}");
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
		}
	}

	private void EnforceYoutubeBudget(BrowserTab tab, ChromiumWebBrowser browser)
	{
		if (base.IsDisposed || !_rules.ProtectionEnabled || !_youtubeBudgetSync.IsBudgetExceeded(DateTimeOffset.UtcNow))
		{
			return;
		}
		int num = 0;
		foreach (BrowserTab browserTab in _browserTabs)
		{
			ChromiumWebBrowser browser2 = browserTab.Browser;
			if (browser2 == null || !browser2.IsBrowserInitialized || browser2.IsDisposed)
			{
				continue;
			}
			IFrame frame = browser2.GetBrowser()?.MainFrame;
			if (frame != null && Uri.TryCreate(frame.Url, UriKind.Absolute, out Uri result) && !(result.Scheme != Uri.UriSchemeHttps) && !IsYouTubeMusicHost(result.IdnHost) && (result.IdnHost.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || result.IdnHost.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)))
			{
				try
				{
					frame.ExecuteJavaScriptAsync("window.__3fRefreshYoutubeBudget?.(); window.__3fSetYoutubeBudget?.(" + YoutubeBudgetPageContract.Serialize(_youtubeBudgetSync.GetSnapshot(DateTimeOffset.UtcNow)with
					{
						Exceeded = true
					}) + "); window.__3fSetYoutubeBudgetVisibility?.(true); document.documentElement.dataset.threefFocusFenseBudgetBlocked='true'; if (!window.__3fIsVideoExempt?.()) { for (const v of document.querySelectorAll('video')) { try { v.pause(); } catch {} } }", "3f://focusfense-youtube-budget.js");
					num++;
				}
				catch
				{
				}
			}
			var cefBrowser = browser2.GetBrowser();
			if (cefBrowser != null)
			{
				foreach (string fid in cefBrowser.GetFrameIdentifiers())
				{
					IFrame sub = cefBrowser.GetFrameByIdentifier(fid);
					if (sub != null && !sub.IsMain && Uri.TryCreate(sub.Url, UriKind.Absolute, out Uri subUri) && IsYoutubeEmbedSubframeUrl(subUri))
					{
						try
						{
							sub.ExecuteJavaScriptAsync("if (!window.__3fIsVideoExempt?.()) { document.querySelector('video')?.pause(); document.documentElement.dataset.threefFocusFenseBudgetBlocked='true'; }", "3f://focusfense-youtube-embed-budget.js");
							num++;
						}
						catch
						{
						}
					}
				}
			}
		}
		if (num > 0 && tab == _active && !base.IsDisposed)
		{
			SetRuleStatus("FocusFense YouTube viewing allowance reached · playback paused");
		}
	}

	internal static bool IsYoutubePlaybackOriginAllowed(Uri? mainFrameUri, Uri? senderFrameUri, bool qaYoutubeLeaseFlowSmoke = false)
	{
		if (mainFrameUri != null)
		{
			bool isMainYoutube = mainFrameUri.Scheme == Uri.UriSchemeHttps
				&& !IsYouTubeMusicHost(mainFrameUri.IdnHost)
				&& (mainFrameUri.IdnHost.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || mainFrameUri.IdnHost.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase));
			if (isMainYoutube || (qaYoutubeLeaseFlowSmoke && mainFrameUri.Scheme == "data"))
			{
				return true;
			}
		}
		return senderFrameUri != null && IsYoutubeEmbedSubframeUrl(senderFrameUri);
	}

	private static bool IsYoutubeEmbedSubframeUrl(Uri uri)
	{
		if (uri.Scheme != Uri.UriSchemeHttps) return false;
		string host = uri.IdnHost;
		bool isYt = host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase)
			|| host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)
			|| host.Equals("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase)
			|| host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
		return isYt && uri.AbsolutePath.StartsWith("/embed/", StringComparison.OrdinalIgnoreCase);
	}

	internal static string BuildYoutubeMainObserverScript(string documentId, IEnumerable<string>? exemptKeywords = null)
	{
		string exemptJson = JsonSerializer.Serialize(exemptKeywords ?? Array.Empty<string>());
		return YoutubeTitleKeywordMatcher.JavaScriptSource + Environment.NewLine + $$"""
(() => {
  const state = window.__3fYoutubeBudgetObserverState || (window.__3fYoutubeBudgetObserverState = {samplingMode:'media-events',timeupdateBound:true,sampleCount:0,lastSampleAt:0,lastSampleEvent:''});
  state.documentId = '{{documentId}}';
  if (window.__3fYoutubeBudgetObserverInstalled) return;
  window.__3fYoutubeBudgetObserverInstalled = true;
  window.__3fYoutubeBudgetExemptTitleKeywords = {{exemptJson}};
  const titleMatcher = window.__3fYoutubeTitleKeywordMatcher;
  const normalizeTitle = value => titleMatcher?.normalize(value) || '';
  const previewHostSelector = 'ytd-video-preview, #inline-preview-player, ytd-inline-preview-renderer';
  const cardSelector = 'ytd-rich-item-renderer, ytd-rich-grid-media, ytd-video-renderer, ytd-compact-video-renderer, ytd-grid-video-renderer, ytd-playlist-video-renderer, ytd-reel-item-renderer, ytm-shorts-lockup-view-model, yt-lockup-view-model, ytd-video-preview, ytd-inline-preview-renderer';
  const getPreviewHost = (el) => el?.closest?.(previewHostSelector) || null;
  const isWatchSurface = () => /^\/(?:watch|shorts|live|embed)(?:\/|$)/i.test(location.pathname);
  const isPreviewVideo = (el) => !!el && (
    !!getPreviewHost(el)
    || (!isWatchSurface() && !el.closest('#movie_player.ytd-watch-flexy'))
    || (!!el.closest(cardSelector) && !el.closest('#movie_player.ytd-watch-flexy'))
  );
  let lastHoveredCardTitle = '';
  let lastHoveredCardVideoId = '';
  let lastHoveredCardAt = 0;
  const extractVideoIdFromUrl = (rawUrl) => {
    try {
      const u = new URL(rawUrl, location.origin);
      return u.searchParams.get('v') || u.pathname.match(/^\/(?:shorts|live|embed)\/([^/?#]+)/)?.[1] || '';
    } catch {
      return '';
    }
  };
  const extractVideoIdFromScope = (scope) => {
    if (!scope) return '';
    const links = scope.querySelectorAll('a#media-container-link[href], a.ytp-title-link[href], a#thumbnail[href], a[href*="/watch"], a[href*="/shorts/"], a[href*="/live/"]');
    for (const link of links) {
      const id = extractVideoIdFromUrl(link.getAttribute('href') || link.href || '');
      if (id) return id;
    }
    return '';
  };
  const extractTitleFromScope = (scope) => {
    if (!scope) return '';
    const titleEl = scope.querySelector('#video-title, a#video-title-link, a#video-title, .ytp-title-link, .yt-lockup-metadata-view-model-wiz__title, h3');
    return titleEl?.textContent?.trim() || titleEl?.getAttribute?.('title')?.trim() || titleEl?.getAttribute?.('aria-label')?.trim() || '';
  };
  const recordHoveredCard = (target) => {
    if (!(target instanceof Element)) return;
    const card = target.closest(cardSelector);
    if (!card) return;
    const title = extractTitleFromScope(card);
    const id = extractVideoIdFromScope(card);
    if (title) {
      lastHoveredCardTitle = title;
      lastHoveredCardAt = Date.now();
    }
    if (id) {
      lastHoveredCardVideoId = id;
      lastHoveredCardAt = Date.now();
    }
  };
  for (const hoverEvt of ['pointerover', 'mouseover']) {
    document.addEventListener(hoverEvt, (e) => recordHoveredCard(e.target), true);
  }
  const extractPreviewVideoId = (el) => {
    const host = getPreviewHost(el) || el?.closest?.(cardSelector);
    const scopes = [host, host?.closest?.(cardSelector)].filter(Boolean);
    for (const scope of scopes) {
      const id = extractVideoIdFromScope(scope);
      if (id) return id;
    }
    if (lastHoveredCardVideoId && (Date.now() - lastHoveredCardAt) <= 10000) {
      return lastHoveredCardVideoId;
    }
    return '';
  };
  const extractPreviewTitle = (el) => {
    const host = getPreviewHost(el) || el?.closest?.(cardSelector);
    const scopes = [host, host?.closest?.(cardSelector)].filter(Boolean);
    for (const scope of scopes) {
      const text = extractTitleFromScope(scope);
      if (text) return text;
    }
    if (lastHoveredCardTitle && (Date.now() - lastHoveredCardAt) <= 10000) {
      return lastHoveredCardTitle;
    }
    return '';
  };
  const isTitleExempt = rawTitle => titleMatcher?.any(rawTitle, [
    '모델링', '3d', '3d max', '3d 맥스', '3ds max', '3d맥스', 'blender', '블랜더', '블렌더', 'ai made game',
    ...(window.__3fYoutubeBudgetExemptTitleKeywords || [])
  ].filter(keyword => normalizeTitle(keyword).length >= 2)) === true;
  const isStatisticsExempt = (targetVideo) => {
    if (isPreviewVideo(targetVideo)) {
      const previewTitle = extractPreviewTitle(targetVideo);
      return previewTitle ? isTitleExempt(previewTitle) : false;
    }
    const heading = document.querySelector('h1.ytd-watch-metadata yt-formatted-string,h1.title yt-formatted-string');
    const meta = document.querySelector('meta[name="title"]');
    return isTitleExempt(heading?.textContent || meta?.content || document.title.replace(/\s*-\s*YouTube\s*$/i,''));
  };
  let last = 0, video = null;
  let lastPostedPlaying = false, lastPostedVideoId = '', lastPostedPosition = 0, lastPostedRate = 1, lastPostedIsPreview = false;
  let previewStopWatchdog = 0;
  const clearPreviewWatchdog = () => {
    if (previewStopWatchdog) {
      clearInterval(previewStopWatchdog);
      previewStopWatchdog = 0;
    }
  };
  window.__3fIsVideoExempt = () => isStatisticsExempt(video);
  const postStopIfNeeded = (now) => {
    clearPreviewWatchdog();
    if (!lastPostedPlaying || !lastPostedVideoId) return;
    const wasPreview = lastPostedIsPreview;
    lastPostedPlaying = false;
    lastPostedIsPreview = false;
    last = now;
    CefSharp.PostMessage(JSON.stringify({type:'3f-youtube-playback-v1', documentId:state.documentId, videoId:lastPostedVideoId,
      monotonicMs:Math.floor(now), positionSeconds:lastPostedPosition, playbackRate:lastPostedRate,
      visible:document.visibilityState === 'visible', playing:false,
      seeking:false, adShowing:false, ready:true, statisticsExempt:false, isPreview:wasPreview}));
  };
  const ensurePreviewWatchdog = () => {
    if (previewStopWatchdog) return;
    previewStopWatchdog = setInterval(() => {
      if (!lastPostedPlaying || !lastPostedIsPreview) {
        clearPreviewWatchdog();
        return;
      }
      if (!video || !video.isConnected || video.paused || video.ended) {
        postStopIfNeeded(performance.now());
      }
    }, 400);
  };
  const sample = (event) => {
    const now = performance.now();
    if (event?.type === 'emptied' && event?.target === video) {
      postStopIfNeeded(now);
      return;
    }
    const current = event?.target instanceof HTMLVideoElement ? event.target
      : (video?.isConnected && !video.paused && !video.ended) ? video
      : Array.from(document.querySelectorAll('video')).find(v => v.isConnected && !v.paused && !v.ended)
        || (video?.isConnected ? video : document.querySelector('video.html5-main-video, ytd-video-preview video, #inline-preview-player video, video'));
    video = current;
    if (!video || !video.isConnected) {
      postStopIfNeeded(now);
      return;
    }
    const exempt = isStatisticsExempt(video);
    const budgetBlocked = document.documentElement.dataset.threefFocusFenseBudgetBlocked === 'true'
      || document.documentElement.dataset.threefFocusFenseLeaseBlocked === 'true';
    if (budgetBlocked && !exempt && !video.paused && !video.ended) {
      try { video.pause(); } catch {}
    }
    const isPreview = isPreviewVideo(video);
    const lifecycle = ['play','playing','pause','ended','seeking','seeked','emptied','waiting'].includes(event?.type);
    const minInterval = isPreview ? 450 : 950;
    if (!lifecycle && now - last < minInterval) return;
    last = now;
    state.sampleCount++;
    state.lastSampleAt = now;
    state.lastSampleEvent = event?.type || 'visibilitychange';
    const playerRoot = video.closest('.html5-video-player') || document;
    const ad = !!playerRoot.querySelector('.ad-showing');
    const id = isPreview
      ? (extractPreviewVideoId(video) || 'inline-preview')
      : (extractVideoIdFromUrl(location.href) || extractPreviewVideoId(video) || (!isWatchSurface() ? 'inline-preview' : ''));
    const playingNow = !video.paused && !video.ended;
    lastPostedPlaying = playingNow && !exempt;
    lastPostedVideoId = id;
    lastPostedPosition = video.currentTime;
    lastPostedRate = video.playbackRate;
    lastPostedIsPreview = isPreview;
    if (lastPostedPlaying && lastPostedIsPreview) {
      ensurePreviewWatchdog();
    } else {
      clearPreviewWatchdog();
    }
    CefSharp.PostMessage(JSON.stringify({type:'3f-youtube-playback-v1', documentId:state.documentId, videoId:id,
      monotonicMs:Math.floor(now), positionSeconds:video.currentTime, playbackRate:video.playbackRate,
      visible:document.visibilityState === 'visible', playing:playingNow,
      seeking:video.seeking, adShowing:ad, ready:video.readyState >= 2, statisticsExempt:exempt, isPreview:isPreview}));
  };
  sample();
  for (const type of ['timeupdate','play','playing','pause','ended','seeking','seeked','ratechange','emptied','waiting']) document.addEventListener(type, sample, true);
  document.addEventListener('visibilitychange', sample, true);
})();
""";
	}

	internal static string BuildYoutubeEmbedObserverScript(string documentId, IEnumerable<string>? exemptKeywords = null)
	{
		string exemptJson = JsonSerializer.Serialize(exemptKeywords ?? Array.Empty<string>());
		return YoutubeTitleKeywordMatcher.JavaScriptSource + Environment.NewLine + $$"""
(() => {
  const state = window.__3fYoutubeBudgetObserverState || (window.__3fYoutubeBudgetObserverState = {samplingMode:'media-events',timeupdateBound:true,sampleCount:0,lastSampleAt:0,lastSampleEvent:''});
  state.documentId = '{{documentId}}';
  if (window.__3fYoutubeBudgetObserverInstalled) return;
  window.__3fYoutubeBudgetObserverInstalled = true;
  window.__3fYoutubeBudgetExemptTitleKeywords = {{exemptJson}};
  const normalizeTitle = value => String(value || '').normalize('NFKC').replace(/[\u200B-\u200D\uFEFF]/g, '').replace(/\s+/g, ' ').trim().toLowerCase();
  const isStatisticsExempt = () => {
    const meta = document.querySelector('meta[name="title"]');
    const titleEl = document.querySelector('.ytp-title-link, a.ytp-title-link');
    const title = titleEl?.textContent || meta?.content || document.title.replace(/\s*-\s*YouTube\s*$/i,'');
    return titleMatcher?.any(title, [
      '모델링', '3d', '3d max', '3d 맥스', '3ds max', '3d맥스', 'blender', '블랜더', '블렌더',
      ...(window.__3fYoutubeBudgetExemptTitleKeywords || [])
    ].filter(keyword => normalizeTitle(keyword).length >= 2)) === true;
  };
  window.__3fIsVideoExempt = isStatisticsExempt;
  let last = 0, video = null;
  const sample = (event) => {
    const current = event?.target instanceof HTMLVideoElement ? event.target : video?.isConnected ? video : document.querySelector('video.html5-main-video, video');
    video = current;
    if (!video || !video.isConnected) return;
    const exempt = isStatisticsExempt();
    const budgetBlocked = document.documentElement.dataset.threefFocusFenseBudgetBlocked === 'true'
      || document.documentElement.dataset.threefFocusFenseLeaseBlocked === 'true';
    if (budgetBlocked && !exempt && !video.paused && !video.ended) {
      try { video.pause(); } catch {}
    }
    const now = performance.now();
    const lifecycle = ['play','playing','pause','ended','seeking','seeked','emptied','waiting'].includes(event?.type);
    if (!lifecycle && now - last < 950) return;
    last = now;
    state.sampleCount++;
    state.lastSampleAt = now;
    state.lastSampleEvent = event?.type || 'visibilitychange';
    const ad = !!(document.querySelector('.ad-showing, .ytp-ad-module') && document.querySelector('.ad-showing'));
    const id = (() => { const u = new URL(location.href); return u.searchParams.get('v') || u.pathname.match(/^\/(?:shorts|live|embed)\/([^/?#]+)/)?.[1] || ''; })();
    CefSharp.PostMessage(JSON.stringify({type:'3f-youtube-playback-v1', documentId:state.documentId, videoId:id,
      monotonicMs:Math.floor(now), positionSeconds:video.currentTime, playbackRate:video.playbackRate,
      visible:document.visibilityState === 'visible', playing:!video.paused && !video.ended,
      seeking:video.seeking, adShowing:ad, ready:video.readyState >= 2, statisticsExempt:exempt, isPreview:false}));
  };
  sample();
  for (const type of ['timeupdate','play','playing','pause','ended','seeking','seeked','ratechange','emptied','waiting']) document.addEventListener(type, sample, true);
  document.addEventListener('visibilitychange', sample, true);
})();
""";
	}

	private void UpdateYoutubeBudgetMeter(BrowserTab tab, ChromiumWebBrowser browser)
	{
		if (browser.IsDisposed)
		{
			return;
		}
		IFrame frame = browser.GetBrowser()?.MainFrame;
		if (frame == null || !Uri.TryCreate(frame.Url, UriKind.Absolute, out Uri result) || result.Scheme != Uri.UriSchemeHttps || (!result.IdnHost.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) && !result.IdnHost.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)))
		{
			return;
		}
		try
		{
			YoutubeBudgetSyncClient.BudgetSnapshot budgetSnapshot = _youtubeBudgetSync.GetSnapshot(DateTimeOffset.UtcNow)with
			{
				Exceeded = (_rules.ProtectionEnabled && _youtubeBudgetSync.IsBudgetExceeded(DateTimeOffset.UtcNow))
			};
			frame.ExecuteJavaScriptAsync("window.__3fRefreshYoutubeBudget?.(); window.__3fSetYoutubeBudget?.(" + YoutubeBudgetPageContract.Serialize(budgetSnapshot) + "); window.__3fSetYoutubeBudgetVisibility?.(" + (budgetSnapshot.Exceeded ? "true" : "false") + ");", "3f://focusfense-youtube-budget-meter.js");
			try
			{
				string pendingPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FocusFense", "pending_youtube_exemptions.json");
				if (File.Exists(pendingPath))
				{
					string pendingJson = File.ReadAllText(pendingPath);
					frame.ExecuteJavaScriptAsync("window.__3fUpdatePendingExemptions?.(" + pendingJson + ");", "3f://focusfense-youtube-pending-exemptions.js");
				}
			}
			catch
			{
			}
			if (_rules.ProtectionEnabled && budgetSnapshot.Exceeded)
			{
				frame.ExecuteJavaScriptAsync("document.documentElement.dataset.threefFocusFenseBudgetBlocked='true'; if (!window.__3fIsVideoExempt?.()) { for (const v of document.querySelectorAll('video')) { try { v.pause(); } catch {} } }", "3f://focusfense-youtube-budget-pause.js");
			}
		}
		catch
		{
		}
	}

	private async Task InstallYoutubeBudgetPageModuleAsync(BrowserTab tab, ChromiumWebBrowser browser, string expectedUrl)
	{
		_ = 2;
		try
		{
			await Task.Delay(20);
			if (base.IsDisposed || browser.IsDisposed || !browser.CanExecuteJavascriptInMainFrame || !string.Equals(browser.GetBrowser()?.MainFrame?.Url, expectedUrl, StringComparison.Ordinal))
			{
				return;
			}
			string path = Path.Combine(AppContext.BaseDirectory, "Modules", "FocusFense", "PageModules", "youtube-budget-meter.js");
			string path2 = Path.Combine(AppContext.BaseDirectory, "Modules", "FocusFense", "PageModules", "youtube-budget-meter.json");
			if (!File.Exists(path) || !File.Exists(path2))
			{
				Program.QaLog("youtube budget meter module missing from runtime package");
				return;
			}
			using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(path2));
			JsonElement rootElement = manifest.RootElement;
			byte[] array = File.ReadAllBytes(path);
			string actualHash = Convert.ToHexString(SHA256.HashData(array)).ToLowerInvariant();
			JsonElement value;
			string moduleVersionString = (rootElement.TryGetProperty("version", out value) ? value.GetString() : null);
			if (!rootElement.TryGetProperty("moduleId", out var value2) || value2.GetString() != "3f.focusfense.youtube-budget-meter" || !rootElement.TryGetProperty("apiVersion", out var value3) || value3.GetInt32() != 1 || !Version.TryParse(moduleVersionString, out Version result) || result.Major != 1 || !rootElement.TryGetProperty("sha256", out var value4) || !string.Equals(value4.GetString(), actualHash, StringComparison.Ordinal))
			{
				throw new InvalidDataException("YouTube budget page module identity/API/hash validation failed.");
			}
			YoutubeBudgetSyncClient.BudgetSnapshot snapshot = _youtubeBudgetSync.GetSnapshot(DateTimeOffset.UtcNow)with
			{
				Exceeded = (_rules.ProtectionEnabled && _youtubeBudgetSync.IsBudgetExceeded(DateTimeOffset.UtcNow))
			};
			string methodName = YoutubeTitleKeywordMatcher.JavaScriptSource + Environment.NewLine + Encoding.UTF8.GetString(array) + Environment.NewLine + "window.__3fSetYoutubeBudget?.(" + YoutubeBudgetPageContract.Serialize(snapshot) + ");window.__3fSetYoutubeBudgetVisibility?.(" + (snapshot.Exceeded ? "true" : "false") + ");";
			JavascriptResponse applied = await browser.EvaluateScriptAsync(methodName, "focusfense://youtube-budget-meter.js", 1);
			if (snapshot.Exceeded)
			{
				EnforceYoutubeBudget(tab, browser);
			}
			if (base.IsDisposed || browser.IsDisposed || !browser.CanExecuteJavascriptInMainFrame || !string.Equals(browser.GetBrowser()?.MainFrame?.Url, expectedUrl, StringComparison.Ordinal))
			{
				return;
			}
			JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync("JSON.stringify({installed:window.__3fYoutubeBudgetMeterInstalled===true,api:typeof window.__3fSetYoutubeBudget,watch:location.pathname,root:!!document.querySelector('#threef-focusfense-youtube-budget'),body:!!document.body})");
			UpdateYoutubeBudgetMeter(tab, browser);
			Program.QaLog($"youtube budget meter module apply success={applied.Success} id=3f.focusfense.youtube-budget-meter api=1 version={moduleVersionString} sha256={actualHash} state={javascriptResponse.Result ?? "missing"}");
		}
		catch (Exception ex)
		{
			bool value5 = base.IsDisposed || browser.IsDisposed || !browser.CanExecuteJavascriptInMainFrame || !string.Equals(browser.GetBrowser()?.MainFrame?.Url, expectedUrl, StringComparison.Ordinal);
			Program.QaLog($"youtube budget meter module apply failed type={ex.GetType().Name} staleContext={value5} browserDisposed={browser.IsDisposed}");
		}
	}

	private async Task RecordSettledVisitAsync(BrowserTab tab, ChromiumWebBrowser browser)
	{
		BrowserTab tab2 = tab;
		ChromiumWebBrowser browser2 = browser;
		long navigationVersion = -1L;
		string requestedUrl = null;
		Uri requestedUri = null;
		try
		{
			if (_privateBrowsing || tab2.AgentOwned)
			{
				return;
			}
			await Task.Delay(250);
			if (base.IsDisposed || tab2.Button.IsDisposed || browser2.IsDisposed)
			{
				return;
			}
			navigationVersion = tab2.NavigationVersion;
			requestedUrl = (browser2.GetBrowser()?.MainFrame)?.Url;
			bool flag = !Uri.TryCreate(requestedUrl, UriKind.Absolute, out requestedUri);
			if (!flag)
			{
				string scheme = requestedUri.Scheme;
				bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
				flag = !flag2;
			}
			if (flag)
			{
				return;
			}
			if (!browser2.CanExecuteJavascriptInMainFrame)
			{
				if (IsCurrentVisit() && !_rules.IsHistoryHidden(requestedUri.IdnHost, requestedUrl))
				{
					_library.RecordVisit(requestedUri.IdnHost, requestedUrl);
				}
				Program.QaLog("history title read skipped because the CEF V8 context is not ready; URL fallback retained");
				return;
			}
			JavascriptResponse javascriptResponse = await browser2.EvaluateScriptAsync("document.title || ''");
			if (javascriptResponse.Success && IsCurrentVisit())
			{
				string text = javascriptResponse.Result?.ToString();
				string visitTitle = (string.IsNullOrWhiteSpace(text) ? requestedUri.IdnHost : text);
				if (!_rules.IsHistoryHidden(visitTitle, requestedUrl))
				{
					_library.RecordVisit(visitTitle, requestedUrl);
				}
			}
		}
		catch (OperationCanceledException)
		{
			Program.QaLog("history title read cancelled by a newer navigation; visit capture skipped");
		}
		catch (Exception ex2)
		{
			bool flag3 = !base.IsDisposed && !tab2.Button.IsDisposed && !browser2.IsDisposed && navigationVersion == tab2.NavigationVersion && !string.IsNullOrEmpty(requestedUrl) && string.Equals(browser2.GetBrowser()?.MainFrame?.Url, requestedUrl, StringComparison.Ordinal);
			if (ex2.Message.Contains("V8Context", StringComparison.OrdinalIgnoreCase) || (!browser2.IsDisposed && !browser2.CanExecuteJavascriptInMainFrame))
			{
				if (flag3 && (object)requestedUri != null && !_rules.IsHistoryHidden(requestedUri.IdnHost, requestedUrl))
				{
					_library.RecordVisit(requestedUri.IdnHost, requestedUrl);
				}
				Program.QaLog("history title context superseded; URL fallback " + (flag3 ? "retained" : "skipped"));
				return;
			}
			Program.QaLog($"history capture exception type={ex2.GetType().FullName} hresult=0x{ex2.HResult:X8} message={ex2.Message}");
			if (!base.IsDisposed && !tab2.Button.IsDisposed && !browser2.IsDisposed)
			{
				SetRuleStatus("History capture failed · " + ex2.GetType().Name);
			}
		}
		bool IsCurrentVisit()
		{
			if (base.IsDisposed || tab2.Button.IsDisposed || browser2.IsDisposed || tab2.NavigationVersion != navigationVersion || string.IsNullOrEmpty(requestedUrl))
			{
				return false;
			}
			return string.Equals(browser2.GetBrowser()?.MainFrame?.Url, requestedUrl, StringComparison.Ordinal);
		}
	}

	internal static string GetDisplayAddress(string? address)
	{
		if (string.IsNullOrWhiteSpace(address) || !Uri.TryCreate(address, UriKind.Absolute, out Uri result))
		{
			return "";
		}
		string scheme = result.Scheme;
		if ((!(scheme == "http") && !(scheme == "https")) || 1 == 0)
		{
			return "";
		}
		return address;
	}

	private void SyncAddressFromActiveTab()
	{
		if (!_address.Focused)
		{
			_address.Text = GetDisplayAddress(_active?.Browser?.Address);
		}
		UpdateHostWindowTitle();
	}

	private void UpdateHostWindowTitle()
	{
		if (base.IsDisposed)
		{
			return;
		}
		string tabTitle = string.IsNullOrWhiteSpace(_active?.Title) ? "3F" : _active!.Title.Trim();
		string rawUrl = _active?.Browser?.Address ?? string.Empty;
		string host = Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri) ? uri.Host : string.Empty;
		string prefix = string.IsNullOrEmpty(host) ? tabTitle : $"{tabTitle} · {host}";
		string suffix = (_privateBrowsing ? "3F Browser · Private" : "3F Browser");
		string next = $"{prefix} - {suffix}";
		if (!string.Equals(Text, next, StringComparison.Ordinal))
		{
			Text = next;
		}
	}

	internal async Task RunYoutubeAccountSyncSmokeAsync(Action<string> report)
	{
		if (!_youtubeAccountSyncSmoke || _backgroundQaMode)
		{
			throw new InvalidOperationException("Genuine YouTube account-sync QA requires its isolated disposable profile and focused candidate window.");
		}
		DateTime overallDeadline = DateTime.UtcNow.AddMinutes(2.0);
		await _rules.RefreshNowAsync();
		if (!_rules.HasSnapshot || !_rules.ProtectionEnabled || _rules.LocalApiPort == 0)
		{
			throw new InvalidOperationException("A fresh protected FocusFense snapshot and loopback endpoint are required.");
		}
		BrowserTab tab = _active ?? throw new InvalidOperationException("No browser tab is available for the playback probe.");
		ChromiumWebBrowser browser = tab.Browser ?? throw new InvalidOperationException("The isolated browser tab has no CEF view.");
		while ((!browser.IsBrowserInitialized || !tab.InitialNavigationReady) && DateTime.UtcNow < overallDeadline)
		{
			await Task.Delay(100);
		}
		if (!browser.IsBrowserInitialized || !tab.InitialNavigationReady)
		{
			throw new TimeoutException("The isolated CEF tab did not become ready.");
		}
		if (_youtubeBudgetSync.PendingCount != 0)
		{
			throw new InvalidOperationException("The fresh QA outbox must be empty before the account sync smoke.");
		}
		bool flag = await _youtubeBudgetSync.TrySyncAsync(_rules.LocalApiPort, DateTimeOffset.UtcNow);
		report($"youtube-account-preflight completed={flag} status={_youtubeBudgetSync.LastSyncStatus} policySource={_youtubeBudgetSync.PolicySource} outbox={_youtubeBudgetSync.PendingCount}");
		if (!flag || _youtubeBudgetSync.PendingCount != 0)
		{
			throw new InvalidOperationException("FocusFense shared policy/readback preflight failed: " + _youtubeBudgetSync.LastSyncStatus + ".");
		}
		if (_youtubeBudgetSync.IsBudgetExceeded(DateTimeOffset.UtcNow))
		{
			report("youtube-account-playback skipped=shared-budget-already-exceeded");
			throw new InvalidOperationException("The current shared YouTube allowance is already exceeded; no test playback was started.");
		}
		Uri videoUri = new Uri("https://www.youtube.com/watch?v=aqz-KE-bpKQ");
		if (_rules.IsBlocked(videoUri))
		{
			throw new InvalidOperationException("The current FocusFense rules block the public playback probe; no rule was changed.");
		}
		NavigateTab(tab, videoUri.AbsoluteUri);
		DateTime loadDeadline = DateTime.UtcNow.AddSeconds(25.0);
		string pageReady = null;
		while (DateTime.UtcNow < loadDeadline && DateTime.UtcNow < overallDeadline)
		{
			if (browser.IsBrowserInitialized && !browser.IsLoading && string.Equals(browser.GetBrowser()?.MainFrame?.Url, videoUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
			{
				JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync("JSON.stringify({video:!!document.querySelector('video'),observer:window.__3fYoutubeBudgetObserverInstalled===true,paused:document.querySelector('video')?.paused,ready:document.querySelector('video')?.readyState})");
				if (javascriptResponse.Success && javascriptResponse.Result is string text && text.Contains("\"video\":true", StringComparison.Ordinal))
				{
					pageReady = text;
					break;
				}
			}
			await Task.Delay(250);
		}
		if (pageReady == null)
		{
			throw new TimeoutException("The allowed YouTube test video or its production playback observer did not load.");
		}
		if (base.WindowState == FormWindowState.Minimized)
		{
			base.WindowState = FormWindowState.Normal;
		}
		Activate();
		browser.Focus();
		browser.GetBrowser()?.GetHost()?.SetFocus(focus: true);
		await browser.EvaluateScriptAsync("window.focus()");
		report($"youtube-account-focus-requested windowFocused={base.ContainsFocus} browserFocused={browser.ContainsFocus}");
		DateTime foregroundDeadline = DateTime.UtcNow.AddSeconds(20.0);
		bool documentFocused = false;
		bool documentVisible = false;
		while (DateTime.UtcNow < foregroundDeadline && DateTime.UtcNow < overallDeadline)
		{
			JavascriptResponse javascriptResponse2 = await browser.EvaluateScriptAsync("JSON.stringify({focused:document.hasFocus(),visible:document.visibilityState==='visible'})");
			if (javascriptResponse2.Success && javascriptResponse2.Result is string json)
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(json);
				documentFocused = jsonDocument.RootElement.GetProperty("focused").GetBoolean();
				documentVisible = jsonDocument.RootElement.GetProperty("visible").GetBoolean();
				if (documentFocused && documentVisible)
				{
					break;
				}
			}
			await Task.Delay(250);
		}
		report($"youtube-account-foreground-ready visible={documentVisible} documentFocused={documentFocused}");
		if (!documentFocused || !documentVisible)
		{
			throw new TimeoutException("The isolated YouTube page did not become visible and focused; playback and account usage were not started.");
		}
		int beforeMessages = Volatile.Read(ref _youtubeBudgetMessagesObserved);
		int beforeEvents = Volatile.Read(ref _youtubeBudgetEventsReceived);
		JavascriptResponse javascriptResponse3 = await browser.EvaluateScriptAsync("(()=>{const v=document.querySelector('video');if(!v)return JSON.stringify({ready:false,reason:'no-video'});v.pause();v.muted=true;v.volume=0;if(!window.__3fQaPauseProbe){const probe=window.__3fQaPauseProbe={calls:[],events:[]};const original=HTMLMediaElement.prototype.pause;HTMLMediaElement.prototype.pause=function(){if(this===v)probe.calls.push({at:performance.now(),stack:(new Error()).stack?.split('\\n').slice(1,5).join(' | ')||''});return original.apply(this,arguments)};v.addEventListener('pause',()=>probe.events.push({at:performance.now(),position:v.currentTime,readyState:v.readyState}),true)}window.__3fQaPauseProbe.calls.length=0;window.__3fQaPauseProbe.events.length=0;const p=document.querySelector('.ytp-large-play-button');const e=p&&p.getClientRects().length?p:v;const r=e.getBoundingClientRect();if(r.width<4||r.height<4)return JSON.stringify({ready:false,reason:'no-visible-play-target',paused:v.paused,readyState:v.readyState});return JSON.stringify({ready:true,x:Math.round(r.left+r.width/2),y:Math.round(r.top+r.height/2),width:Math.round(r.width),height:Math.round(r.height),paused:v.paused,readyState:v.readyState})})()");
		if (!javascriptResponse3.Success || !(javascriptResponse3.Result is string json2))
		{
			throw new InvalidOperationException("The public test video's visible play target could not be located.");
		}
		using JsonDocument clickTarget = JsonDocument.Parse(json2);
		JsonElement rootElement = clickTarget.RootElement;
		if (!rootElement.TryGetProperty("ready", out var value) || value.ValueKind != JsonValueKind.True)
		{
			throw new InvalidOperationException("The public test video has no visible play target; no account usage was started.");
		}
		int @int = rootElement.GetProperty("x").GetInt32();
		int int2 = rootElement.GetProperty("y").GetInt32();
		IBrowserHost obj = browser.GetBrowser()?.GetHost() ?? throw new InvalidOperationException("CEF input host is unavailable.");
		MouseEvent mouseEvent = new MouseEvent(@int, int2, CefEventFlags.None);
		obj.SendMouseMoveEvent(mouseEvent, mouseLeave: false);
		obj.SendMouseClickEvent(mouseEvent, MouseButtonType.Left, mouseUp: false, 1);
		obj.SendMouseClickEvent(mouseEvent, MouseButtonType.Left, mouseUp: true, 1);
		report($"youtube-account-native-play-click x={@int} y={int2} target={rootElement.GetProperty("width").GetInt32()}x{rootElement.GetProperty("height").GetInt32()}");
		await Task.Delay(250);
		JavascriptResponse javascriptResponse4 = await browser.EvaluateScriptAsync("(()=>{const v=document.querySelector('video');const p=document.getElementById('movie_player');return JSON.stringify({started:!!v&&!v.paused&&!v.ended,paused:v?.paused??true,ended:v?.ended??true,position:v?.currentTime??0,readyState:v?.readyState??0,networkState:v?.networkState??0,errorCode:v?.error?.code??0,visibility:document.visibilityState,focused:document.hasFocus(),userActivated:navigator.userActivation?.hasBeenActive===true,playerState:typeof p?.getPlayerState==='function'?p.getPlayerState():null})})()");
		if (!javascriptResponse4.Success || !(javascriptResponse4.Result is string json3))
		{
			throw new InvalidOperationException("The muted public test video did not report its post-click media state.");
		}
		using JsonDocument started = JsonDocument.Parse(json3);
		if (!started.RootElement.TryGetProperty("started", out var value2) || value2.ValueKind != JsonValueKind.True || !started.RootElement.TryGetProperty("position", out var value3) || !value3.TryGetDouble(out var value4))
		{
			throw new InvalidOperationException("The public test video did not enter a verified playing state after the native CEF click.");
		}
		JsonElement rootElement2 = started.RootElement;
		report($"youtube-account-media-start paused={rootElement2.GetProperty("paused").GetBoolean()} ended={rootElement2.GetProperty("ended").GetBoolean()} readyState={rootElement2.GetProperty("readyState").GetInt32()} networkState={rootElement2.GetProperty("networkState").GetInt32()} errorCode={rootElement2.GetProperty("errorCode").GetInt32()} visibility={rootElement2.GetProperty("visibility").GetString()} documentFocused={rootElement2.GetProperty("focused").GetBoolean()} userActivated={rootElement2.GetProperty("userActivated").GetBoolean()} playerState={rootElement2.GetProperty("playerState")} position={value4:0.00}");
		Stopwatch playbackTimer = Stopwatch.StartNew();
		double lastPosition = value4;
		double advancedSeconds = 0.0;
		string earlyStopState = null;
		DateTime playbackDeadline = DateTime.UtcNow.AddSeconds(45.0);
		while (advancedSeconds < 30.0 && DateTime.UtcNow < playbackDeadline && DateTime.UtcNow < overallDeadline)
		{
			await Task.Delay(500);
			JavascriptResponse javascriptResponse5 = await browser.EvaluateScriptAsync("(()=>{const v=document.querySelector('video'),p=document.getElementById('movie_player'),q=window.__3fQaPauseProbe||{calls:[],events:[]};return JSON.stringify({paused:v?.paused??true,ended:v?.ended??true,position:v?.currentTime??0,readyState:v?.readyState??0,networkState:v?.networkState??0,errorCode:v?.error?.code??0,visibility:document.visibilityState,focused:document.hasFocus(),ad:!!document.querySelector('.ad-showing'),playerState:typeof p?.getPlayerState==='function'?p.getPlayerState():null,budgetBlocked:document.documentElement.dataset.threefFocusFenseBudgetBlocked==='true',pauseCalls:q.calls.length,pauseEvents:q.events.length,lastPauseCall:q.calls.at(-1)?.stack||'',lastPauseEvent:q.events.at(-1)||null})})()");
			if (!javascriptResponse5.Success || !(javascriptResponse5.Result is string json4))
			{
				break;
			}
			using (JsonDocument jsonDocument2 = JsonDocument.Parse(json4))
			{
				JsonElement rootElement3 = jsonDocument2.RootElement;
				if (rootElement3.TryGetProperty("position", out var value5) && value5.TryGetDouble(out var value6))
				{
					if (value6 > lastPosition)
					{
						advancedSeconds += value6 - lastPosition;
					}
					lastPosition = value6;
					JsonElement value7;
					bool flag2 = rootElement3.TryGetProperty("paused", out value7) && value7.ValueKind == JsonValueKind.True;
					JsonElement value8;
					bool flag3 = rootElement3.TryGetProperty("ended", out value8) && value8.ValueKind == JsonValueKind.True;
					JsonElement value19;
					if (flag2 || flag3)
					{
						JsonElement value9;
						string value10 = (rootElement3.TryGetProperty("playerState", out value9) ? value9.ToString() : "unknown");
						JsonElement value11;
						bool value12 = rootElement3.TryGetProperty("budgetBlocked", out value11) && value11.GetBoolean();
						JsonElement value13;
						string value14 = (rootElement3.TryGetProperty("pauseCalls", out value13) ? value13.ToString() : "unknown");
						JsonElement value15;
						string value16 = (rootElement3.TryGetProperty("pauseEvents", out value15) ? value15.ToString() : "unknown");
						JsonElement value17;
						string value18 = (rootElement3.TryGetProperty("lastPauseCall", out value17) ? value17.GetString() : "");
						earlyStopState = $"paused={flag2} ended={flag3} readyState={rootElement3.GetProperty("readyState").GetInt32()} networkState={rootElement3.GetProperty("networkState").GetInt32()} errorCode={rootElement3.GetProperty("errorCode").GetInt32()} visibility={rootElement3.GetProperty("visibility").GetString()} documentFocused={rootElement3.GetProperty("focused").GetBoolean()} playerState={value10} blockedByBudget={value12} pauseCalls={value14} pauseEvents={value16} pauseCall={value18} position={value6:0.00}";
					}
					else if ((rootElement3.TryGetProperty("ad", out value19) && value19.ValueKind == JsonValueKind.True) || !_youtubeBudgetSync.IsBudgetExceeded(DateTimeOffset.UtcNow))
					{
						continue;
					}
				}
			}
			break;
		}
		playbackTimer.Stop();
		await browser.EvaluateScriptAsync("document.querySelector('video')?.pause(); true");
		await Task.Delay(1200);
		int num = Volatile.Read(ref _youtubeBudgetMessagesObserved) - beforeMessages;
		int value20 = Volatile.Read(ref _youtubeBudgetEventsReceived) - beforeEvents;
		int pendingCount = _youtubeBudgetSync.PendingCount;
		report($"youtube-account-playback mediaSeconds={advancedSeconds:0.0} wallSeconds={playbackTimer.Elapsed.TotalSeconds:0.0} observerSamples={num} bridgeEvents={value20} trackerIntervals={pendingCount} earlyStop=({earlyStopState ?? "none"}) syntheticIntervals=0");
		if (num < 2 || pendingCount == 0 || advancedSeconds < 1.0)
		{
			throw new InvalidOperationException("The real media observer did not produce a verified playback interval; no synthetic interval will be sent.");
		}
		if (playbackTimer.Elapsed.TotalSeconds < 15.0)
		{
			await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.0, 15.5 - playbackTimer.Elapsed.TotalSeconds)));
		}
		await SyncYoutubeBudgetAndEnforceAsync(tab, browser, allowAccountSyncInQa: true);
		string lastSyncStatus = _youtubeBudgetSync.LastSyncStatus;
		int pendingCount2 = _youtubeBudgetSync.PendingCount;
		bool flag4 = lastSyncStatus.StartsWith("intervals-acknowledged", StringComparison.Ordinal) && pendingCount2 == 0;
		report($"youtube-account-readback acknowledged={flag4} status={lastSyncStatus} remainingOutbox={pendingCount2} accountPayload=epoch-intervals-only");
		if (!flag4)
		{
			throw new InvalidOperationException($"FocusFense did not prove readback of the genuine playback interval: {lastSyncStatus}; pending={pendingCount2}.");
		}
	}

	internal async Task RunYoutubeBudgetMeterDisplaySmokeAsync(Action<string> report)
	{
		DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(20.0);
		ChromiumWebBrowser browser = null;
		string lastState = null;
		while (DateTimeOffset.UtcNow < deadline)
		{
			browser = _active?.Browser;
			if (browser != null && !browser.IsDisposed && browser.IsBrowserInitialized && browser.CanExecuteJavascriptInMainFrame && Uri.TryCreate(browser.GetBrowser()?.MainFrame?.Url, UriKind.Absolute, out Uri result) && result.Scheme == Uri.UriSchemeHttps && result.IdnHost.Equals("www.youtube.com", StringComparison.OrdinalIgnoreCase) && result.AbsolutePath == "/watch")
			{
				lastState = (await browser.EvaluateScriptAsync("JSON.stringify({api:typeof window.__3fSetYoutubeBudget,root:!!document.querySelector('#threef-focusfense-youtube-budget')})")).Result as string;
				if ((lastState?.Contains("\"api\":\"function\"", StringComparison.Ordinal) ?? false) && lastState.Contains("\"root\":true", StringComparison.Ordinal))
				{
					break;
				}
			}
			await Task.Delay(150);
		}
		if (browser != null && !browser.IsDisposed && browser.IsBrowserInitialized && browser.CanExecuteJavascriptInMainFrame)
		{
			string text = lastState;
			if (text != null && text.Contains("\"api\":\"function\"", StringComparison.Ordinal) && lastState.Contains("\"root\":true", StringComparison.Ordinal))
			{
				YoutubeBudgetSyncClient.BudgetSnapshot snapshot = _youtubeBudgetSync.GetSnapshot(DateTimeOffset.UtcNow)with
				{
					TodayUsedMs = 30000L,
					HourUsedMs = 30000L,
					Exceeded = false,
					SyncStatus = "QA display only"
				};
				JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync("(() => { window.__3fSetYoutubeBudget?.(" + YoutubeBudgetPageContract.Serialize(snapshot) + "); return JSON.stringify({daily:document.querySelector('#threef-focusfense-youtube-budget [data-daily]')?.textContent,hourly:document.querySelector('#threef-focusfense-youtube-budget [data-hourly]')?.textContent,source:document.querySelector('#threef-focusfense-youtube-budget [data-source]')?.textContent,sync:document.querySelector('#threef-focusfense-youtube-budget [data-sync]')?.textContent}); })()");
				if (!javascriptResponse.Success || !(javascriptResponse.Result is string text2) || !text2.Contains("30초 /", StringComparison.Ordinal) || !text2.Contains("QA display only", StringComparison.Ordinal))
				{
					throw new InvalidOperationException($"30-second YouTube usage display did not render atomically: success={javascriptResponse.Success} state={javascriptResponse.Result ?? javascriptResponse.Message ?? "missing"}");
				}
				if (_youtubeBudgetSync.PendingCount != 0)
				{
					throw new InvalidOperationException("Display-only QA unexpectedly created an interval outbox record.");
				}
				report("youtube-budget-display-only module=1.0.2 values=" + text2 + " accountWrite=false syntheticIntervalsAdded=0");
				return;
			}
		}
		throw new TimeoutException("YouTube meter page module did not mount in the isolated display smoke: " + (lastState ?? "missing"));
	}

	internal async Task RunPrivateUiSmokeAsync(Action<string> report, bool searchScanningEnabled = true, bool youtubeScanningEnabled = true)
	{
		bool googleImagesOnlyQa = string.Equals(Environment.GetEnvironmentVariable("3F_QA_GOOGLE_IMAGES_ONLY"), "1", StringComparison.Ordinal);
		Size[] array = new Size[5]
		{
			new Size(760, 520),
			new Size(1024, 680),
			new Size(1480, 960),
			new Size(1920, 1080),
			new Size(800, 600)
		};
		for (int i = 0; i < array.Length; i++)
		{
			Size size2 = (base.Size = array[i]);
			PerformLayout();
			_toolbar.PerformLayout();
			bool flag = _toolbar.Controls.Cast<Control>().All((Control control) => control.Left >= 0 && control.Top >= 0 && control.Right <= _toolbar.ClientSize.Width && control.Bottom <= _toolbar.ClientSize.Height);
			string[] value = (from Control control in _toolbar.Controls
				where control.Left < 0 || control.Top < 0 || control.Right > _toolbar.ClientSize.Width || control.Bottom > _toolbar.ClientSize.Height
				select $"{control.GetType().Name}:{control.Text}:{control.Bounds}").ToArray();
			using Bitmap bitmap = new Bitmap(Math.Max(1, _addressFrame.Width), Math.Max(1, _addressFrame.Height));
			_addressFrame.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
			int num = CountBorderColorPixels(bitmap, _addressFrame.BorderColor);
			report($"ui-resize size={size2.Width}x{size2.Height} toolbar={_toolbar.ClientSize.Width}x{_toolbar.ClientSize.Height} controlsFit={flag} overflow={string.Join(";", value)} addressBounds={_addressFrame.Bounds} borderPixels={num}");
			if (!flag || _addressFrame.Width < 200 || num < 20)
			{
				throw new InvalidOperationException($"Browser toolbar/address frame failed resize render at {size2.Width}x{size2.Height}.");
			}
		}
		base.Size = new Size(1480, 960);
		PerformLayout();
		_toolbar.PerformLayout();
		using (Bitmap bitmap2 = new Bitmap(Math.Max(1, _toolbar.Width), Math.Max(1, _toolbar.Height)))
		{
			_toolbar.DrawToBitmap(bitmap2, new Rectangle(Point.Empty, bitmap2.Size));
			string text = Path.Combine(_dataRoot, "Logs", "qa-toolbar-preview.png");
			bitmap2.Save(text, ImageFormat.Png);
			report($"toolbar-preview saved={Path.GetFileName(text)} dimensions={bitmap2.Width}x{bitmap2.Height}");
		}
		base.Size = new Size(800, 600);
		PerformLayout();
		report($"toolbar-stop-present={_toolbar.Controls.OfType<Button>().Any((Button button) => button.Text == "×")}");
		report($"address-start-page-empty={_address.Text.Length == 0} internal-data-url-hidden={GetDisplayAddress(BuildStartPageUrl()).Length == 0}");
		_address.Text = "https://example.com/";
		_address.Parent?.Focus();
		nint lParam = new IntPtr(655370);
		SendWindowMessage(_address.Handle, 513u, 1, lParam);
		SendWindowMessage(_address.Handle, 514u, IntPtr.Zero, lParam);
		bool value2 = _address.SelectionLength == _address.TextLength;
		report($"address-click-selectAll selected={value2} selection={_address.SelectionLength}/{_address.TextLength}");
		_address.Clear();
		await _rules.RefreshNowAsync();
		ChromiumWebBrowser browser = _active?.Browser;
		if (browser == null)
		{
			report("ui-navigation browser-missing");
			return;
		}
		await Task.Delay(2500);
		string text2 = browser.GetBrowser()?.MainFrame?.Url ?? "";
		report($"newtab-ready isDataPage={text2.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)} loading={browser.IsLoading}");
		JavascriptResponse armEnter = await browser.EvaluateScriptAsync("(() => { const form = document.querySelector('form[data-3f-search]'); const input = form?.querySelector('input[name=q]'); if (!form || !input) return false; window.__qaEnterSeen = false; window.__qaSubmitCount = 0; form.addEventListener('keydown', event => { if (event.key === 'Enter') window.__qaEnterSeen = true; }, true); form.addEventListener('submit', () => window.__qaSubmitCount++, true); input.value = '3F browser QA search'; input.focus(); return document.activeElement === input; })()");
		bool enterSent = false;
		IBrowser browser2 = browser.GetBrowser();
		object result;
		if (armEnter.Success)
		{
			result = armEnter.Result;
			if (result is bool && (bool)result && browser2 != null)
			{
				IBrowserHost host = browser2.GetHost();
				host.SendFocusEvent(setFocus: true);
				host.SendKeyEvent(256, 13, 1835009);
				host.SendKeyEvent(258, 13, 1835009);
				host.SendKeyEvent(257, 13, -1071906815);
				enterSent = true;
			}
		}
		DateTime enterDeadline = DateTime.UtcNow.AddSeconds(18.0);
		while (DateTime.UtcNow < enterDeadline && (!(browser.GetBrowser()?.MainFrame?.Url ?? "").Contains("google.com/search", StringComparison.OrdinalIgnoreCase) || browser.IsLoading))
		{
			await Task.Delay(300);
		}
		string searchUrl = browser.GetBrowser()?.MainFrame?.Url ?? "";
		JavascriptResponse pageText = await browser.EvaluateScriptAsync("document.body?.innerText?.slice(0,4000) || ''");
		JavascriptResponse enterEventState = await browser.EvaluateScriptAsync("`${window.__qaEnterSeen === true}:${window.__qaSubmitCount || 0}`");
		JavascriptResponse filterState = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fFocusFenseResultFilter || null)");
		string filterApplyDiagnostic = null;
		if (Uri.TryCreate(searchUrl, UriKind.Absolute, out Uri result2))
		{
			string text3 = _rules.CreateResultFilterScript(result2, searchScanningEnabled, youtubeScanningEnabled);
			if (text3 != null)
			{
				int num2 = text3.IndexOf("const cfg = JSON.parse(", StringComparison.Ordinal) + "const cfg = JSON.parse(".Length;
				int num3 = text3.IndexOf(");", num2, StringComparison.Ordinal);
				object obj;
				if (num2 < "const cfg = JSON.parse(".Length || num3 <= num2)
				{
					obj = "";
				}
				else
				{
					int i = num2;
					obj = text3.Substring(i, num3 - i);
				}
				string json = (string)obj;
				try
				{
					using JsonDocument jsonDocument = JsonDocument.Parse(JsonSerializer.Deserialize<string>(json) ?? "{}");
					string[] array2 = (from x in jsonDocument.RootElement.GetProperty("keywords").EnumerateArray()
						where x.ValueKind == JsonValueKind.String
						select x.GetString() ?? "").ToArray();
					bool value3 = array2.Any((string k) => k.Contains("주소모음", StringComparison.Ordinal) || k.Contains("주소 모음", StringComparison.Ordinal) || k.Contains("링크모음", StringComparison.Ordinal) || k.Contains("링크 모음", StringComparison.Ordinal));
					report($"google-images-filter-policy keywordCount={array2.Length} addressDirectory={value3}");
				}
				catch (Exception ex) when (((ex is JsonException || ex is InvalidOperationException) ? 1 : 0) != 0)
				{
					report("google-images-filter-policy decodeFailed=" + ex.GetType().Name);
				}
			}
			if (text3 == null)
			{
				filterApplyDiagnostic = "script-not-selected-by-policy";
			}
			else
			{
				JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync(text3, "focusfense://3f-result-filter-qa.js", 1);
				filterApplyDiagnostic = $"success={javascriptResponse.Success} message={javascriptResponse.Message ?? ""}";
				filterState = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fFocusFenseResultFilter || null)");
			}
		}
		object displayAddress = GetDisplayAddress(searchUrl);
		object obj2 = browser.IsLoading;
		JavascriptResponse javascriptResponse2 = await browser.EvaluateScriptAsync("document.title||''");
		report(string.Format("google-enter-before-filter-probe finalUrl={0} loading={1} title={2} filterApply={3} filterState={4}", displayAddress, obj2, javascriptResponse2.Result ?? "", filterApplyDiagnostic ?? "no-url", filterState.Result ?? "missing"));
		JavascriptResponse javascriptResponse3 = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fGoogleSerpPrepaintGuard || null)");
		DateTime guardDeadline = DateTime.UtcNow.AddSeconds(5.0);
		while (DateTime.UtcNow < guardDeadline && (!javascriptResponse3.Success || !(javascriptResponse3.Result is string text4) || !text4.Contains("\"released\":true", StringComparison.Ordinal)))
		{
			await Task.Delay(50);
			javascriptResponse3 = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fGoogleSerpPrepaintGuard || null)");
		}
		string text5 = javascriptResponse3.Result as string;
		report($"google-prepaint-guard success={javascriptResponse3.Success} state={text5 ?? "missing"}");
		if (!javascriptResponse3.Success || text5 == null || !text5.Contains("\"gated\":true", StringComparison.Ordinal) || !text5.Contains("\"released\":true", StringComparison.Ordinal) || ((filterApplyDiagnostic?.StartsWith("success=True", StringComparison.Ordinal) ?? false) && (text5.Contains("\"filterScanCount\":0", StringComparison.Ordinal) || !text5.Contains("\"filterScanCount\":", StringComparison.Ordinal))))
		{
			throw new InvalidOperationException("Google result prepaint guard did not confirm that results stayed gated through the initial FocusFense scan.");
		}
		JavascriptResponse filterProbeSeed = await browser.EvaluateScriptAsync("(() => { const root=document.createElement('div'); root.id='3f-focusfense-search-probe'; root.innerHTML='<div class=\"MjjYud\" id=\"3f-ff-domain\"><a href=\"https://jusomoa.net/\"><h3>주소모아 | 주소모음 링크 안내</h3></a></div><div class=\"MjjYud\" id=\"3f-ff-keyword\"><a href=\"https://example.net/safe\"><h3>bikini 3F QA blocked keyword</h3></a></div><div class=\"MjjYud\" id=\"3f-ff-allow\"><a href=\"https://example.net/allowed\"><h3>3F QA allowed result</h3></a></div>'; (document.querySelector('#search,#rso,main')||document.body).append(root); return true; })()");
		await Task.Delay(600);
		JavascriptResponse javascriptResponse4 = await browser.EvaluateScriptAsync("(function(){var d=document.getElementById('3f-ff-domain'),k=document.getElementById('3f-ff-keyword'),a=document.getElementById('3f-ff-allow');return JSON.stringify({domain:d?d.style.display:'missing',keyword:k?k.style.display:'missing',allowed:a?(a.style.display||'visible'):'missing',filter:window.__3fFocusFenseResultFilter});})()");
		DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(57, 4);
		defaultInterpolatedStringHandler.AppendLiteral("google-result-filter probeSeed=");
		result = filterProbeSeed.Result;
		defaultInterpolatedStringHandler.AppendFormatted(result is bool && (bool)result);
		defaultInterpolatedStringHandler.AppendLiteral(" success=");
		defaultInterpolatedStringHandler.AppendFormatted(javascriptResponse4.Success);
		defaultInterpolatedStringHandler.AppendLiteral(" message=");
		defaultInterpolatedStringHandler.AppendFormatted(javascriptResponse4.Message ?? "");
		defaultInterpolatedStringHandler.AppendLiteral(" result=");
		defaultInterpolatedStringHandler.AppendFormatted<object>(javascriptResponse4.Result ?? "missing");
		report(defaultInterpolatedStringHandler.ToStringAndClear());
		if (!javascriptResponse4.Success || !(javascriptResponse4.Result is string text6) || (searchScanningEnabled && (!text6.Contains("\"domain\":\"none\"", StringComparison.Ordinal) || !text6.Contains("\"keyword\":\"none\"", StringComparison.Ordinal) || !text6.Contains("\"allowed\":\"visible\"", StringComparison.Ordinal))) || (!searchScanningEnabled && (!text6.Contains("\"domain\":\"\"", StringComparison.Ordinal) || !text6.Contains("\"keyword\":\"\"", StringComparison.Ordinal))))
		{
			throw new InvalidOperationException("FocusFense search result filtering did not hide matching domain/keyword cards while preserving an allowed card.");
		}
		JavascriptResponse imageModeReady = await browser.EvaluateScriptAsync("(() => { history.replaceState({}, '', '/search?tbm=isch&q=3F'); const root=document.createElement('div'); root.id='3f-focusfense-image-probe'; root.innerHTML='<div class=\"isv-r\" id=\"3f-ff-image-domain\"><a href=\"https://www.google.com/imgres?imgurl=https%3A%2F%2Fjusomoa.net%2Fimage.jpg&amp;imgrefurl=https%3A%2F%2Fjusomoa.net%2Fgallery\"><img src=\"data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==\"><span>safe image title</span></a></div><div class=\"isv-r\" id=\"3f-ff-image-keyword\"><a href=\"https://example.net/image.jpg\"><img src=\"data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==\"><span>bikini blocked keyword image</span></a></div><div class=\"isv-r\" id=\"3f-ff-image-allow\"><a href=\"https://example.net/allowed.jpg\"><img src=\"data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==\"><span>neutral allowed image</span></a></div>'; (document.querySelector('#search,#rso,main')||document.body).append(root); window.__3fFocusFenseResultFilter?.rescan?.(); return location.pathname === '/search' && new URLSearchParams(location.search).get('tbm') === 'isch'; })()");
		await Task.Delay(500);
		JavascriptResponse javascriptResponse5 = await browser.EvaluateScriptAsync("(function(){var d=document.getElementById('3f-ff-image-domain'),k=document.getElementById('3f-ff-image-keyword'),a=document.getElementById('3f-ff-image-allow');return JSON.stringify({imageMode:new URLSearchParams(location.search).get('tbm'),imageDomain:d?d.style.display:'missing',imageKeyword:k?k.style.display:'missing',imageAllowed:a?(a.style.display||'visible'):'missing',filter:window.__3fFocusFenseResultFilter});})()");
		defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(51, 3);
		defaultInterpolatedStringHandler.AppendLiteral("google-images-result-filter ready=");
		result = imageModeReady.Result;
		defaultInterpolatedStringHandler.AppendFormatted(result is bool && (bool)result);
		defaultInterpolatedStringHandler.AppendLiteral(" success=");
		defaultInterpolatedStringHandler.AppendFormatted(javascriptResponse5.Success);
		defaultInterpolatedStringHandler.AppendLiteral(" result=");
		defaultInterpolatedStringHandler.AppendFormatted<object>(javascriptResponse5.Result ?? "missing");
		report(defaultInterpolatedStringHandler.ToStringAndClear());
		if (!javascriptResponse5.Success || !(javascriptResponse5.Result is string text7) || !text7.Contains("\"imageMode\":\"isch\"", StringComparison.Ordinal) || (searchScanningEnabled && (!text7.Contains("\"imageDomain\":\"none\"", StringComparison.Ordinal) || !text7.Contains("\"imageKeyword\":\"none\"", StringComparison.Ordinal) || !text7.Contains("\"imageAllowed\":\"visible\"", StringComparison.Ordinal))))
		{
			throw new InvalidOperationException("Google Images DOM cards did not filter a nested imgres adult-domain target and a blocked keyword while preserving an allowed image card.");
		}
		if (searchScanningEnabled)
		{
			JavascriptResponse blockedQueryReady = await browser.EvaluateScriptAsync("(() => { const r=document.createElement('main'); r.id='islmp'; r.dataset.threefQueryRootProbe='1'; r.style.setProperty('display','grid','important'); r.innerHTML='<div class=\"unrecognized-google-image-card\">neutral image card</div>'; document.body.prepend(r); history.replaceState({}, '', '/search?tbm=isch&q=%EC%A3%BC%EC%86%8C+link'); window.__3fFocusFenseResultFilter?.rescan?.(); return true; })()");
			await Task.Delay(300);
			JavascriptResponse blockedQueryProbe = await browser.EvaluateScriptAsync("(function(){var a=document.getElementById('3f-ff-image-allow'),r=document.querySelector('[data-threef-query-root-probe]'),f=window.__3fFocusFenseResultFilter;return JSON.stringify({query:new URLSearchParams(location.search).get('q'),page:f?.page,queryBlocked:f?.queryBlocked,allowed:a?a.style.display:'missing',resultRoot:r?.style.display,rootPriority:r?.style.getPropertyPriority('display')});})()");
			report($"google-images-blocked-query-probe {blockedQueryProbe.Result ?? blockedQueryProbe.Message ?? "missing"}");
			result = blockedQueryReady.Result;
			if (!(result is bool) || !(bool)result || !blockedQueryProbe.Success || !(blockedQueryProbe.Result is string text8) || !text8.Contains("\"queryBlocked\":true", StringComparison.Ordinal) || !text8.Contains("\"allowed\":\"none\"", StringComparison.Ordinal) || !text8.Contains("\"resultRoot\":\"none\"", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("A blocked Google Images query did not hide neutral results outside the known card classes.");
			}
			JavascriptResponse allowedQueryReady = await browser.EvaluateScriptAsync("(() => { history.replaceState({}, '', '/search?tbm=isch&q=3F'); window.__3fFocusFenseResultFilter?.rescan?.(); return true; })()");
			await Task.Delay(300);
			JavascriptResponse javascriptResponse6 = await browser.EvaluateScriptAsync("(function(){var d=document.getElementById('3f-ff-image-domain'),k=document.getElementById('3f-ff-image-keyword'),a=document.getElementById('3f-ff-image-allow'),r=document.querySelector('[data-threef-query-root-probe]');return JSON.stringify({query:new URLSearchParams(location.search).get('q'),queryBlocked:window.__3fFocusFenseResultFilter?.queryBlocked,domain:d?d.style.display:'missing',keyword:k?k.style.display:'missing',allowed:a?(a.style.display||'visible'):'missing',resultRoot:r?.style.display,rootPriority:r?.style.getPropertyPriority('display')});})()");
			report($"google-images-query-transition blocked={blockedQueryProbe.Result ?? "missing"} restored={javascriptResponse6.Result ?? "missing"}");
			result = allowedQueryReady.Result;
			if (!(result is bool) || !(bool)result || !javascriptResponse6.Success || !(javascriptResponse6.Result is string text9) || !text9.Contains("\"queryBlocked\":false", StringComparison.Ordinal) || !text9.Contains("\"domain\":\"none\"", StringComparison.Ordinal) || !text9.Contains("\"keyword\":\"none\"", StringComparison.Ordinal) || !text9.Contains("\"allowed\":\"visible\"", StringComparison.Ordinal) || !text9.Contains("\"resultRoot\":\"grid\"", StringComparison.Ordinal) || !text9.Contains("\"rootPriority\":\"important\"", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("Changing to an allowed Google Images query did not restore the neutral result while retaining domain and card-keyword blocks.");
			}
			JavascriptResponse udmBlockedReady = await browser.EvaluateScriptAsync("(() => { history.replaceState({}, '', '/search?udm=2&q=%EC%A3%BC%EC%86%8C+link'); window.__3fFocusFenseResultFilter?.rescan?.(); return true; })()");
			await Task.Delay(300);
			JavascriptResponse javascriptResponse7 = await browser.EvaluateScriptAsync("(function(){var r=document.querySelector('[data-threef-query-root-probe]'),f=window.__3fFocusFenseResultFilter;return JSON.stringify({imageMode:new URLSearchParams(location.search).get('udm'),queryBlocked:f?.queryBlocked,resultRoot:r?.style.display});})()");
			report($"google-images-udm-blocked {javascriptResponse7.Result ?? "missing"}");
			result = udmBlockedReady.Result;
			if (!(result is bool) || !(bool)result || !javascriptResponse7.Success || !(javascriptResponse7.Result is string text10) || !text10.Contains("\"imageMode\":\"2\"", StringComparison.Ordinal) || !text10.Contains("\"queryBlocked\":true", StringComparison.Ordinal) || !text10.Contains("\"resultRoot\":\"none\"", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("Google Images udm=2 did not hide the neutral result root for a blocked query.");
			}
			await browser.EvaluateScriptAsync("(() => { window.__3fGoogleSerpPrepaintGuard={gated:true,released:false,blockedQuery:false,filterScanCount:0,hiddenCount:0}; const s=document.createElement('style'); s.setAttribute('data-3f-google-serp-prepaint','1'); document.documentElement.append(s); return true; })()");
			await browser.EvaluateScriptAsync(GoogleSerpPrepaintGuard.ReleaseScript(requireFilter: true), "focusfense://3f-google-images-prepaint-release.js", 1);
			JavascriptResponse javascriptResponse8 = await browser.EvaluateScriptAsync("JSON.stringify({released:window.__3fGoogleSerpPrepaintGuard?.released,gateBlockedQuery:window.__3fGoogleSerpPrepaintGuard?.blockedQuery,filterPage:window.__3fFocusFenseResultFilter?.page,queryBlocked:window.__3fFocusFenseResultFilter?.queryBlocked,root:document.querySelector('[data-threef-query-root-probe]')?.style.display,guardStyle:!!document.querySelector('style[data-3f-google-serp-prepaint]')})");
			if (!javascriptResponse8.Success || !(javascriptResponse8.Result is string text11) || !text11.Contains("\"released\":false", StringComparison.Ordinal) || !text11.Contains("\"gateBlockedQuery\":true", StringComparison.Ordinal) || !text11.Contains("\"filterPage\":\"google-images\"", StringComparison.Ordinal) || !text11.Contains("\"queryBlocked\":true", StringComparison.Ordinal) || !text11.Contains("\"root\":\"none\"", StringComparison.Ordinal) || !text11.Contains("\"guardStyle\":true", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("Google Images results became visible while the active FF query was blocked.");
			}
			report($"google-images-prepaint-held {javascriptResponse8.Result}");
			JavascriptResponse udmAllowedReady = await browser.EvaluateScriptAsync("(() => { history.replaceState({}, '', '/search?udm=2&q=3F'); window.__3fFocusFenseResultFilter?.rescan?.(); return true; })()");
			await Task.Delay(300);
			await browser.EvaluateScriptAsync(GoogleSerpPrepaintGuard.ReleaseScript(requireFilter: true), "focusfense://3f-google-images-allowed-release.js", 1);
			JavascriptResponse javascriptResponse9 = await browser.EvaluateScriptAsync("(function(){var r=document.querySelector('[data-threef-query-root-probe]');return JSON.stringify({queryBlocked:window.__3fFocusFenseResultFilter?.queryBlocked,resultRoot:r?.style.display,rootPriority:r?.style.getPropertyPriority('display'),gateReleased:window.__3fGoogleSerpPrepaintGuard?.released,guardStyle:!!document.querySelector('style[data-3f-google-serp-prepaint]')});})()");
			result = udmAllowedReady.Result;
			if (!(result is bool) || !(bool)result || !javascriptResponse9.Success || !(javascriptResponse9.Result is string text12) || !text12.Contains("\"queryBlocked\":false", StringComparison.Ordinal) || !text12.Contains("\"resultRoot\":\"grid\"", StringComparison.Ordinal) || !text12.Contains("\"rootPriority\":\"important\"", StringComparison.Ordinal) || !text12.Contains("\"gateReleased\":true", StringComparison.Ordinal) || !text12.Contains("\"guardStyle\":false", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("Changing udm=2 to an allowed query did not restore results and release the Google prepaint gate.");
			}
			report($"google-images-udm-allowed {javascriptResponse9.Result}");
			JavascriptResponse webSearchReady = await browser.EvaluateScriptAsync("(() => { history.replaceState({}, '', '/search?q=%EC%A3%BC%EC%86%8C+link'); window.__3fFocusFenseResultFilter?.rescan?.(); return true; })()");
			await Task.Delay(300);
			JavascriptResponse javascriptResponse10 = await browser.EvaluateScriptAsync("(function(){var r=document.querySelector('[data-threef-query-root-probe]');return JSON.stringify({page:window.__3fFocusFenseResultFilter?.page,queryBlocked:window.__3fFocusFenseResultFilter?.queryBlocked,resultRoot:r?.style.display});})()");
			result = webSearchReady.Result;
			if (!(result is bool) || !(bool)result || !javascriptResponse10.Success || !(javascriptResponse10.Result is string text13) || !text13.Contains("\"queryBlocked\":false", StringComparison.Ordinal) || !text13.Contains("\"resultRoot\":\"grid\"", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("A normal Google web search was incorrectly treated as a blocked Google Images query.");
			}
			report($"google-web-search-negative-control {javascriptResponse10.Result}");
			await browser.EvaluateScriptAsync("document.querySelector('[data-threef-query-root-probe]')?.remove()");
		}
		await browser.EvaluateScriptAsync("document.querySelector('#3f-focusfense-search-probe')?.remove()");
		string value4 = (searchUrl.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase) ? "3f.newtab" : searchUrl);
		bool flag2 = filterState.Result is string text14 && text14 != "null";
		defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(95, 7);
		defaultInterpolatedStringHandler.AppendLiteral("newtab-enter focused=");
		result = armEnter.Result;
		defaultInterpolatedStringHandler.AppendFormatted(result is bool && (bool)result);
		defaultInterpolatedStringHandler.AppendLiteral(" keyDispatched=");
		defaultInterpolatedStringHandler.AppendFormatted(enterSent);
		defaultInterpolatedStringHandler.AppendLiteral(" events=");
		defaultInterpolatedStringHandler.AppendFormatted<object>(enterEventState.Result ?? "unknown");
		defaultInterpolatedStringHandler.AppendLiteral(" finalUrl=");
		defaultInterpolatedStringHandler.AppendFormatted(value4);
		defaultInterpolatedStringHandler.AppendLiteral(" loaded=");
		defaultInterpolatedStringHandler.AppendFormatted(pageText.Success && !browser.IsLoading);
		defaultInterpolatedStringHandler.AppendLiteral(" resultFilter=");
		defaultInterpolatedStringHandler.AppendFormatted<object>(filterState.Result ?? "missing");
		defaultInterpolatedStringHandler.AppendLiteral(" focusfense-status=");
		defaultInterpolatedStringHandler.AppendFormatted(_status.Text);
		report(defaultInterpolatedStringHandler.ToStringAndClear());
		if (!searchUrl.Contains("google.com/search", StringComparison.OrdinalIgnoreCase) || !pageText.Success || !filterState.Success || (searchScanningEnabled ? (!flag2) : flag2))
		{
			throw new InvalidOperationException("Google Enter search did not reach a results page with the FocusFense filter active.");
		}
		if (googleImagesOnlyQa)
		{
			browser.Load(BuildStartPageUrl());
			await Task.Delay(500);
			report("google-images-focused-smoke completed all phases");
			return;
		}
		browser.Load(BuildStartPageUrl());
		await Task.Delay(1800);
		JavascriptResponse clickSubmit = await browser.EvaluateScriptAsync("(() => { const form = document.querySelector('form[data-3f-search]'); const input = form?.querySelector('input[name=q]'); const button = form?.querySelector('button[type=submit]'); if (!form || !input || !button) return false; window.__qaSubmitCount = 0; form.addEventListener('submit', () => window.__qaSubmitCount++, true); input.value = '3F browser QA click search'; button.click(); return true; })()");
		DateTime clickDeadline = DateTime.UtcNow.AddSeconds(18.0);
		while (DateTime.UtcNow < clickDeadline && (!(browser.GetBrowser()?.MainFrame?.Url ?? "").Contains("google.com/search", StringComparison.OrdinalIgnoreCase) || browser.IsLoading))
		{
			await Task.Delay(300);
		}
		string clickUrl = browser.GetBrowser()?.MainFrame?.Url ?? "";
		string clickAddress = (clickUrl.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase) ? "3f.newtab" : clickUrl);
		JavascriptResponse clickCount = await browser.EvaluateScriptAsync("window.__qaSubmitCount || 0");
		JavascriptResponse javascriptResponse11 = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fFocusFenseResultFilter || null)");
		bool flag3 = javascriptResponse11.Result is string text15 && text15 != "null";
		defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(75, 5);
		defaultInterpolatedStringHandler.AppendLiteral("newtab-click activated=");
		result = clickSubmit.Result;
		defaultInterpolatedStringHandler.AppendFormatted(result is bool && (bool)result);
		defaultInterpolatedStringHandler.AppendLiteral(" submits=");
		defaultInterpolatedStringHandler.AppendFormatted<object>(clickCount.Result ?? ((object)0));
		defaultInterpolatedStringHandler.AppendLiteral(" finalUrl=");
		defaultInterpolatedStringHandler.AppendFormatted(clickAddress);
		defaultInterpolatedStringHandler.AppendLiteral(" resultFilter=");
		defaultInterpolatedStringHandler.AppendFormatted<object>(javascriptResponse11.Result ?? "missing");
		defaultInterpolatedStringHandler.AppendLiteral(" focusfense-status=");
		defaultInterpolatedStringHandler.AppendFormatted(_status.Text);
		report(defaultInterpolatedStringHandler.ToStringAndClear());
		if (!clickUrl.Contains("google.com/search", StringComparison.OrdinalIgnoreCase) || (searchScanningEnabled ? (!flag3) : flag3))
		{
			throw new InvalidOperationException("Google submit-button search did not reach a results page with the FocusFense filter active.");
		}
		_address.Text = "https://www.google.com/";
		bool googleHomeEnter = DispatchAddressEnterForQa();
		await Task.Delay(2500);
		string googleHome = browser.GetBrowser()?.MainFrame?.Url ?? "";
		JavascriptResponse javascriptResponse12 = await browser.EvaluateScriptAsync("document.title || ''");
		report($"google-home keyEventSeen={googleHomeEnter} cleared={_address.Text.Length == 0} finalUrl={googleHome} title={javascriptResponse12.Result ?? ""} loading={browser.IsLoading} stale-block-cleared={!_status.Text.Contains("FocusFense blocked", StringComparison.OrdinalIgnoreCase)} focusfense-status={_status.Text}");
		_address.Text = "https://www.bing.com/";
		bool bingHomeEnter = DispatchAddressEnterForQa();
		await Task.Delay(2500);
		report($"address-url-bing keyEventSeen={bingHomeEnter} finalUrl={browser.GetBrowser()?.MainFrame?.Url ?? ""} canGoBack={browser.GetBrowser()?.CanGoBack} loading={browser.IsLoading} focusfense-status={_status.Text}");
		browser.Back();
		await Task.Delay(1800);
		report($"history-back finalUrl={browser.GetBrowser()?.MainFrame?.Url ?? ""} canGoForward={browser.GetBrowser()?.CanGoForward} loading={browser.IsLoading}");
		browser.Forward();
		await Task.Delay(1800);
		report($"history-forward finalUrl={browser.GetBrowser()?.MainFrame?.Url ?? ""} loading={browser.IsLoading}");
		browser.Reload();
		await Task.Delay(1800);
		report($"reload finalUrl={browser.GetBrowser()?.MainFrame?.Url ?? ""} loading={browser.IsLoading}");
		_address.Text = "3F browser QA address search";
		bool addressEnterSeen = DispatchAddressEnterForQa();
		await Task.Delay(1500);
		string text16 = browser.GetBrowser()?.MainFrame?.Url ?? "";
		report($"address-enter keyEventSeen={addressEnterSeen} addressText={_address.Text} finalUrl={text16} focusfense-status={_status.Text}");
		if (!string.Equals(_address.Text, GetDisplayAddress(text16), StringComparison.Ordinal))
		{
			throw new InvalidOperationException("Address bar did not replace the submitted query with the settled destination URL.");
		}
		_address.Text = "https://www.youtube.com/results?search_query=3F";
		AddressKeyDown(_address, new KeyEventArgs(Keys.Return));
		DateTime youtubeSearchDeadline = DateTime.UtcNow.AddSeconds(18.0);
		while (DateTime.UtcNow < youtubeSearchDeadline && (!(browser.GetBrowser()?.MainFrame?.Url ?? "").Contains("youtube.com/results", StringComparison.OrdinalIgnoreCase) || browser.IsLoading))
		{
			await Task.Delay(300);
		}
		JavascriptResponse javascriptResponse13 = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fFocusFenseResultFilter || null)");
		bool flag4 = javascriptResponse13.Result is string text17 && text17 != "null";
		string text18 = browser.GetBrowser()?.MainFrame?.Url ?? "";
		bool flag5 = string.Equals(_address.Text, GetDisplayAddress(text18), StringComparison.Ordinal);
		report($"youtube-search-result-filter route={text18} filter={javascriptResponse13.Result ?? "missing"} success={javascriptResponse13.Success}");
		report($"youtube-address-shows-destination={flag5} address={_address.Text} finalUrl={text18} focusfense-status={_status.Text}");
		if (!(browser.GetBrowser()?.MainFrame?.Url ?? "").Contains("youtube.com/results", StringComparison.OrdinalIgnoreCase) || (youtubeScanningEnabled ? (!flag4) : flag4))
		{
			throw new InvalidOperationException("YouTube search did not reach a results page with selective FocusFense filtering active.");
		}
		if (!flag5)
		{
			throw new InvalidOperationException("Address bar did not display the settled YouTube search URL.");
		}
		_address.Text = "https://www.youtube.com/watch?v=0ucghClyrrk";
		bool blockedYoutubeEnter = DispatchAddressEnterForQa();
		await Task.Delay(500);
		report($"youtube-rule-block keyEventSeen={blockedYoutubeEnter} status={_status.Text} currentUrl={browser.GetBrowser()?.MainFrame?.Url ?? ""}");
		if (!_status.Text.Contains("FocusFense blocked", StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("A YouTube video listed in the current FocusFense snapshot was not blocked with an explicit notice.");
		}
		_address.Text = "https://www.youtube.com/";
		bool youtubeHomeEnter = DispatchAddressEnterForQa();
		DateTime youtubeHomeDeadline = DateTime.UtcNow.AddSeconds(18.0);
		while (DateTime.UtcNow < youtubeHomeDeadline && (!(browser.GetBrowser()?.MainFrame?.Url ?? "").Equals("https://www.youtube.com/", StringComparison.OrdinalIgnoreCase) || browser.IsLoading))
		{
			await Task.Delay(300);
		}
		JavascriptResponse javascriptResponse14 = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fFocusFenseResultFilter || null)");
		bool flag6 = javascriptResponse14.Result is string text19 && text19 != "null";
		report($"youtube-home keyEventSeen={youtubeHomeEnter} cleared={_address.Text.Length == 0} finalUrl={browser.GetBrowser()?.MainFrame?.Url ?? ""} filter={javascriptResponse14.Result ?? "missing"} focusfense-status={_status.Text}");
		if (!(browser.GetBrowser()?.MainFrame?.Url ?? "").Equals("https://www.youtube.com/", StringComparison.OrdinalIgnoreCase) || (youtubeScanningEnabled ? (!flag6) : flag6))
		{
			throw new InvalidOperationException("YouTube home feed did not load with selective FocusFense filtering active.");
		}
		_address.Text = "https://www.youtube.com/watch?v=aqz-KE-bpKQ";
		bool youtubeWatchEnter = DispatchAddressEnterForQa();
		await Task.Delay(5000);
		JavascriptResponse youtubeTitle = await browser.EvaluateScriptAsync("document.title || ''");
		JavascriptResponse youtubePlayer = await browser.EvaluateScriptAsync("(async () => { const v = document.querySelector('video'); if (!v) return 'missing'; v.muted = true; try { await v.play(); } catch (e) { return `play-rejected:${e.name}`; } return 'play-requested'; })()");
		await Task.Delay(3000);
		JavascriptResponse samplerState = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fYoutubeBudgetObserverState || null)");
		JavascriptResponse youtubeMedia = await browser.EvaluateScriptAsync("(() => { const v = document.querySelector('video'); return v ? JSON.stringify({paused:v.paused, currentTime:v.currentTime, readyState:v.readyState, duration:Number.isFinite(v.duration)?v.duration:null, error:v.error?.code ?? null}) : 'missing'; })()");
		report($"youtube-budget-sampler-state {samplerState.Result ?? "missing"}");
		if (!(samplerState.Result is string text20) || !text20.Contains("\"samplingMode\":\"media-events\"", StringComparison.Ordinal) || !text20.Contains("\"timeupdateBound\":true", StringComparison.Ordinal) || !text20.Contains("\"lastSampleEvent\":\"timeupdate\"", StringComparison.Ordinal))
		{
			throw new InvalidOperationException("YouTube media-event observer did not receive a timeupdate during sample video playback.");
		}
		JsonDocument jsonDocument2 = JsonDocument.Parse(text20);
		int sampleCountBeforePause = jsonDocument2.RootElement.GetProperty("sampleCount").GetInt32();
		jsonDocument2.Dispose();
		await Task.Delay(2200);
		JsonDocument obj3 = (((await browser.EvaluateScriptAsync("JSON.stringify(window.__3fYoutubeBudgetObserverState || null)")).Result is string json2) ? JsonDocument.Parse(json2) : null);
		int num4 = obj3?.RootElement.GetProperty("sampleCount").GetInt32() ?? 0;
		obj3?.Dispose();
		report($"youtube-budget-sampler mode=media-events initialSamples={sampleCountBeforePause} sustainedSamples={num4}");
		if (num4 <= sampleCountBeforePause)
		{
			throw new InvalidOperationException("YouTube media-event sampling did not continue during playback.");
		}
		AddTab("https://www.youtube.com/watch?v=aqz-KE-bpKQ", activate: false);
		BrowserTab backgroundBudgetTab = _browserTabs.Last();
		ChromiumWebBrowser backgroundBudgetBrowser = backgroundBudgetTab.Browser ?? throw new InvalidOperationException("Background YouTube QA tab has no browser.");
		DateTime backgroundDeadline = DateTime.UtcNow.AddSeconds(20.0);
		string backgroundPlayerState = null;
		while (DateTime.UtcNow < backgroundDeadline)
		{
			if (!backgroundBudgetBrowser.IsBrowserInitialized || !backgroundBudgetBrowser.CanExecuteJavascriptInMainFrame || !string.Equals(backgroundBudgetBrowser.GetBrowser()?.MainFrame?.Url, "https://www.youtube.com/watch?v=aqz-KE-bpKQ", StringComparison.OrdinalIgnoreCase))
			{
				await Task.Delay(300);
				continue;
			}
			try
			{
				backgroundPlayerState = (await backgroundBudgetBrowser.EvaluateScriptAsync("(async()=>{const v=document.querySelector('video');if(!v||typeof window.__3fSetYoutubeBudget!=='function')return null;v.muted=true;try{await v.play()}catch{}return JSON.stringify({paused:v.paused,time:v.currentTime,ready:v.readyState})})()")).Result as string;
			}
			catch (InvalidOperationException)
			{
				await Task.Delay(300);
				continue;
			}
			if (backgroundPlayerState != null)
			{
				using JsonDocument jsonDocument3 = JsonDocument.Parse(backgroundPlayerState);
				if (jsonDocument3.RootElement.GetProperty("paused").ValueKind == JsonValueKind.False && jsonDocument3.RootElement.GetProperty("time").GetDouble() > 0.0)
				{
					break;
				}
			}
			await Task.Delay(300);
		}
		if (backgroundPlayerState == null)
		{
			throw new InvalidOperationException("The isolated background YouTube tab did not expose its player and budget module.");
		}
		long num5 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		for (int j = 0; j < 10; j++)
		{
			long num6 = (_dailyYoutubeBudgetQa ? (num5 - (long)(20 + (9 - j) * 2) * 60000L) : (num5 - (long)(9 - j) * 60000L));
			_youtubeBudgetSync.AddVerifiedInterval(num6 - 60000, num6);
		}
		YoutubeBudgetSyncClient.BudgetSnapshot syntheticSnapshot = _youtubeBudgetSync.GetSnapshot(DateTimeOffset.UtcNow);
		if (!syntheticSnapshot.Exceeded || ((!_dailyYoutubeBudgetQa) ? ((double)syntheticSnapshot.HourUsedMs < syntheticSnapshot.HourlyLimitMinutes * 60000.0) : ((double)syntheticSnapshot.TodayUsedMs < syntheticSnapshot.DailyLimitMinutes * 60000.0 || (double)syntheticSnapshot.HourUsedMs >= syntheticSnapshot.HourlyLimitMinutes * 60000.0)))
		{
			throw new InvalidOperationException(_dailyYoutubeBudgetQa ? "Isolated synthetic YouTube intervals did not exceed the daily-only limit." : "Isolated synthetic YouTube intervals did not exceed the configured rolling-hour limit.");
		}
		YoutubeBudgetSyncClient.BudgetSnapshot snapshot = syntheticSnapshot with
		{
			TodayUsedMs = 30000L,
			HourUsedMs = 30000L,
			Exceeded = false
		};
		JavascriptResponse shortUsageApply = await browser.EvaluateScriptAsync("window.__3fSetYoutubeBudget?.(" + YoutubeBudgetPageContract.Serialize(snapshot) + "); true");
		JavascriptResponse javascriptResponse15 = await browser.EvaluateScriptAsync("JSON.stringify({daily:document.querySelector('#threef-focusfense-youtube-budget [data-daily]')?.textContent,hourly:document.querySelector('#threef-focusfense-youtube-budget [data-hourly]')?.textContent})");
		if (!shortUsageApply.Success || !(javascriptResponse15.Result is string text21) || !text21.Contains("30초 /", StringComparison.Ordinal))
		{
			throw new InvalidOperationException($"Short YouTube usage was rounded down in the meter: {javascriptResponse15.Result ?? shortUsageApply.Message ?? "missing"}");
		}
		report("youtube-budget-short-usage-display version=1.0.2 values=" + text21);
		BrowserTab tab = _active ?? throw new InvalidOperationException("The isolated YouTube QA tab is not active.");
		EnforceYoutubeBudget(tab, browser);
		await Task.Delay(250);
		YoutubeBudgetSyncClient.BudgetSnapshot enforcedSnapshot = _youtubeBudgetSync.GetSnapshot(DateTimeOffset.UtcNow);
		JavascriptResponse enforcementDisplay = await browser.EvaluateScriptAsync("window.__3fSetYoutubeBudget?.(" + YoutubeBudgetPageContract.Serialize(enforcedSnapshot with
		{
			Exceeded = true
		}) + "); true");
		if (!enforcementDisplay.Success)
		{
			throw new InvalidOperationException("Could not refresh the paused YouTube quota display: " + enforcementDisplay.Message);
		}
		JavascriptResponse javascriptResponse16 = await backgroundBudgetBrowser.EvaluateScriptAsync("(async()=>{const v=document.querySelector('video');if(!v)return JSON.stringify({video:false});let replayBlocked=false;try{await v.play()}catch{}await new Promise(r=>setTimeout(r,150));return JSON.stringify({video:true,paused:v.paused,replayBlocked:v.paused})})()");
		using (JsonDocument backgroundStopCheck = ((javascriptResponse16.Result is string json3) ? JsonDocument.Parse(json3) : null))
		{
			if (backgroundStopCheck == null || !backgroundStopCheck.RootElement.TryGetProperty("paused", out var value5) || value5.ValueKind != JsonValueKind.True || !backgroundStopCheck.RootElement.TryGetProperty("replayBlocked", out var value6) || value6.ValueKind != JsonValueKind.True)
			{
				throw new InvalidOperationException($"YouTube quota did not stop and block replay in a background tab: {javascriptResponse16.Result ?? "missing"}");
			}
			report($"youtube-budget-all-tabs background-tab-paused={value5.GetBoolean()} background-replay-blocked={value6.GetBoolean()}");
			CloseTab(backgroundBudgetTab);
			await Task.Delay(250);
			JavascriptResponse javascriptResponse17 = await browser.EvaluateScriptAsync("(async () => { const root=document.querySelector('#threef-focusfense-youtube-budget'); const api=typeof window.__3fSetYoutubeBudget; const v=document.querySelector('video'); if (!root || api!=='function' || !v) return JSON.stringify({visible:false,api,root:!!root,video:!!v,path:location.pathname}); let replayBlocked=false; try { await v.play(); } catch {} await new Promise(resolve=>setTimeout(resolve,150)); replayBlocked=v.paused; return JSON.stringify({visible:root.innerText.includes('오늘')&&root.innerText.includes('최근 1시간'),daily:root.querySelector('[data-daily]')?.textContent,hourly:root.querySelector('[data-hourly]')?.textContent,limitMessage:root.innerText.includes('한도에 도달'),paused:v.paused===true,replayBlocked}); })()");
			JsonDocument jsonDocument4 = ((javascriptResponse17.Success && javascriptResponse17.Result is string json4) ? JsonDocument.Parse(json4) : null);
			string value7 = FormatBudgetValue(enforcedSnapshot.TodayUsedMs, showSeconds: true) + " / " + FormatBudgetValue((long)(enforcedSnapshot.DailyLimitMinutes * 60000.0), showSeconds: false);
			string value8 = FormatBudgetValue(enforcedSnapshot.HourUsedMs, showSeconds: true) + " / " + FormatBudgetValue((long)(enforcedSnapshot.HourlyLimitMinutes * 60000.0), showSeconds: false);
			if (jsonDocument4 != null && jsonDocument4.RootElement.TryGetProperty("visible", out var value9) && value9.ValueKind == JsonValueKind.True && jsonDocument4.RootElement.TryGetProperty("daily", out var value10))
			{
				string @string = value10.GetString();
				if (@string != null && @string.StartsWith(value7, StringComparison.Ordinal) && jsonDocument4.RootElement.TryGetProperty("hourly", out var value11))
				{
					string string2 = value11.GetString();
					if (string2 != null && string2.StartsWith(value8, StringComparison.Ordinal) && jsonDocument4.RootElement.TryGetProperty("limitMessage", out var value12) && value12.ValueKind == JsonValueKind.True && jsonDocument4.RootElement.TryGetProperty("paused", out var value13) && value13.ValueKind == JsonValueKind.True && jsonDocument4.RootElement.TryGetProperty("replayBlocked", out var value14) && value14.ValueKind == JsonValueKind.True)
					{
						report($"youtube-budget-host-enforcement mode={(_dailyYoutubeBudgetQa ? "daily-only" : "rolling-hour")} exceeded={syntheticSnapshot.Exceeded} meter-visible={value9.GetBoolean()} daily={value10.GetString()} hourly={value11.GetString()} limit-message={value12.GetBoolean()} playback-paused={value13.GetBoolean()} replay-blocked={value14.GetBoolean()} qaSyntheticIntervals={_youtubeBudgetSync.PendingCount} accountSyncDisabled={_backgroundQaMode}");
						jsonDocument4.Dispose();
						JavascriptResponse budgetObserver = await browser.EvaluateScriptAsync("window.__3fYoutubeBudgetObserverInstalled === true");
						JavascriptResponse bridgeApi = await browser.EvaluateScriptAsync("JSON.stringify({cef:typeof CefSharp, post:typeof CefSharp?.PostMessage})");
						JavascriptResponse postProbe = await browser.EvaluateScriptAsync("CefSharp.PostMessage(JSON.stringify({type:'3f-youtube-playback-v1',documentId:'qa',videoId:'qa',monotonicMs:Math.floor(performance.now()),positionSeconds:0,playbackRate:1,visible:true,playing:false,seeking:false,adShowing:false,ready:true})); true");
						await Task.Delay(200);
						defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(127, 7);
						defaultInterpolatedStringHandler.AppendLiteral("youtube-budget-bridge injected=");
						result = budgetObserver.Result;
						defaultInterpolatedStringHandler.AppendFormatted(result is bool && (bool)result);
						defaultInterpolatedStringHandler.AppendLiteral(" postProbe=");
						result = postProbe.Result;
						defaultInterpolatedStringHandler.AppendFormatted(result is bool && (bool)result);
						defaultInterpolatedStringHandler.AppendLiteral(" events=");
						defaultInterpolatedStringHandler.AppendFormatted(Volatile.Read(ref _youtubeBudgetEventsReceived));
						defaultInterpolatedStringHandler.AppendLiteral(" httpsYouTubeMessages=");
						defaultInterpolatedStringHandler.AppendFormatted(Volatile.Read(ref _youtubeBudgetOriginAccepted));
						defaultInterpolatedStringHandler.AppendLiteral(" acceptedSamples=");
						defaultInterpolatedStringHandler.AppendFormatted(Volatile.Read(ref _youtubeBudgetMessagesObserved));
						defaultInterpolatedStringHandler.AppendLiteral(" outbox=");
						defaultInterpolatedStringHandler.AppendFormatted(_youtubeBudgetSync.PendingCount);
						defaultInterpolatedStringHandler.AppendLiteral(" qaForegroundCountingDisabled=");
						defaultInterpolatedStringHandler.AppendFormatted(_backgroundQaMode);
						report(defaultInterpolatedStringHandler.ToStringAndClear());
						JavascriptResponse javascriptResponse18 = await browser.EvaluateScriptAsync("JSON.stringify({paused:document.querySelector('video')?.paused===true,mode:window.__3fYoutubeBudgetObserverState?.samplingMode})");
						report($"youtube-budget-sampler-paused {javascriptResponse18.Result ?? "missing"}");
						if (!(javascriptResponse18.Result is string text22) || !text22.Contains("\"paused\":true", StringComparison.Ordinal))
						{
							throw new InvalidOperationException("YouTube media-event observer smoke did not pause the sample player.");
						}
						report($"youtube-budget-cef-api {bridgeApi.Result ?? "missing"}");
						report($"youtube-watch keyEventSeen={youtubeWatchEnter} cleared={_address.Text.Length == 0} finalUrl={browser.GetBrowser()?.MainFrame?.Url ?? ""} title={youtubeTitle.Result ?? ""} player={youtubePlayer.Result ?? "unknown"} media={youtubeMedia.Result ?? "unknown"} loading={browser.IsLoading} focusfense-status={_status.Text}");
						IReadOnlyList<HistoryEntry> readOnlyList = _library.LoadHistory();
						Uri result4;
						bool flag7 = readOnlyList.Any((HistoryEntry entry) => entry.Title == "Google" && Uri.TryCreate(entry.Url, UriKind.Absolute, out result4) && result4.IdnHost.Equals("www.google.com", StringComparison.OrdinalIgnoreCase));
						Uri result3;
						bool flag8 = readOnlyList.Any((HistoryEntry entry) => entry.Title.Contains("Bing", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(entry.Url, UriKind.Absolute, out result3) && result3.IdnHost.Equals("www.bing.com", StringComparison.OrdinalIgnoreCase));
						report($"library-history titleUrlPairs google={flag7} bing={flag8} entries={readOnlyList.Count}");
						if (!flag7 || !flag8)
						{
							throw new InvalidOperationException("Visited page titles and URLs did not settle to matching history entries.");
						}
						int tabsBefore = _browserTabs.Count;
						AddTab();
						BrowserTab qaTab = _active;
						int tabsDuring = _browserTabs.Count;
						await Task.Delay(1200);
						ChromiumWebBrowser chromiumWebBrowser = qaTab?.Browser;
						int num7;
						if (chromiumWebBrowser != null && chromiumWebBrowser.IsBrowserInitialized)
						{
							IBrowser browser3 = chromiumWebBrowser.GetBrowser();
							num7 = ((browser3 != null && (browser3.MainFrame?.Url.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)).GetValueOrDefault()) ? 1 : 0);
						}
						else
						{
							num7 = 0;
						}
						bool value15 = (byte)num7 != 0;
						(qaTab?.Button.Controls.OfType<Button>().FirstOrDefault((Button button) => button.Text == "×"))?.PerformClick();
						report($"tabs createClose before={tabsBefore} during={tabsDuring} after={_browserTabs.Count} newTabReady={value15} previousTabRestored={_browserTabs.Count == tabsBefore && _active?.Browser == browser}");
						TaskCompletionSource<bool> reloadObserved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
						EventHandler<FrameLoadEndEventArgs> reloadHandler = delegate(object? _, FrameLoadEndEventArgs e)
						{
							if (e.Frame.IsMain)
							{
								reloadObserved.TrySetResult(result: true);
							}
						};
						browser.FrameLoadEnd += reloadHandler;
						bool reloadHandled = HandleBrowserShortcut(Keys.F5);
						bool flag9 = await Task.WhenAny(reloadObserved.Task, Task.Delay(TimeSpan.FromSeconds(15.0))) == reloadObserved.Task;
						browser.FrameLoadEnd -= reloadHandler;
						report($"browser-shortcut-action-f5 handled={reloadHandled} reloadObserved={flag9} url={browser.GetBrowser()?.MainFrame?.Url ?? ""}");
						if (!reloadHandled || !flag9)
						{
							throw new InvalidOperationException("F5 browser reload action did not reload the main frame.");
						}
						bool flag10 = HandleBrowserShortcut(Keys.F11) && _chromeFullscreen;
						bool flag11 = HandleBrowserShortcut(Keys.Escape) && !_chromeFullscreen;
						report($"browser-shortcut-action-f11-escape entered={flag10} exited={flag11}");
						if (!flag10 || !flag11)
						{
							throw new InvalidOperationException("F11/Escape did not enter and exit app fullscreen.");
						}
						bool historyDialogShown = false;
						bool historyHasRows = false;
						using (System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer
						{
							Interval = 100
						})
						{
							timer.Tick += delegate
							{
								Form form2 = ((IEnumerable)Application.OpenForms).Cast<Form>().FirstOrDefault((Form form) => form.Text == "3F 방문 기록");
								if (form2 != null)
								{
									historyDialogShown = true;
									historyHasRows = form2.Controls.OfType<ListView>().Any((ListView list) => list.Items.Count > 0);
									form2.Close();
								}
							};
							timer.Start();
							bool flag12 = HandleBrowserShortcut(Keys.Y | Keys.Control);
							timer.Stop();
							if (!flag12 || !historyDialogShown || !historyHasRows)
							{
								throw new InvalidOperationException($"Ctrl+Y did not show visit history with entries: handled={flag12} shown={historyDialogShown} rows={historyHasRows}");
							}
						}
						report($"browser-shortcut-history ctrlY=true dialogShown={historyDialogShown} hasEntries={historyHasRows}");
						report($"cef-shortcut-handler attached={browser.KeyboardHandler is BrowserKeyboardHandler} display-handler={browser.DisplayHandler is BrowserDisplayHandler}; key route matrix validated by --check-deep");
						return;
					}
				}
			}
			throw new InvalidOperationException($"YouTube usage meter/limit pause failed: success={javascriptResponse17.Success} message={javascriptResponse17.Message} dailyExpectedPrefix={value7} hourlyExpectedPrefix={value8} displayApply={enforcementDisplay.Success} result={javascriptResponse17.Result ?? "no result"}");
		}
		static string FormatBudgetValue(long milliseconds, bool showSeconds)
		{
			long num8 = Math.Max(0L, milliseconds) / 1000;
			long num9 = num8 / 60;
			if (num9 != 0L)
			{
				long num10 = num9 / 60;
				if (num10 <= 0)
				{
					long num11 = num8 % 60;
					if (showSeconds && num11 > 0)
					{
						return $"{num9}분 {num11}초";
					}
					return $"{num9}분";
				}
				return $"{num10}시간 {num9 % 60}분";
			}
			return $"{num8}초";
		}
	}

	internal async Task RunPopupRoutingSmokeAsync(Action<string> report, bool waitForRealUserClick = false, bool middleClick = false)
	{
		await _rules.InitialRefreshTask.WaitAsync(TimeSpan.FromSeconds(25.0));
		if (!_rules.HasSnapshot || !_rules.ProtectionEnabled)
		{
			throw new InvalidOperationException("Popup smoke refused to create its fixture because a fresh enabled FocusFense snapshot is unavailable.");
		}
		Uri uri = new Uri("https://jusomoa.net/");
		if (!_rules.HasSnapshot || !_rules.IsBlocked(uri))
		{
			throw new InvalidOperationException("Popup smoke refused to open the external target because the current FocusFense snapshot does not confirm it is blocked.");
		}
		report("popup-routing target preflight blockedByCurrentFocusFense=true host=" + uri.IdnHost);
		TaskCompletionSource<(bool UserGesture, WindowOpenDisposition Disposition, bool ManagedBackground)> popupAttemptObserved = (_qaPopupAttemptObserved = new TaskCompletionSource<(bool, WindowOpenDisposition, bool)>(TaskCreationOptions.RunContinuationsAsynchronously));
		ChromiumWebBrowser source = _active?.Browser ?? throw new InvalidOperationException("Popup smoke has no source tab.");
		DateTime browserReadyDeadline = DateTime.UtcNow.AddSeconds(10.0);
		while (DateTime.UtcNow < browserReadyDeadline && (!source.IsBrowserInitialized || source.GetBrowser()?.MainFrame == null))
		{
			await Task.Delay(100);
		}
		if (!source.IsBrowserInitialized || source.GetBrowser()?.MainFrame == null)
		{
			throw new TimeoutException("CEF source tab did not initialize before popup smoke.");
		}
		TaskCompletionSource<bool> loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		EventHandler<FrameLoadEndEventArgs> onLoadEnd = delegate(object? _, FrameLoadEndEventArgs e)
		{
			if (e.Frame.IsMain)
			{
				loaded.TrySetResult(result: true);
			}
		};
		source.FrameLoadEnd += onLoadEnd;
		report("popup-routing fixture load requested");
		string text = (middleClick ? string.Empty : " target='_blank'");
		source.LoadHtml("<!doctype html><meta charset='utf-8'><style>html,body{margin:0;width:100%;height:100%}#popup{position:fixed;left:4px;top:4px;z-index:99999;padding:24px;background:#fff;color:#000}</style><a id='popup'" + text + " href='https://jusomoa.net/'>open</a>");
		try
		{
			await loaded.Task.WaitAsync(TimeSpan.FromSeconds(8.0));
		}
		finally
		{
			source.FrameLoadEnd -= onLoadEnd;
		}
		report("popup-routing fixture main-frame load ended");
		bool moduleReady = false;
		DateTime moduleDeadline = DateTime.UtcNow.AddSeconds(5.0);
		while (DateTime.UtcNow < moduleDeadline && !moduleReady)
		{
			JavascriptResponse javascriptResponse = await source.GetBrowser().MainFrame.EvaluateScriptAsync("window.__3fBrowserTabIntent?.moduleId === '3f.browser.tab-intent' && window.__3fBrowserTabIntent?.apiVersion === 1 && typeof window.__3fBrowserTabIntent?.dispose === 'function'").WaitAsync(TimeSpan.FromSeconds(2.0));
			int num;
			if (javascriptResponse.Success)
			{
				object result = javascriptResponse.Result;
				num = ((result is bool && (bool)result) ? 1 : 0);
			}
			else
			{
				num = 0;
			}
			moduleReady = (byte)num != 0;
			if (!moduleReady)
			{
				await Task.Delay(50);
			}
		}
		report($"popup-routing tabIntentModuleLoaded={moduleReady} version={BrowserTabIntentModule.LoadedVersion} sha256={BrowserTabIntentModule.LoadedHash}");
		if (!moduleReady)
		{
			throw new InvalidOperationException("The versioned 3F tab-intent page module was not installed in the fixture.");
		}
		IBrowserHost browserHost = source.GetBrowser()?.GetHost() ?? throw new InvalidOperationException("CEF host was unavailable for popup smoke.");
		int tabsBefore = _browserTabs.Count;
		BrowserTab activeBefore = _active;
		if (waitForRealUserClick)
		{
			report("popup-routing awaiting-real-user-click=true timeoutSeconds=20");
		}
		else
		{
			browserHost.SendFocusEvent(setFocus: true);
			browserHost.SendMouseMoveEvent(16, 16, mouseLeave: false, CefEventFlags.None);
			MouseButtonType mouseButtonType = (middleClick ? MouseButtonType.Middle : MouseButtonType.Left);
			CefEventFlags modifiers = (middleClick ? CefEventFlags.MiddleMouseButton : CefEventFlags.None);
			browserHost.SendMouseClickEvent(16, 16, mouseButtonType, mouseUp: false, 1, modifiers);
			browserHost.SendMouseClickEvent(16, 16, mouseButtonType, mouseUp: true, 1, CefEventFlags.None);
		}
		DateTime deadline = DateTime.UtcNow.AddSeconds(waitForRealUserClick ? 20 : 8);
		while (DateTime.UtcNow < deadline && (_browserTabs.Count == tabsBefore || !_status.Text.Contains("FocusFense blocked", StringComparison.OrdinalIgnoreCase)))
		{
			await Task.Delay(50);
		}
		bool flag = _browserTabs.Count == tabsBefore + 1 && (middleClick || source != _active?.Browser);
		bool flag2 = !middleClick || source == _active?.Browser;
		bool flag3 = _status.Text.Contains("FocusFense blocked", StringComparison.OrdinalIgnoreCase);
		bool isCompleted = popupAttemptObserved.Task.IsCompleted;
		(bool, WindowOpenDisposition, bool) tuple = (isCompleted ? popupAttemptObserved.Task.Result : default((bool, WindowOpenDisposition, bool)));
		bool flag4 = isCompleted && tuple.Item1;
		WindowOpenDisposition windowOpenDisposition = (isCompleted ? tuple.Item2 : WindowOpenDisposition.Unknown);
		bool flag5 = isCompleted && tuple.Item3;
		_qaPopupAttemptObserved = null;
		report($"popup-routing manualClickMode={waitForRealUserClick} input={(middleClick ? "Middle" : "Left")} callbackObserved={isCompleted} callbackUserGesture={flag4} disposition={windowOpenDisposition} managedBackground={flag5} module={"3f.browser.popup-routing"}@{"1.0.0"} tabIntentModule={BrowserTabIntentModule.LoadedVersion}/{BrowserTabIntentModule.LoadedHash} routedToNewTab={flag} backgroundPreserved={flag2} tabDelta={_browserTabs.Count - tabsBefore} sourceTabPreserved={_browserTabs.Any((BrowserTab tab) => tab.Browser == source)} destinationBlockedByFocusFense={flag3} nativePopupAllowed=false");
		if (!isCompleted)
		{
			throw new TimeoutException("No popup callback was observed; the QA result cannot distinguish input delivery from popup routing.");
		}
		if (!middleClick && !flag4)
		{
			throw new InvalidOperationException("CEF did not report a user gesture for the expected popup callback.");
		}
		if (middleClick && !BrowserPopupHandler.IsTabDisposition(windowOpenDisposition) && !flag5)
		{
			throw new InvalidOperationException($"CEF middle-click did not request a managed background tab: {windowOpenDisposition}.");
		}
		if (!flag2)
		{
			throw new InvalidOperationException("Middle-click opened a foreground tab instead of preserving the source tab.");
		}
		if (!flag || !_browserTabs.Any((BrowserTab tab) => tab.Browser == source))
		{
			throw new InvalidOperationException("A user-click popup did not route to a new in-app tab while preserving its source tab.");
		}
		if (!flag3)
		{
			throw new InvalidOperationException("The popup destination did not show the expected FocusFense block for the configured jusomoa.net rule.");
		}
		if (!middleClick && activeBefore == _active)
		{
			throw new InvalidOperationException("The routed user popup tab did not become the active user tab.");
		}
	}

	internal async Task RunLinkContextMenuSmokeAsync(Action<string> report)
	{
		ChromiumWebBrowser source = _active?.Browser ?? throw new InvalidOperationException("Context-menu QA has no active browser tab.");
		DateTime readyDeadline = DateTime.UtcNow.AddSeconds(15.0);
		while (DateTime.UtcNow < readyDeadline && (!source.IsBrowserInitialized || source.IsDisposed || source.GetBrowser()?.MainFrame == null))
		{
			await Task.Delay(100);
		}
		if (!source.IsBrowserInitialized || source.IsDisposed || source.GetBrowser()?.MainFrame == null)
		{
			throw new TimeoutException("CEF source tab was not ready for link context-menu QA.");
		}
		DateTime policyDeadline = DateTime.UtcNow.AddSeconds(20.0);
		while (DateTime.UtcNow < policyDeadline && _focusFenseDnrController.AppliedRevision != _rules.RulesRevision)
		{
			await Task.Delay(100);
		}
		if (!_rules.HasSnapshot || _focusFenseDnrController.AppliedRevision != _rules.RulesRevision)
		{
			throw new InvalidOperationException("Fresh FocusFense rules were not applied before link context-menu QA.");
		}
		if (!_rules.IsBlocked(new Uri("https://jusomoa.net/qa-context-menu")))
		{
			throw new InvalidOperationException("FocusFense does not currently block the context-menu QA destination; no target navigation will be attempted.");
		}
		int originalTabCount = _browserTabs.Count((BrowserTab tab) => !tab.AgentOwned);
		_qaContextMenuObserved = new TaskCompletionSource<(string, string, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
		source.LoadHtml("<!doctype html><meta charset='utf-8'><style>html,body{margin:0;width:100%;height:100%}a{position:absolute;left:40px;top:40px;padding:24px;background:#fff;color:#111}</style><a id='qa-link' href='https://jusomoa.net/qa-context-menu'>right-click QA link</a>");
		DateTime pageDeadline = DateTime.UtcNow.AddSeconds(10.0);
		while (DateTime.UtcNow < pageDeadline)
		{
			if (!source.IsLoading)
			{
				IBrowser browser = source.GetBrowser();
				if (browser != null && (browser.MainFrame?.Url?.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)).GetValueOrDefault())
				{
					break;
				}
			}
			await Task.Delay(50);
		}
		if (source.IsLoading)
		{
			throw new TimeoutException("Context-menu QA fixture did not finish loading.");
		}
		IBrowserHost host = source.GetBrowser()?.GetHost() ?? throw new InvalidOperationException("CEF host was unavailable for context-menu input.");
		host.SendMouseClickEvent(60, 60, MouseButtonType.Right, mouseUp: false, 1, CefEventFlags.None);
		host.SendMouseClickEvent(60, 60, MouseButtonType.Right, mouseUp: true, 1, CefEventFlags.None);
		(string, string, string) tuple = await _qaContextMenuObserved.Task.WaitAsync(TimeSpan.FromSeconds(8.0));
		if (!Uri.TryCreate(tuple.Item1, UriKind.Absolute, out Uri menuUri) || !menuUri.Host.Equals("jusomoa.net", StringComparison.OrdinalIgnoreCase) || tuple.Item2 != "새 탭에서 열기" || tuple.Item3 != "새 창으로 분리해서 열기")
		{
			throw new InvalidDataException("CEF right-click did not expose the expected safe link actions.");
		}
		DateTime routeDeadline = DateTime.UtcNow.AddSeconds(8.0);
		while (DateTime.UtcNow < routeDeadline && _browserTabs.Count((BrowserTab tab) => !tab.AgentOwned) == originalTabCount)
		{
			await Task.Delay(50);
		}
		BrowserTab destinationTab = _browserTabs.LastOrDefault((BrowserTab tab) => !tab.AgentOwned && tab.Browser != source);
		bool sourcePreserved = !base.IsDisposed && !source.IsDisposed && _browserTabs.Any((BrowserTab tab) => tab.Browser == source);
		bool routed = _browserTabs.Count((BrowserTab tab) => !tab.AgentOwned) == originalTabCount + 1 && destinationTab != null;
		DateTime blockDeadline = DateTime.UtcNow.AddSeconds(8.0);
		while (DateTime.UtcNow < blockDeadline && !_status.Text.Contains("jusomoa.net", StringComparison.OrdinalIgnoreCase))
		{
			await Task.Delay(50);
		}
		bool flag = destinationTab != null && _status.Text.Contains("jusomoa.net", StringComparison.OrdinalIgnoreCase);
		report($"context-menu rightButtonObserved=true linkHost={menuUri.Host} newTabLabelMatched=true newWindowLabelMatched=true routeToNewTab={routed} sourceTabPreserved={sourcePreserved} focusFenseBlocked={flag} automaticCommandSelection=true");
		if (!routed || !sourcePreserved || !flag)
		{
			throw new InvalidOperationException("Context-menu route did not create a protected in-app tab while preserving the source tab.");
		}
		int windowsBefore = _childWindows.Count;
		LinkContextMenuHandler? qaLinkContextMenuHandler = _qaLinkContextMenuHandler;
		if (qaLinkContextMenuHandler == null || !qaLinkContextMenuHandler.SelectForQa("https://jusomoa.net/qa-context-menu", LinkOpenMode.NewWindow))
		{
			throw new InvalidOperationException("The production context-menu command rejected the new-window QA selection.");
		}
		DateTime windowDeadline = DateTime.UtcNow.AddSeconds(8.0);
		while (DateTime.UtcNow < windowDeadline && _childWindows.Count == windowsBefore)
		{
			await Task.Delay(25);
		}
		MainForm child = _childWindows.LastOrDefault();
		if (_childWindows.Count != windowsBefore + 1 || child == null)
		{
			throw new InvalidOperationException("The production new-window route did not create an in-app browser window.");
		}
		DateTime childBlockDeadline = DateTime.UtcNow.AddSeconds(8.0);
		while (DateTime.UtcNow < childBlockDeadline && !child._status.Text.Contains("jusomoa.net", StringComparison.OrdinalIgnoreCase))
		{
			await Task.Delay(25);
		}
		bool flag2 = child._status.Text.Contains("jusomoa.net", StringComparison.OrdinalIgnoreCase) && child._browserTabs.Count((BrowserTab tab) => !tab.AgentOwned) == 1;
		report($"context-menu newWindowRoute=true childWindowCreated=true focusFenseBlockedBeforeLoad={flag2} childHiddenNoActivate={child._backgroundQaMode && child.Opacity == 0.0}");
		if (!flag2 || child.IsDisposed)
		{
			throw new InvalidOperationException("The new browser window did not preserve FocusFense blocking before target load.");
		}
		child.Close();
		DateTime childCloseDeadline = DateTime.UtcNow.AddSeconds(5.0);
		while (DateTime.UtcNow < childCloseDeadline && !child.IsDisposed)
		{
			await Task.Delay(25);
		}
		if (!child.IsDisposed)
		{
			throw new TimeoutException("The task-owned QA child browser window did not close cleanly.");
		}
		report("context-menu newWindow QA child closed cleanly; source tab remains open");
		_qaContextMenuObserved = null;
	}

	internal async Task RunSitePermissionSmokeAsync(Action<string> report)
	{
		if (_privateBrowsing || _sitePermissionStore == null || _sitePermissionHandlers.Count == 0)
		{
			throw new InvalidOperationException("Permission QA requires the isolated non-private browser's production handler and store.");
		}
		SitePermissionHandler handler = _sitePermissionHandlers.Values.First();
		PermissionRequestType geolocation = PermissionRequestType.Geolocation;
		Program.PermissionPromptCallbackProbe promptProbe;
		IPermissionPromptCallback callback = Program.CreatePermissionCallback(out promptProbe);
		if (!handler.RequestPromptForQa(411uL, "https://permission.qa.invalid", geolocation, callback))
		{
			throw new InvalidOperationException("Production permission handler did not claim the synthetic CEF request.");
		}
		(await WaitForPermissionPromptAsync()).Complete(SitePermissionChoice.Allow, remember: true);
		await WaitUntilAsync(() => promptProbe.ContinueCalls == 1 && promptProbe.DisposeCalls == 1, TimeSpan.FromSeconds(3.0));
		if (promptProbe.Result != PermissionRequestResult.Accept || _sitePermissionStore.Resolve("https://permission.qa.invalid", new _003C_003Ez__ReadOnlySingleElementList<string>("Geolocation")) != SitePermissionChoice.Allow)
		{
			throw new InvalidOperationException("Remembered allow did not reach the callback and isolated store exactly once.");
		}
		report("permission prompt allow+remember callback=Accept callbackCount=1 disposalCount=1 persisted=true");
		Program.PermissionPromptCallbackProbe probe;
		IPermissionPromptCallback callback2 = Program.CreatePermissionCallback(out probe);
		if (!handler.RequestPromptForQa(411uL, "https://permission.qa.invalid", geolocation, callback2) || probe.Result != PermissionRequestResult.Accept || probe.ContinueCalls != 1 || probe.DisposeCalls != 1)
		{
			throw new InvalidOperationException("Saved per-origin allow was not reused by the production CEF callback path.");
		}
		report("permission saved-decision reuse=Accept promptShown=false");
		Program.MediaAccessCallbackProbe mediaProbe;
		IMediaAccessCallback callback3 = Program.CreateMediaCallback(out mediaProbe);
		if (!handler.RequestMediaForQa("https://permission.qa.invalid", MediaAccessPermissionType.AudioCapture, callback3))
		{
			throw new InvalidOperationException("Production media permission handler did not claim the synthetic request.");
		}
		(await WaitForPermissionPromptAsync()).Complete(SitePermissionChoice.Block);
		await WaitUntilAsync(() => mediaProbe.CancelCalls == 1 && mediaProbe.DisposeCalls == 1, TimeSpan.FromSeconds(3.0));
		if (mediaProbe.CancelCalls != 1 || mediaProbe.ContinueCalls != 0 || _sitePermissionStore.Resolve("https://permission.qa.invalid", new _003C_003Ez__ReadOnlySingleElementList<string>("AudioCapture")).HasValue)
		{
			throw new InvalidOperationException("Transient media denial was not fail-closed or unexpectedly persisted.");
		}
		report("permission media deny callback=Cancel callbackCount=1 disposalCount=1 persisted=false deviceOpened=false");
		Program.PermissionPromptCallbackProbe dismissedProbe;
		IPermissionPromptCallback callback4 = Program.CreatePermissionCallback(out dismissedProbe);
		if (!handler.RequestPromptForQa(412uL, "https://permission.qa.invalid", PermissionRequestType.Notifications, callback4))
		{
			throw new InvalidOperationException("Production handler refused the synthetic dismissal case.");
		}
		(await WaitForPermissionPromptAsync()).Close();
		await WaitUntilAsync(() => dismissedProbe.ContinueCalls == 1 && dismissedProbe.DisposeCalls == 1, TimeSpan.FromSeconds(3.0));
		if (dismissedProbe.Result.GetValueOrDefault() != PermissionRequestResult.Deny || _sitePermissionStore.Resolve("https://permission.qa.invalid", new _003C_003Ez__ReadOnlySingleElementList<string>("Notifications")).HasValue)
		{
			throw new InvalidOperationException("Closing the consent prompt must transiently deny exactly once without saving.");
		}
		report("permission prompt dismissal callback=Deny callbackCount=1 disposalCount=1 persisted=false");
		using (SitePermissionsDialog manager = new SitePermissionsDialog(_sitePermissionStore))
		{
			manager.Show(this);
			DateTime managerDeadline = DateTime.UtcNow.AddSeconds(3.0);
			while (DateTime.UtcNow < managerDeadline && manager.EntryCountForQa != 1)
			{
				await Task.Delay(10);
			}
			if (manager.EntryCountForQa != 1 || !manager.RemoveEntryForQa("https://permission.qa.invalid", "Geolocation") || _sitePermissionStore.Resolve("https://permission.qa.invalid", new _003C_003Ez__ReadOnlySingleElementList<string>("Geolocation")).HasValue)
			{
				throw new InvalidOperationException("Site permission manager did not list and remove the remembered decision through its UI action.");
			}
			report("permission manager visibleEntries=1 selectedRemove=true storeCleared=true");
			manager.Close();
		}
		report("site permission isolated UI+handler smoke completed all phases; no device permission requested");
	}

	private static async Task<SitePermissionPrompt> WaitForPermissionPromptAsync()
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(5.0);
		while (DateTime.UtcNow < deadline)
		{
			SitePermissionPrompt sitePermissionPrompt = ((IEnumerable)Application.OpenForms).Cast<Form>().OfType<SitePermissionPrompt>().LastOrDefault();
			if (sitePermissionPrompt != null && sitePermissionPrompt.Visible)
			{
				return sitePermissionPrompt;
			}
			await Task.Delay(25);
		}
		throw new TimeoutException("Site permission consent UI did not appear in the isolated QA process.");
	}

	private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
	{
		DateTime deadline = DateTime.UtcNow + timeout;
		while (DateTime.UtcNow < deadline)
		{
			if (condition())
			{
				return;
			}
			await Task.Delay(10);
		}
		throw new TimeoutException("Site permission callback did not finish inside its QA bound.");
	}

	internal async Task RunShortcutUiSmokeAsync(Action<string> report)
	{
		ChromiumWebBrowser browser = _active?.Browser ?? throw new InvalidOperationException("Shortcut smoke has no active CEF browser.");
		DateTime readyDeadline = DateTime.UtcNow.AddSeconds(12.0);
		while (DateTime.UtcNow < readyDeadline && (!browser.IsBrowserInitialized || browser.GetBrowser()?.MainFrame == null))
		{
			await Task.Delay(100);
		}
		IBrowserHost host = browser.GetBrowser()?.GetHost() ?? throw new InvalidOperationException("CEF host did not initialize for shortcut smoke.");
		DateTime policyDeadline = DateTime.UtcNow.AddSeconds(15.0);
		while (DateTime.UtcNow < policyDeadline && (!_rules.HasSnapshot || string.IsNullOrWhiteSpace(_rules.RulesRevision) || !string.Equals(_focusFenseDnrController.AppliedRevision, _rules.RulesRevision, StringComparison.Ordinal)))
		{
			await Task.Delay(50);
		}
		bool flag = _rules.HasSnapshot && !string.IsNullOrWhiteSpace(_rules.RulesRevision) && string.Equals(_focusFenseDnrController.AppliedRevision, _rules.RulesRevision, StringComparison.Ordinal);
		report($"shortcut-focusfense-policy-applied={flag} revision={(_rules.HasSnapshot ? _rules.RulesRevision : "unavailable")}");
		if (!flag)
		{
			throw new TimeoutException("The current FocusFense rule revision was not applied before shortcut QA began.");
		}
		_library.RecordVisit("3F shortcut QA", "https://example.org/qa-shortcuts");
		report("shortcut-history-fixture seeded=true isolatedProfile=true");
		TaskCompletionSource<bool> reloadObserved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		EventHandler<FrameLoadEndEventArgs> reloadHandler = delegate(object? _, FrameLoadEndEventArgs e)
		{
			if (e.Frame.IsMain)
			{
				reloadObserved.TrySetResult(result: true);
			}
		};
		browser.FrameLoadEnd += reloadHandler;
		host.SendFocusEvent(setFocus: true);
		host.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.RawKeyDown,
			WindowsKeyCode = 116,
			NativeKeyCode = 63
		});
		host.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.KeyUp,
			WindowsKeyCode = 116,
			NativeKeyCode = 63
		});
		bool flag2 = await Task.WhenAny(reloadObserved.Task, Task.Delay(TimeSpan.FromSeconds(10.0))) == reloadObserved.Task;
		browser.FrameLoadEnd -= reloadHandler;
		report($"cef-key-f5 intercepted-and-reloaded={flag2} url={browser.GetBrowser()?.MainFrame?.Url ?? ""}");
		if (!flag2)
		{
			throw new InvalidOperationException("CEF F5 did not reload the active page.");
		}
		host.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.RawKeyDown,
			WindowsKeyCode = 122,
			NativeKeyCode = 87
		});
		host.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.KeyUp,
			WindowsKeyCode = 122,
			NativeKeyCode = 87
		});
		await Task.Delay(250);
		bool entered = _chromeFullscreen;
		host.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.RawKeyDown,
			WindowsKeyCode = 27,
			NativeKeyCode = 1
		});
		host.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.KeyUp,
			WindowsKeyCode = 27,
			NativeKeyCode = 1
		});
		await Task.Delay(250);
		bool flag3 = !_chromeFullscreen;
		report($"cef-key-f11-escape entered={entered} exited={flag3}");
		if (!entered || !flag3)
		{
			throw new InvalidOperationException("CEF F11/Escape did not toggle and exit app fullscreen.");
		}
		TaskCompletionSource<(bool Shown, bool HasRows)> historyResult = new TaskCompletionSource<(bool, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
		using System.Windows.Forms.Timer closeHistoryDialog = new System.Windows.Forms.Timer
		{
			Interval = 100
		};
		closeHistoryDialog.Tick += delegate
		{
			Form form2 = ((IEnumerable)Application.OpenForms).Cast<Form>().FirstOrDefault((Form form) => form.Text == "3F 방문 기록");
			if (form2 != null)
			{
				bool item = form2.Controls.OfType<ListView>().Any((ListView list) => list.Items.Count > 0);
				historyResult.TrySetResult((true, item));
				form2.Close();
			}
		};
		closeHistoryDialog.Start();
		host.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.RawKeyDown,
			WindowsKeyCode = 89,
			NativeKeyCode = 89,
			Modifiers = CefEventFlags.ControlDown
		});
		host.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.KeyUp,
			WindowsKeyCode = 89,
			NativeKeyCode = 89,
			Modifiers = CefEventFlags.ControlDown
		});
		bool num = await Task.WhenAny(historyResult.Task, Task.Delay(TimeSpan.FromSeconds(5.0))) == historyResult.Task;
		closeHistoryDialog.Stop();
		if (!num)
		{
			throw new TimeoutException("CEF Ctrl+Y did not open the history dialog within five seconds.");
		}
		(bool, bool) tuple = await historyResult.Task;
		report($"cef-key-ctrl-y dialogShown={tuple.Item1} hasRows={tuple.Item2}");
		if (!tuple.Item1 || !tuple.Item2)
		{
			throw new InvalidOperationException($"CEF Ctrl+Y history did not contain the isolated fixture: shown={tuple.Item1} rows={tuple.Item2}");
		}
		report($"cef-shortcut-handler attached={browser.KeyboardHandler is BrowserKeyboardHandler} display-handler={browser.DisplayHandler is BrowserDisplayHandler}");
	}

	internal async Task RunCtrlWWindowSmokeAsync(Action<string> report)
	{
		ChromiumWebBrowser initial = _active?.Browser ?? throw new InvalidOperationException("Ctrl+W smoke has no initial browser tab.");
		DateTime readyDeadline = DateTime.UtcNow.AddSeconds(12.0);
		while (DateTime.UtcNow < readyDeadline && (!initial.IsBrowserInitialized || initial.GetBrowser()?.MainFrame == null))
		{
			await Task.Delay(100);
		}
		if (!initial.IsBrowserInitialized)
		{
			throw new TimeoutException("Initial CEF tab did not initialize for Ctrl+W smoke.");
		}
		AddTab("https://example.com/ctrl-w-second");
		ChromiumWebBrowser second = _active?.Browser ?? throw new InvalidOperationException("Second tab was not created.");
		DateTime secondReadyDeadline = DateTime.UtcNow.AddSeconds(12.0);
		while (DateTime.UtcNow < secondReadyDeadline && !second.IsBrowserInitialized)
		{
			await Task.Delay(100);
		}
		if (!second.IsBrowserInitialized)
		{
			throw new TimeoutException("Second CEF tab did not initialize for Ctrl+W smoke.");
		}
		IBrowserHost obj = second.GetBrowser()?.GetHost() ?? throw new InvalidOperationException("Second tab CEF host was unavailable.");
		obj.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.RawKeyDown,
			WindowsKeyCode = 87,
			NativeKeyCode = 87,
			Modifiers = CefEventFlags.ControlDown
		});
		obj.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.KeyUp,
			WindowsKeyCode = 87,
			NativeKeyCode = 87,
			Modifiers = CefEventFlags.ControlDown
		});
		DateTime closeTabDeadline = DateTime.UtcNow.AddSeconds(3.0);
		while (DateTime.UtcNow < closeTabDeadline && _browserTabs.Count((BrowserTab tab) => !tab.AgentOwned) != 1)
		{
			await Task.Delay(50);
		}
		bool flag = _browserTabs.Count((BrowserTab tab) => !tab.AgentOwned) == 1 && !base.IsDisposed;
		report($"ctrl-w-first-press-closes-one-tab={flag} remainingTabs={_browserTabs.Count((BrowserTab tab) => !tab.AgentOwned)} windowOpen={!base.IsDisposed}");
		if (!flag)
		{
			throw new InvalidOperationException("Ctrl+W did not close exactly the active tab while keeping the window open.");
		}
		IBrowserHost obj2 = (_active?.Browser ?? throw new InvalidOperationException("Remaining tab was not active after first Ctrl+W.")).GetBrowser()?.GetHost() ?? throw new InvalidOperationException("Remaining tab CEF host was unavailable.");
		obj2.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.RawKeyDown,
			WindowsKeyCode = 87,
			NativeKeyCode = 87,
			Modifiers = CefEventFlags.ControlDown
		});
		obj2.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.KeyUp,
			WindowsKeyCode = 87,
			NativeKeyCode = 87,
			Modifiers = CefEventFlags.ControlDown
		});
		DateTime closeWindowDeadline = DateTime.UtcNow.AddSeconds(3.0);
		while (DateTime.UtcNow < closeWindowDeadline && !base.IsDisposed)
		{
			await Task.Delay(50);
		}
		bool isDisposed = base.IsDisposed;
		report($"ctrl-w-final-tab-closes-window={isDisposed} remainingUserTabs={_browserTabs.Count((BrowserTab tab) => !tab.AgentOwned)}");
		if (!isDisposed)
		{
			throw new InvalidOperationException("Ctrl+W did not close the window when its final tab was closed.");
		}
	}

	internal async Task RunBackgroundTabCloseSmokeAsync(Action<string> report)
	{
		ChromiumWebBrowser original = _active?.Browser ?? throw new InvalidOperationException("Background-tab close smoke has no initial browser tab.");
		DateTime originalReadyDeadline = DateTime.UtcNow.AddSeconds(12.0);
		while (DateTime.UtcNow < originalReadyDeadline && !original.IsBrowserInitialized)
		{
			await Task.Delay(100);
		}
		if (!original.IsBrowserInitialized || original.IsDisposed)
		{
			throw new TimeoutException("Initial tab did not initialize for background-tab close smoke.");
		}
		int tabsBefore = _browserTabs.Count((BrowserTab tab) => !tab.AgentOwned);
		AddTab(null, activate: false);
		BrowserTab added = _browserTabs.Last();
		ChromiumWebBrowser browser = added.Browser ?? throw new InvalidOperationException("Background QA tab has no browser.");
		await WaitForBrowserInitializedAsync(browser);
		await Task.Delay(300);
		bool remainedBackground = _active != added;
		report($"background-tab-close-ready initialized={browser.IsBrowserInitialized} background={remainedBackground} tabsBefore={tabsBefore} tabsDuring={_browserTabs.Count((BrowserTab tab) => !tab.AgentOwned)}");
		CloseTab(added);
		await Task.Delay(TimeSpan.FromSeconds(2.0));
		bool flag = !base.IsDisposed && !original.IsDisposed && original.IsBrowserInitialized;
		bool flag2 = _browserTabs.Count((BrowserTab tab) => !tab.AgentOwned) == tabsBefore;
		report($"background-tab-close-survival windowOpen={!base.IsDisposed} originalPreserved={flag} tabsRestored={flag2} closeReason=none");
		if (!remainedBackground || !flag || !flag2)
		{
			throw new InvalidOperationException("Closing a background tab did not preserve the original browser window and tab.");
		}
		AddTab();
		BrowserTab activeStartPage = _active ?? throw new InvalidOperationException("New Start Page tab was not selected for close smoke.");
		ChromiumWebBrowser startPageBrowser = activeStartPage.Browser ?? throw new InvalidOperationException("New Start Page has no browser.");
		if (!activeStartPage.StartPage)
		{
			throw new InvalidOperationException("Start Page fixture did not create the nested panel browser.");
		}
		await WaitForBrowserInitializedAsync(startPageBrowser);
		DateTime pageReadyDeadline = DateTime.UtcNow.AddSeconds(8.0);
		while (DateTime.UtcNow < pageReadyDeadline && startPageBrowser.IsLoading)
		{
			await Task.Delay(50);
		}
		if (startPageBrowser.IsLoading)
		{
			throw new TimeoutException("Active Start Page did not finish loading before the close-button probe.");
		}
		await Task.Delay(TimeSpan.FromMilliseconds(300.0));
		if (!(startPageBrowser.GetBrowser()?.MainFrame?.Url ?? string.Empty).StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("The active nested Start Page fixture did not reach its internal page.");
		}
		Button? obj = activeStartPage.Button.Controls.OfType<Button>().FirstOrDefault() ?? throw new InvalidOperationException("Active Start Page close button was not created.");
		report($"active-startpage-close-click-ready loading={startPageBrowser.IsLoading} initialized={startPageBrowser.IsBrowserInitialized} startPage={activeStartPage.StartPage}");
		obj.PerformClick();
		await Task.Delay(TimeSpan.FromSeconds(2.0));
		bool flag3 = !base.IsDisposed && !original.IsDisposed && original.IsBrowserInitialized && _active?.Browser == original;
		bool flag4 = _browserTabs.Count((BrowserTab tab) => !tab.AgentOwned) == tabsBefore;
		report($"active-startpage-close-survival windowOpen={!base.IsDisposed} originalRestored={flag3} tabsRestored={flag4} closeReason=none");
		if (!flag3 || !flag4)
		{
			throw new InvalidOperationException("Closing the active Start Page did not preserve and restore the previous browser tab.");
		}
		AddTab("https://www.google.com/");
		BrowserTab ordinaryTab = _active ?? throw new InvalidOperationException("Ordinary active tab was not selected.");
		ChromiumWebBrowser ordinaryBrowser = ordinaryTab.Browser ?? throw new InvalidOperationException("Ordinary active tab has no browser.");
		await WaitForBrowserInitializedAsync(ordinaryBrowser);
		DateTime ordinaryDeadline = DateTime.UtcNow.AddSeconds(12.0);
		DateTime? stableSince = null;
		while (DateTime.UtcNow < ordinaryDeadline)
		{
			if (Uri.TryCreate(ordinaryBrowser.GetBrowser()?.MainFrame?.Url, UriKind.Absolute, out Uri result) && result.Scheme == Uri.UriSchemeHttps && result.IdnHost.Equals("www.google.com", StringComparison.OrdinalIgnoreCase) && !ordinaryBrowser.IsLoading)
			{
				stableSince.GetValueOrDefault();
				DateTime utcNow;
				if (!stableSince.HasValue)
				{
					utcNow = DateTime.UtcNow;
					stableSince = utcNow;
				}
				utcNow = DateTime.UtcNow;
				DateTime? dateTime = stableSince;
				if (utcNow - dateTime >= TimeSpan.FromMilliseconds(800.0))
				{
					break;
				}
			}
			else
			{
				stableSince = null;
			}
			await Task.Delay(100);
		}
		if (!Uri.TryCreate(ordinaryBrowser.GetBrowser()?.MainFrame?.Url ?? string.Empty, UriKind.Absolute, out Uri result2) || result2.Scheme != Uri.UriSchemeHttps || !result2.IdnHost.Equals("www.google.com", StringComparison.OrdinalIgnoreCase) || ordinaryBrowser.IsLoading)
		{
			throw new TimeoutException("The ordinary active QA tab did not reach a stable allowed Google page.");
		}
		Button? obj2 = ordinaryTab.Button.Controls.OfType<Button>().FirstOrDefault() ?? throw new InvalidOperationException("Ordinary active tab close button was not created.");
		report($"active-web-close-click-ready loading={ordinaryBrowser.IsLoading} host={result2.IdnHost}");
		obj2.PerformClick();
		await Task.Delay(TimeSpan.FromSeconds(2.0));
		bool flag5 = !base.IsDisposed && !original.IsDisposed && original.IsBrowserInitialized && _active?.Browser == original;
		bool flag6 = _browserTabs.Count((BrowserTab tab) => !tab.AgentOwned) == tabsBefore;
		report($"active-web-close-survival windowOpen={!base.IsDisposed} originalRestored={flag5} tabsRestored={flag6} closeReason=none");
		if (!flag5 || !flag6)
		{
			throw new InvalidOperationException("Closing an allowed active web tab did not preserve and restore the previous browser tab.");
		}
	}

	internal async Task RunCtrlNWindowSmokeAsync(Action<string> report)
	{
		ChromiumWebBrowser parentTab = _active?.Browser ?? throw new InvalidOperationException("Ctrl+N smoke has no parent browser tab.");
		DateTime parentDeadline = DateTime.UtcNow.AddSeconds(15.0);
		while (DateTime.UtcNow < parentDeadline && (!parentTab.IsBrowserInitialized || parentTab.IsDisposed))
		{
			await Task.Delay(100);
		}
		if (!parentTab.IsBrowserInitialized || parentTab.IsDisposed)
		{
			throw new TimeoutException("Parent tab did not initialize for Ctrl+N smoke.");
		}
		int initialChildren = _childWindows.Count;
		IBrowserHost obj = parentTab.GetBrowser()?.GetHost() ?? throw new InvalidOperationException("Parent CEF host was unavailable.");
		obj.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.RawKeyDown,
			WindowsKeyCode = 78,
			NativeKeyCode = 78,
			Modifiers = CefEventFlags.ControlDown
		});
		obj.SendKeyEvent(new KeyEvent
		{
			Type = KeyEventType.KeyUp,
			WindowsKeyCode = 78,
			NativeKeyCode = 78,
			Modifiers = CefEventFlags.ControlDown
		});
		DateTime createDeadline = DateTime.UtcNow.AddSeconds(8.0);
		while (DateTime.UtcNow < createDeadline && _childWindows.Count != initialChildren + 1)
		{
			await Task.Delay(50);
		}
		bool childCreated = _childWindows.Count == initialChildren + 1;
		MainForm child = (childCreated ? _childWindows.Last() : null);
		bool childReady = false;
		if (child != null)
		{
			DateTime childReadyDeadline = DateTime.UtcNow.AddSeconds(12.0);
			while (DateTime.UtcNow < childReadyDeadline)
			{
				ChromiumWebBrowser chromiumWebBrowser = child._active?.Browser;
				if (!child.IsDisposed && chromiumWebBrowser != null && chromiumWebBrowser.IsBrowserInitialized && !chromiumWebBrowser.IsDisposed)
				{
					break;
				}
				await Task.Delay(100);
			}
			ChromiumWebBrowser chromiumWebBrowser2 = child._active?.Browser;
			childReady = !child.IsDisposed && chromiumWebBrowser2 != null && chromiumWebBrowser2.IsBrowserInitialized && !chromiumWebBrowser2.IsDisposed && child.Visible && child.Opacity == 0.0;
			report($"ctrl-n-child-created={childCreated} hiddenNoActivate={childReady} childCount={_childWindows.Count}");
			child._closingWindowIndividually = true;
			child.Close();
		}
		DateTime closeDeadline = DateTime.UtcNow.AddSeconds(5.0);
		while (DateTime.UtcNow < closeDeadline && _childWindows.Count != initialChildren)
		{
			await Task.Delay(50);
		}
		bool flag = !base.IsDisposed && parentTab.IsBrowserInitialized && !parentTab.IsDisposed;
		bool flag2 = _childWindows.Count == initialChildren;
		report($"ctrl-n-parent-preserved={flag} child-closed={flag2} remainingChildren={_childWindows.Count} parentTabs={_browserTabs.Count((BrowserTab tab) => !tab.AgentOwned)}");
		if (!childCreated || !childReady || !flag2 || !flag)
		{
			throw new InvalidOperationException("Ctrl+N child window did not create/close without disturbing its parent.");
		}
	}

	internal async Task RunPrivateWindowSmokeAsync(Action<string> report)
	{
		ChromiumWebBrowser parentBrowser = _active?.Browser ?? throw new InvalidOperationException("Private-window smoke has no parent browser tab.");
		DateTime readyDeadline = DateTime.UtcNow.AddSeconds(30.0);
		while (DateTime.UtcNow < readyDeadline && (!parentBrowser.IsBrowserInitialized || parentBrowser.IsDisposed || !_rules.HasSnapshot))
		{
			await Task.Delay(100);
		}
		if (!parentBrowser.IsBrowserInitialized || parentBrowser.IsDisposed || !_rules.HasSnapshot)
		{
			throw new TimeoutException("Parent browser or current FocusFense snapshot was unavailable for private-window smoke.");
		}
		DateTime pageDeadline = DateTime.UtcNow.AddSeconds(10.0);
		while (DateTime.UtcNow < pageDeadline)
		{
			if (!parentBrowser.IsLoading)
			{
				BrowserTab? active = _active;
				if (active != null && active.InitialNavigationReady)
				{
					break;
				}
			}
			await Task.Delay(100);
		}
		if (!parentBrowser.IsLoading)
		{
			BrowserTab? active2 = _active;
			if (active2 != null && active2.InitialNavigationReady)
			{
				if (_sessionPersistenceEnabled)
				{
					SaveSessionSnapshot();
					BrowserWindowSessionStore.SetActiveWindow(_dataRoot, _windowSessionId);
				}
				await Task.Delay(800);
				string sessionPath = Path.Combine(_dataRoot, "Session", "windows-v1.json");
				string sessionBefore = (File.Exists(sessionPath) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sessionPath))) : "missing");
				string[] historyBefore = (from entry in _library.LoadHistory()
					select entry.Url + "|" + entry.VisitedAt.ToUnixTimeMilliseconds()).ToArray();
				int initialChildren = _childWindows.Count;
				IBrowserHost obj = parentBrowser.GetBrowser()?.GetHost() ?? throw new InvalidOperationException("Parent CEF host was unavailable.");
				CefEventFlags modifiers = CefEventFlags.ShiftDown | CefEventFlags.ControlDown;
				obj.SendKeyEvent(new KeyEvent
				{
					Type = KeyEventType.RawKeyDown,
					WindowsKeyCode = 78,
					NativeKeyCode = 78,
					Modifiers = modifiers
				});
				obj.SendKeyEvent(new KeyEvent
				{
					Type = KeyEventType.KeyUp,
					WindowsKeyCode = 78,
					NativeKeyCode = 78,
					Modifiers = modifiers
				});
				DateTime createDeadline = DateTime.UtcNow.AddSeconds(8.0);
				while (DateTime.UtcNow < createDeadline && _childWindows.Count != initialChildren + 1)
				{
					await Task.Delay(50);
				}
				MainForm child = ((_childWindows.Count == initialChildren + 1) ? _childWindows.Last() : null);
				if (child == null)
				{
					throw new InvalidOperationException("Ctrl+Shift+N did not create a private browser window.");
				}
				try
				{
					DateTime privateDeadline = DateTime.UtcNow.AddSeconds(15.0);
					while (DateTime.UtcNow < privateDeadline)
					{
						ChromiumWebBrowser chromiumWebBrowser = child._active?.Browser;
						if (chromiumWebBrowser != null && chromiumWebBrowser.IsBrowserInitialized && !chromiumWebBrowser.IsDisposed && child._privateRequestContext != null)
						{
							break;
						}
						await Task.Delay(100);
					}
					ChromiumWebBrowser privateBrowser = child._active?.Browser;
					if (privateBrowser == null || !privateBrowser.IsBrowserInitialized || privateBrowser.IsDisposed || child._privateRequestContext == null)
					{
						throw new TimeoutException("Private CEF browser/request context did not initialize.");
					}
					bool contextPrivate = !child._privateRequestContext.IsGlobal && child._privateRequestContext.CachePath.Length == 0 && !child._privateRequestContext.IsSame(Cef.GetGlobalRequestContext()) && privateBrowser.RequestContext == child._privateRequestContext;
					DateTime privateDnrDeadline = DateTime.UtcNow.AddSeconds(15.0);
					while (DateTime.UtcNow < privateDnrDeadline && child._focusFenseDnrController.AppliedRevision != _rules.RulesRevision)
					{
						await Task.Delay(100);
					}
					bool flag = child._focusFenseDnrController.AppliedRevision == _rules.RulesRevision;
					bool flag2 = child._rules == _rules && child._youtubeBudgetSync == _youtubeBudgetSync && child._webtoonBudgetSync == _webtoonBudgetSync;
					report($"private-window-created={child._privateBrowsing} privateContextMemoryOnly={contextPrivate} privateWebSocketDnrApplied={flag} sessionsDisabled={!child._sessionPersistenceEnabled} sharedFocusServices={flag2} hiddenNoActivate={child.Visible && child.Opacity == 0.0}");
					if (!contextPrivate || !flag || !flag2 || child._sessionPersistenceEnabled || !child._privateBrowsing)
					{
						throw new InvalidOperationException("Private-window context or shared FocusFense service contract failed.");
					}
					ICookieManager privateCookieManager = child._privateRequestContext.GetCookieManager(null);
					bool cookieStored = await privateCookieManager.SetCookieAsync("https://3f-private-cookie-probe.invalid/", new Cookie
					{
						Name = "3f_private_qa",
						Value = "isolated",
						Path = "/",
						HttpOnly = true,
						Secure = true
					}).WaitAsync(TimeSpan.FromSeconds(5.0));
					List<Cookie> privateCookies = await privateCookieManager.VisitUrlCookiesAsync("https://3f-private-cookie-probe.invalid/", includeHttpOnly: true).WaitAsync(TimeSpan.FromSeconds(5.0));
					List<Cookie> globalCookies = await Cef.GetGlobalRequestContext().GetCookieManager(null).VisitUrlCookiesAsync("https://3f-private-cookie-probe.invalid/", includeHttpOnly: true)
						.WaitAsync(TimeSpan.FromSeconds(5.0));
					using (RequestContext peerPrivateContext = new RequestContext(new RequestContextSettings
					{
						CachePath = string.Empty,
						PersistSessionCookies = false
					}))
					{
						List<Cookie> source = await peerPrivateContext.GetCookieManager(null).VisitUrlCookiesAsync("https://3f-private-cookie-probe.invalid/", includeHttpOnly: true).WaitAsync(TimeSpan.FromSeconds(5.0));
						bool num = cookieStored && privateCookies.Any((Cookie cookie) => cookie.Name == "3f_private_qa" && cookie.Value == "isolated") && globalCookies.All((Cookie cookie) => cookie.Name != "3f_private_qa") && source.All((Cookie cookie) => cookie.Name != "3f_private_qa");
						report($"private-cookie-in-context={privateCookies.Any((Cookie cookie) => cookie.Name == "3f_private_qa")} global-profile-isolated={globalCookies.All((Cookie cookie) => cookie.Name != "3f_private_qa")} peer-private-isolated={source.All((Cookie cookie) => cookie.Name != "3f_private_qa")}");
						if (!num)
						{
							throw new InvalidOperationException("Private cookie was not isolated to its in-memory request context.");
						}
					}
					string probeDomain = _rules.GetFirstBlockedDomainForQa();
					if (probeDomain == null)
					{
						throw new InvalidOperationException("Current FocusFense snapshot contains no exact blocked domain suitable for an offline request-handler probe.");
					}
					string text = "https://" + probeDomain + "/";
					if (FocusFenseNavigationPolicy.DecideNavigation(text, child._rules).Action != NavigationPolicyAction.Block)
					{
						throw new InvalidOperationException("FocusFense did not classify its selected blocked-domain probe as blocked.");
					}
					child.NavigateTab(child._active, text);
					await Task.Delay(900);
					Uri result;
					bool flag3 = !Uri.TryCreate(privateBrowser.GetBrowser()?.MainFrame?.Url ?? string.Empty, UriKind.Absolute, out result) || !result.IdnHost.Equals(probeDomain, StringComparison.OrdinalIgnoreCase);
					report($"private-window-ff-request-blocked={flag3} requestedDomainMatchedRule=true extensionsSkipped=true");
					if (!flag3)
					{
						throw new InvalidOperationException("The private window navigated to a FocusFense-blocked host.");
					}
					await child.RecordSettledVisitAsync(child._active, privateBrowser);
					string[] array = (from entry in _library.LoadHistory()
						select entry.Url + "|" + entry.VisitedAt.ToUnixTimeMilliseconds()).ToArray();
					bool flag4 = historyBefore.SequenceEqual(array);
					report($"private-window-historyUnchanged={flag4} visitCountBefore={historyBefore.Length} visitCountAfter={array.Length}");
					if (!flag4)
					{
						throw new InvalidOperationException("Private navigation changed normal browsing history.");
					}
				}
				finally
				{
					child._closingWindowIndividually = true;
					child.Close();
				}
				DateTime closeDeadline = DateTime.UtcNow.AddSeconds(8.0);
				while (DateTime.UtcNow < closeDeadline && _childWindows.Count != initialChildren)
				{
					await Task.Delay(50);
				}
				string text2 = (File.Exists(sessionPath) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sessionPath))) : "missing");
				bool flag5 = !base.IsDisposed && !parentBrowser.IsDisposed && parentBrowser.IsBrowserInitialized;
				bool flag6 = _childWindows.Count == initialChildren;
				bool flag7 = sessionBefore == text2;
				report($"private-window-closed={flag6} contextDisposed={child._privateRequestContext?.IsDisposed ?? false} parentPreserved={flag5} normalSessionUnchanged={flag7}");
				if (flag6 && flag5 && flag7)
				{
					RequestContext? privateRequestContext = child._privateRequestContext;
					if (privateRequestContext != null && privateRequestContext.IsDisposed)
					{
						return;
					}
				}
				throw new InvalidOperationException("Private window did not close cleanly without affecting the normal session.");
			}
		}
		throw new TimeoutException("Normal QA window did not settle before taking the private-session baseline.");
	}

	private static int CountBorderColorPixels(Bitmap bitmap, Color border)
	{
		int num = 0;
		for (int i = 0; i < bitmap.Height; i++)
		{
			for (int j = 0; j < bitmap.Width; j++)
			{
				Color pixel = bitmap.GetPixel(j, i);
				if (Math.Abs(pixel.R - border.R) <= 24 && Math.Abs(pixel.G - border.G) <= 24 && Math.Abs(pixel.B - border.B) <= 24)
				{
					num++;
				}
			}
		}
		return num;
	}

	internal async Task RunDownloadSmokeAsync(Action<string> report)
	{
		ChromiumWebBrowser browser = _active?.Browser;
		if (browser == null)
		{
			throw new InvalidOperationException("Download QA has no active browser.");
		}
		Directory.CreateDirectory(_downloadDirectory);
		DateTime readyDeadline = DateTime.UtcNow.AddSeconds(10.0);
		while (DateTime.UtcNow < readyDeadline && (!browser.IsBrowserInitialized || browser.IsLoading || !(browser.GetBrowser()?.MainFrame?.Url.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)).GetValueOrDefault()))
		{
			await Task.Delay(100);
		}
		string startUrl = browser.GetBrowser()?.MainFrame?.Url ?? string.Empty;
		if (!browser.IsBrowserInitialized || browser.IsLoading || !startUrl.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase))
		{
			throw new TimeoutException("CEF new-tab page did not settle for download QA.");
		}
		await Task.Delay(500);
		report($"download-qa-startpage ready={!browser.IsLoading} isInternal={startUrl.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)}");
		TaskCompletionSource loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		EventHandler<FrameLoadEndEventArgs> onLoadEnd = delegate(object? _, FrameLoadEndEventArgs e)
		{
			if (e.Frame.IsMain)
			{
				loaded.TrySetResult();
			}
		};
		browser.FrameLoadEnd += onLoadEnd;
		try
		{
			browser.LoadHtml("<!doctype html><html><head><meta charset='utf-8'></head><body style='margin:24px;display:flex;gap:16px'><a id='first' download='3f-download-qa.txt' href='data:text/plain;charset=utf-8,first-download'>first</a><a id='collision' download='3f-download-qa.txt' href='data:text/plain;charset=utf-8,second-download'>collision</a><a id='unicode' download='한글-資料.txt' href='data:text/plain;charset=utf-8,unicode-download'>unicode</a><a id='traversal' download='../../escape?.txt' href='data:text/plain;charset=utf-8,traversal-download'>traversal</a></body></html>");
			await loaded.Task.WaitAsync(TimeSpan.FromSeconds(8.0));
		}
		finally
		{
			browser.FrameLoadEnd -= onLoadEnd;
		}
		(string Id, string Contents)[] cases = new(string, string)[4]
		{
			("first", "first-download"),
			("collision", "second-download"),
			("unicode", "unicode-download"),
			("traversal", "traversal-download")
		};
		List<(string Path, string Contents)> results = new List<(string, string)>();
		_qaDownloadCompletions.Clear();
		(string Id, string Contents)[] array = cases;
		for (int i = 0; i < array.Length; i++)
		{
			(string, string) tuple = array[i];
			List<(string Path, string Contents)> list = results;
			list.Add(await TriggerAndRead(tuple.Item1, tuple.Item2));
		}
		foreach (var result2 in results)
		{
			TaskCompletionSource<bool> value;
			bool flag = !_qaDownloadCompletions.TryGetValue(Path.GetFullPath(result2.Path), out value);
			if (!flag)
			{
				flag = !(await value.Task.WaitAsync(TimeSpan.FromSeconds(12.0)));
			}
			if (flag)
			{
				throw new TimeoutException("Chromium did not signal completed download for '" + Path.GetFileName(result2.Path) + "'.");
			}
		}
		bool flag2 = results.All<(string, string)>(delegate((string Path, string Contents) result)
		{
			string fullPath2 = Path.GetFullPath(result.Path);
			ReadOnlySpan<char> readOnlySpan2 = Path.GetFullPath(_downloadDirectory);
			char reference2 = Path.DirectorySeparatorChar;
			return fullPath2.StartsWith(string.Concat(readOnlySpan2, new ReadOnlySpan<char>(ref reference2)), StringComparison.OrdinalIgnoreCase);
		});
		bool flag3 = Path.GetFileName(results[1].Path) == "3f-download-qa (1).txt";
		bool flag4 = Path.GetFileName(results[2].Path) == "한글-資料.txt";
		bool flag5 = results.Select<(string, string), bool>(((string Path, string Contents) result, int index) => result.Contents == cases[index].Contents).All((bool match) => match);
		bool flag6 = results.Select<(string, string), string>(((string Path, string Contents) result) => Path.GetFullPath(result.Path)).Distinct<string>(StringComparer.OrdinalIgnoreCase).Count() == cases.Length;
		bool flag7 = results.All<(string, string)>(((string Path, string Contents) result) => File.Exists(result.Path));
		bool flag8 = results.Select<(string, string), bool>(((string Path, string Contents) result, int index) => File.Exists(result.Path) && File.ReadAllText(result.Path) == cases[index].Contents).All((bool match) => match);
		string dispatchedOpenPath = null;
		bool flag9;
		bool flag10;
		using (DownloadsDialog downloadsDialog = new DownloadsDialog(_downloadDirectory, delegate(string path)
		{
			dispatchedOpenPath = Path.GetFullPath(path);
		}))
		{
			downloadsDialog.RefreshFilesForQa();
			flag9 = downloadsDialog.ListedFileCount == cases.Length;
			flag10 = downloadsDialog.OpenFileForQa("3f-download-qa.txt");
		}
		string item = results.FirstOrDefault<(string, string)>(((string Path, string Contents) result) => Path.GetFileName(result.Path) == "3f-download-qa.txt").Item1;
		bool flag11 = flag10 && item != null && string.Equals(dispatchedOpenPath, Path.GetFullPath(item), StringComparison.OrdinalIgnoreCase) && File.Exists(dispatchedOpenPath);
		DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(115, 5);
		defaultInterpolatedStringHandler.AppendLiteral("downloads-shelf listed=");
		defaultInterpolatedStringHandler.AppendFormatted(flag9);
		defaultInterpolatedStringHandler.AppendLiteral(" entries=");
		defaultInterpolatedStringHandler.AppendFormatted(cases.Length);
		defaultInterpolatedStringHandler.AppendLiteral(" selectedFileDispatch=");
		defaultInterpolatedStringHandler.AppendFormatted(flag10);
		defaultInterpolatedStringHandler.AppendLiteral(" openDispatch=");
		defaultInterpolatedStringHandler.AppendFormatted(flag11);
		defaultInterpolatedStringHandler.AppendLiteral(" targetContained=");
		int value2;
		if (dispatchedOpenPath != null)
		{
			string fullPath = Path.GetFullPath(dispatchedOpenPath);
			ReadOnlySpan<char> readOnlySpan = Path.GetFullPath(_downloadDirectory);
			char reference = Path.DirectorySeparatorChar;
			value2 = (fullPath.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase) ? 1 : 0);
		}
		else
		{
			value2 = 0;
		}
		defaultInterpolatedStringHandler.AppendFormatted((byte)value2 != 0);
		defaultInterpolatedStringHandler.AppendLiteral(" externalProcessLaunched=false");
		report(defaultInterpolatedStringHandler.ToStringAndClear());
		if (!flag9 || !flag11)
		{
			throw new InvalidOperationException("Downloads shelf did not list the completed fixtures or dispatch the selected contained file.");
		}
		report($"browser-download cases={results.Count} destinations={string.Join("|", results.Select<(string, string), string>(((string Path, string Contents) result) => Path.GetFileName(result.Path)))} collisionHandled={flag3} unicodePreserved={flag4} pathTraversalContained={flag2} uniqueDestinations={flag6} bytesMatch={flag5} persistentFiles={flag7} persistedContentsMatch={flag8}");
		if (!flag2 || !flag3 || !flag4 || !flag6 || !flag5 || !flag7 || !flag8 || results.Count != cases.Length)
		{
			throw new InvalidOperationException("One or more isolated browser download acceptance checks failed.");
		}
		async Task<(string Path, string Contents)> TriggerAndRead(string id, string expectedContents)
		{
			JavascriptResponse javascriptResponse = await browser.GetBrowser().MainFrame.EvaluateScriptAsync("(() => { const r=document.querySelector('#" + id + "')?.getBoundingClientRect(); return r ? JSON.stringify({x:Math.round(r.left+r.width/2),y:Math.round(r.top+r.height/2)}) : ''; })()");
			if (!javascriptResponse.Success || !(javascriptResponse.Result is string text) || string.IsNullOrWhiteSpace(text))
			{
				throw new InvalidOperationException($"Download test link '{id}' was not present; JS success={javascriptResponse.Success}.");
			}
			using JsonDocument point = JsonDocument.Parse(text);
			int @int = point.RootElement.GetProperty("x").GetInt32();
			int int2 = point.RootElement.GetProperty("y").GetInt32();
			IBrowserHost obj = browser.GetBrowser()?.GetHost() ?? throw new InvalidOperationException("CEF host was unavailable for download gesture.");
			obj.SendFocusEvent(setFocus: true);
			obj.SendMouseMoveEvent(@int, int2, mouseLeave: false, CefEventFlags.None);
			obj.SendMouseClickEvent(@int, int2, MouseButtonType.Left, mouseUp: false, 1, CefEventFlags.None);
			obj.SendMouseClickEvent(@int, int2, MouseButtonType.Left, mouseUp: true, 1, CefEventFlags.None);
			DateTime deadline = DateTime.UtcNow.AddSeconds(12.0);
			while (DateTime.UtcNow < deadline)
			{
				foreach (string path2 in Directory.EnumerateFiles(_downloadDirectory))
				{
					try
					{
						string text2 = await File.ReadAllTextAsync(path2);
						if (text2 == expectedContents)
						{
							return (Path: path2, Contents: text2);
						}
					}
					catch (IOException)
					{
					}
				}
				await Task.Delay(100);
			}
			throw new TimeoutException("Download '" + id + "' did not complete at the expected path with expected contents.");
		}
	}

	internal async Task RunDownloadCancelSmokeAsync(Action<string> report)
	{
		Program.QaLog($"download cancellation QA entered visible={base.Visible} handle=0x{((IntPtr)base.Handle).ToInt64():X}");
		ChromiumWebBrowser browser = _active?.Browser ?? throw new InvalidOperationException("Download cancellation QA has no active browser.");
		Directory.CreateDirectory(_downloadDirectory);
		DateTime browserReadyDeadline = DateTime.UtcNow.AddSeconds(15.0);
		while (DateTime.UtcNow < browserReadyDeadline && (!browser.IsBrowserInitialized || browser.IsDisposed || !browser.CanExecuteJavascriptInMainFrame))
		{
			await Task.Delay(100);
		}
		if (browser.IsDisposed || !browser.IsBrowserInitialized || !browser.CanExecuteJavascriptInMainFrame)
		{
			throw new TimeoutException("CEF browser did not initialize its main-frame script context for download cancellation QA.");
		}
		Program.QaLog($"download cancellation QA browserReady={browser.IsBrowserInitialized} disposed={browser.IsDisposed} frame={browser.GetBrowser()?.MainFrame?.Url}");
		await LoadFixture();
		TaskCompletionSource<BrowserDownloadHandler.ActiveDownloadSnapshot> pausedDownload = new TaskCompletionSource<BrowserDownloadHandler.ActiveDownloadSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
		BrowserDownloadHandler.ActiveDownloadChanged += PauseFirstUpdate;
		try
		{
			await ClickBlob("slow", large: true);
			await pausedDownload.Task.WaitAsync(TimeSpan.FromSeconds(10.0));
		}
		finally
		{
			BrowserDownloadHandler.ActiveDownloadChanged -= PauseFirstUpdate;
		}
		await Task.Delay(100);
		BrowserDownloadHandler.ActiveDownloadSnapshot active = BrowserDownloadHandler.GetActiveDownloads().FirstOrDefault((BrowserDownloadHandler.ActiveDownloadSnapshot item) => Path.GetFileName(item.Path) == "cancel-recovery.txt");
		if ((object)active == null || active.Callback == null)
		{
			throw new TimeoutException("Paused Blob download did not remain active in CEF.");
		}
		bool dialogListed;
		bool cancellationAccepted;
		using (DownloadsDialog dialog = new DownloadsDialog(_downloadDirectory))
		{
			dialogListed = dialog.ListedActiveDownloadCount == 1;
			cancellationAccepted = await dialog.CancelDownloadForQa(active.Id);
		}
		DateTime cancelledDeadline = DateTime.UtcNow.AddSeconds(8.0);
		while (DateTime.UtcNow < cancelledDeadline && BrowserDownloadHandler.GetActiveDownloads().Any((BrowserDownloadHandler.ActiveDownloadSnapshot item) => item.Id == active.Id))
		{
			await Task.Delay(50);
		}
		await Task.Delay(250);
		bool cleanAfterCancel = !File.Exists(active.Path) && !File.Exists(active.Path + ".crdownload") && !BrowserDownloadHandler.GetActiveDownloads().Any((BrowserDownloadHandler.ActiveDownloadSnapshot item) => item.Id == active.Id);
		if (!cleanAfterCancel)
		{
			throw new IOException("Cancelled download retained a partial file or active reservation.");
		}
		await LoadFixture();
		await ClickBlob("recovery", large: false);
		string recoveredPath = Path.Combine(_downloadDirectory, "cancel-recovery.txt");
		DateTime recoveryDeadline = DateTime.UtcNow.AddSeconds(10.0);
		while (DateTime.UtcNow < recoveryDeadline && (!File.Exists(recoveredPath) || File.ReadAllText(recoveredPath) != "cancel-recovery-ok"))
		{
			await Task.Delay(50);
		}
		bool flag = File.Exists(recoveredPath) && File.ReadAllText(recoveredPath) == "cancel-recovery-ok";
		report($"download-cancel activeListed={dialogListed} pausedBeforeCancel={active.State == "Paused"} cancellationAccepted={cancellationAccepted} partialAndReservationCleaned={cleanAfterCancel} sameNameRecovery={flag} fixture=browser-blob noNetwork=true");
		if (!dialogListed || !cancellationAccepted || !cleanAfterCancel || !flag)
		{
			throw new InvalidOperationException("Download cancel/recovery acceptance failed.");
		}
		async Task ClickBlob(string id, bool large)
		{
			Program.QaLog($"download cancellation QA blob prepare begin id={id} large={large}");
			JavascriptResponse javascriptResponse = await browser.GetBrowser().MainFrame.EvaluateScriptAsync($"(() => {{const a=document.querySelector('#{id}');const b={(large ? "new Blob([new Uint8Array(67108864)],{type:'application/octet-stream'})" : "new Blob(['cancel-recovery-ok'],{type:'text/plain'})")};a.href=URL.createObjectURL(b);a.download='cancel-recovery.txt';const r=a.getBoundingClientRect();return JSON.stringify({{x:Math.round(r.left+r.width/2),y:Math.round(r.top+r.height/2)}})}})()");
			Program.QaLog($"download cancellation QA blob prepare returned success={javascriptResponse.Success} message={javascriptResponse.Message}");
			if (!javascriptResponse.Success || !(javascriptResponse.Result is string json))
			{
				throw new InvalidOperationException("QA Blob download anchor was unavailable: " + javascriptResponse.Message);
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(json);
			int @int = jsonDocument.RootElement.GetProperty("x").GetInt32();
			int int2 = jsonDocument.RootElement.GetProperty("y").GetInt32();
			IBrowserHost host = browser.GetBrowser().GetHost();
			host.SendFocusEvent(setFocus: true);
			host.SendMouseMoveEvent(@int, int2, mouseLeave: false, CefEventFlags.None);
			host.SendMouseClickEvent(@int, int2, MouseButtonType.Left, mouseUp: false, 1, CefEventFlags.None);
			host.SendMouseClickEvent(@int, int2, MouseButtonType.Left, mouseUp: true, 1, CefEventFlags.None);
			Program.QaLog("download cancellation QA blob click dispatched id=" + id);
		}
		async Task LoadFixture()
		{
			TaskCompletionSource loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			EventHandler<FrameLoadEndEventArgs> onLoadEnd = delegate(object? _, FrameLoadEndEventArgs e)
			{
				if (e.Frame.IsMain)
				{
					loaded.TrySetResult();
				}
			};
			browser.FrameLoadEnd += onLoadEnd;
			try
			{
				Program.QaLog("download cancellation QA fixture navigation begin");
				browser.LoadHtml("<!doctype html><meta charset='utf-8'><a id='slow'>slow fixture</a><a id='recovery'>recovery fixture</a>");
				Program.QaLog("download cancellation QA fixture LoadHtml returned");
				await loaded.Task.WaitAsync(TimeSpan.FromSeconds(8.0));
				DateTime domDeadline = DateTime.UtcNow.AddSeconds(5.0);
				bool fixtureDomReady = false;
				while (DateTime.UtcNow < domDeadline)
				{
					if (browser.CanExecuteJavascriptInMainFrame)
					{
						JavascriptResponse javascriptResponse2 = await browser.GetBrowser().MainFrame.EvaluateScriptAsync("!!document.querySelector('#slow') && !!document.querySelector('#recovery')");
						if (javascriptResponse2.Success)
						{
							object result = javascriptResponse2.Result;
							if (result is bool && (bool)result)
							{
								fixtureDomReady = true;
								break;
							}
						}
					}
					await Task.Delay(50);
				}
				if (!fixtureDomReady)
				{
					throw new TimeoutException("Download cancellation fixture DOM did not become ready after FrameLoadEnd.");
				}
				Program.QaLog("download cancellation QA fixture frame load complete");
			}
			finally
			{
				browser.FrameLoadEnd -= onLoadEnd;
			}
		}
		void PauseFirstUpdate(BrowserDownloadHandler.ActiveDownloadSnapshot snapshot)
		{
			if (Path.GetFileName(snapshot.Path) != "cancel-recovery.txt" || snapshot.Callback == null)
			{
				return;
			}
			try
			{
				snapshot.Callback.Pause();
				pausedDownload.TrySetResult(snapshot with
				{
					State = "Paused"
				});
			}
			catch (Exception exception)
			{
				pausedDownload.TrySetException(exception);
			}
		}
	}

	internal async Task RunDownloadResumeHttpSmokeAsync(Action<string> report, bool interruptFirstResponse = false, bool manualInterruptedResume = false, bool externalEndpoint = false)
	{
		string fileName = (externalEndpoint ? "10MB.zip" : "3f-resume-qa.bin");
		ChromiumWebBrowser browser = _active?.Browser ?? throw new InvalidOperationException("HTTP resume QA has no active browser.");
		TaskCompletionSource<BrowserDownloadHandler.ActiveDownloadSnapshot> pausedAtFirstUpdate;
		int? activeDownloadId;
		int firstPauseRequested;
		using (DownloadResumeQaFixture fixture = new DownloadResumeQaFixture(interruptFirstResponse || manualInterruptedResume, manualInterruptedResume))
		{
			Uri downloadUri = (externalEndpoint ? new Uri("https://download.thinkbroadband.com/10MB.zip") : fixture.DownloadUri);
			long expectedLength = (externalEndpoint ? 10485760 : fixture.Length);
			string expectedSha256 = (externalEndpoint ? null : fixture.ExpectedSha256);
			Directory.CreateDirectory(_downloadDirectory);
			DateTime readyDeadline = DateTime.UtcNow.AddSeconds(15.0);
			while (DateTime.UtcNow < readyDeadline && (!browser.IsBrowserInitialized || browser.IsDisposed || !_rules.HasSnapshot))
			{
				await Task.Delay(100);
			}
			if (!browser.IsBrowserInitialized || browser.IsDisposed || !_rules.HasSnapshot)
			{
				throw new TimeoutException("Browser/FocusFense policy was not ready for HTTP download QA.");
			}
			DateTime policyReadyDeadline = DateTime.UtcNow.AddSeconds(30.0);
			while (DateTime.UtcNow < policyReadyDeadline)
			{
				if (!browser.IsLoading)
				{
					BrowserTab? active2 = _active;
					if (active2 != null && active2.InitialNavigationReady && !(_focusFenseDnrController.AppliedRevision != _rules.RulesRevision))
					{
						break;
					}
				}
				await Task.Delay(100);
			}
			if (!browser.IsLoading)
			{
				BrowserTab? active3 = _active;
				if (active3 != null && active3.InitialNavigationReady && !(_focusFenseDnrController.AppliedRevision != _rules.RulesRevision))
				{
					if (_rules.IsBlocked(downloadUri))
					{
						throw new InvalidOperationException("FocusFense currently blocks the HTTP QA host " + downloadUri.IdnHost + "; no request was sent and policy will not be changed.");
					}
					pausedAtFirstUpdate = new TaskCompletionSource<BrowserDownloadHandler.ActiveDownloadSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
					activeDownloadId = null;
					firstPauseRequested = 0;
					BrowserDownloadHandler.ActiveDownloadChanged += PauseFirstHttpUpdate;
					try
					{
						Program.QaLog(externalEndpoint ? $"external HTTPS resume begin host={downloadUri.IdnHost} expectedBytes={expectedLength} pauseThreshold={65536} policyAllowed=true" : $"loopback HTTP {(interruptFirstResponse ? "interruption" : "range resume")} fixture begin host={"3f-resume.qa.invalid"} port={fixture.Port} expectedBytes={expectedLength} expectedSha256={fixture.ExpectedSha256} network=loopback-only");
						browser.Load(downloadUri.AbsoluteUri);
						if (interruptFirstResponse)
						{
							DateTime retryDeadline = DateTime.UtcNow.AddSeconds(60.0);
							KeyValuePair<string, TaskCompletionSource<bool>>? completedDownload = null;
							while (DateTime.UtcNow < retryDeadline)
							{
								completedDownload = _qaDownloadCompletions.FirstOrDefault<KeyValuePair<string, TaskCompletionSource<bool>>>((KeyValuePair<string, TaskCompletionSource<bool>> pair) => pair.Value.Task.IsCompletedSuccessfully && pair.Value.Task.Result);
								if (completedDownload.HasValue && completedDownload.GetValueOrDefault().Key != null)
								{
									break;
								}
								await Task.Delay(100);
							}
							string finalPath = completedDownload?.Key;
							bool fileExists = finalPath != null && File.Exists(finalPath);
							long finalBytesAfterRetry = (fileExists ? new FileInfo(finalPath).Length : 0);
							string retryHash = string.Empty;
							if (fileExists)
							{
								FileStream retryFile = File.OpenRead(finalPath);
								try
								{
									retryHash = Convert.ToHexString(await SHA256.HashDataAsync(retryFile)).ToLowerInvariant();
								}
								finally
								{
									if (retryFile != null)
									{
										await retryFile.DisposeAsync();
									}
								}
							}
							bool flag = fixture.RangeStarts.Count > 1 && fixture.RangeStarts.Skip(1).Any((long start) => start > 0);
							bool num = fileExists && flag && finalBytesAfterRetry == expectedLength && string.Equals(retryHash, fixture.ExpectedSha256, StringComparison.OrdinalIgnoreCase);
							report($"http-download-interruption autoRangeRetryObserved={flag} rangesObserved={string.Join(',', fixture.RangeStarts)} requestCount={fixture.RequestCount} completed={completedDownload.HasValue} file={Path.GetFileName(finalPath ?? string.Empty)} expectedBytes={expectedLength} actualBytes={finalBytesAfterRetry} hashMatches={string.Equals(retryHash, fixture.ExpectedSha256, StringComparison.OrdinalIgnoreCase)} hostAllowed={!_rules.IsBlocked(downloadUri)} fixture=loopback-only");
							if (!num)
							{
								throw new InvalidOperationException("Interrupted HTTP download did not auto-retry with a byte range and match the expected file hash.");
							}
							return;
						}
						BrowserDownloadHandler.ActiveDownloadSnapshot pausedSnapshot;
						try
						{
							pausedSnapshot = await pausedAtFirstUpdate.Task.WaitAsync(TimeSpan.FromSeconds(20.0));
						}
						catch (TimeoutException)
						{
							IEnumerable<string> values = from item in BrowserDownloadHandler.GetActiveDownloads()
								select $"id={item.Id},state={item.State},callback={item.Callback != null},disposed={item.CallbackDisposed},bytes={item.ReceivedBytes}";
							DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(67, 4);
							defaultInterpolatedStringHandler.AppendLiteral("HTTP interruption wait timed out requests=");
							defaultInterpolatedStringHandler.AppendFormatted(fixture.RequestCount);
							defaultInterpolatedStringHandler.AppendLiteral(" ranges=");
							defaultInterpolatedStringHandler.AppendFormatted(string.Join(',', fixture.RangeStarts));
							defaultInterpolatedStringHandler.AppendLiteral(" active=[");
							defaultInterpolatedStringHandler.AppendFormatted(string.Join(';', values));
							defaultInterpolatedStringHandler.AppendLiteral("] files=");
							IEnumerable<string?> values2;
							if (!Directory.Exists(_downloadDirectory))
							{
								IEnumerable<string> enumerable = Array.Empty<string>();
								values2 = enumerable;
							}
							else
							{
								values2 = Directory.GetFiles(_downloadDirectory).Select(Path.GetFileName);
							}
							defaultInterpolatedStringHandler.AppendFormatted(string.Join(',', values2));
							Program.QaLog(defaultInterpolatedStringHandler.ToStringAndClear());
							throw;
						}
						activeDownloadId = pausedSnapshot.Id;
						BrowserDownloadHandler.ActiveDownloadSnapshot active = null;
						DateTime pauseDeadline = DateTime.UtcNow.AddSeconds(10.0);
						while (DateTime.UtcNow < pauseDeadline)
						{
							active = BrowserDownloadHandler.GetActiveDownloads().FirstOrDefault((BrowserDownloadHandler.ActiveDownloadSnapshot item) => item.Id == pausedSnapshot.Id);
							if ((!(interruptFirstResponse || manualInterruptedResume)) ? ((object)active != null && active.Callback != null && active.State == "Paused" && active.IsPaused) : ((object)active != null && active.Callback != null && active.State == "Interrupted"))
							{
								break;
							}
							await Task.Delay(50);
						}
						if ((interruptFirstResponse || manualInterruptedResume) ? ((object)active == null || active.Callback == null || !(active.State == "Interrupted")) : ((object)active == null || active.Callback == null || !(active.State == "Paused") || !active.IsPaused))
						{
							throw new TimeoutException($"HTTP download never reported the expected {(interruptFirstResponse ? "Interrupted" : "Paused")} state; lastState={active?.State ?? "missing"}.");
						}
						long bytesAtPause = ReadCurrentDownloadBytes();
						if (bytesAtPause <= 0)
						{
							throw new InvalidDataException("Confirmed paused download had no on-disk bytes to resume.");
						}
						long prefixLengthToVerify = Math.Min(bytesAtPause, 65536L);
						string prefixHashAtPause = await HashPrefixAsync(new string[2]
						{
							active.Path,
							active.Path + ".crdownload"
						}.FirstOrDefault((string path) => File.Exists(path) && new FileInfo(path).Length >= prefixLengthToVerify) ?? throw new InvalidDataException("Paused download did not expose a readable partial file for continuity verification."), prefixLengthToVerify);
						long cefReceivedBytesAtPause = active.ReceivedBytes;
						long cefTotalBytes = active.TotalBytes;
						bool callbackDisposedAtPause = active.CallbackDisposed;
						using (DownloadsDialog downloadsDialog = new DownloadsDialog(_downloadDirectory)
						{
							Opacity = 0.0,
							ShowInTaskbar = false,
							StartPosition = FormStartPosition.Manual,
							Location = new Point(12, 12)
						})
						{
							downloadsDialog.Show(this);
							bool activeRowListed = downloadsDialog.ListedActiveDownloadCount == 1;
							if (!activeRowListed)
							{
								throw new InvalidOperationException("Downloads dialog did not list the paused active transfer.");
							}
							(string Status, string Size)? pausedRow = downloadsDialog.ActiveRowForQa(active.Id);
							string value = ((active.State == "Interrupted") ? "Interrupted · " : "Paused · ");
							int num2;
							if (pausedRow.HasValue)
							{
								var (text, text2) = pausedRow.GetValueOrDefault();
								if (text.StartsWith(value, StringComparison.Ordinal))
								{
									num2 = ((text2 != "—") ? 1 : 0);
									goto IL_123a;
								}
							}
							num2 = 0;
							goto IL_123a;
							IL_123a:
							bool pausedProgressVisible = (byte)num2 != 0;
							Program.QaLog($"paused download row progressVisible={pausedProgressVisible} status={pausedRow?.Status ?? "missing"} size={pausedRow?.Size ?? "missing"}");
							if (!pausedProgressVisible)
							{
								throw new InvalidOperationException("Downloads dialog did not display the paused transfer's on-disk byte progress.");
							}
							bool resumeAccepted = downloadsDialog.ResumeDownloadForQa(active.Id);
							if (!resumeAccepted)
							{
								throw new InvalidOperationException("CEF rejected Resume for the active HTTP download.");
							}
							DateTime progressDeadline2 = DateTime.UtcNow.AddSeconds(30.0);
							long bytesAfterResume = bytesAtPause;
							while (DateTime.UtcNow < progressDeadline2)
							{
								bytesAfterResume = ReadCurrentDownloadBytes();
								if (bytesAfterResume > bytesAtPause || (_qaDownloadCompletions.TryGetValue(Path.GetFullPath(active.Path), out TaskCompletionSource<bool> value2) && value2.Task.IsCompleted) || !BrowserDownloadHandler.GetActiveDownloads().Any((BrowserDownloadHandler.ActiveDownloadSnapshot item) => item.Id == active.Id))
								{
									break;
								}
								await Task.Delay(100);
							}
							TaskCompletionSource<bool> value3;
							Task<bool> task = (_qaDownloadCompletions.TryGetValue(Path.GetFullPath(active.Path), out value3) ? value3.Task : Task.FromResult(result: false));
							bool downloadSettled = false;
							if (bytesAfterResume > bytesAtPause)
							{
								TimeSpan timeout = TimeSpan.FromSeconds(90.0);
								try
								{
									downloadSettled = await task.WaitAsync(timeout);
								}
								catch (TimeoutException)
								{
									downloadSettled = false;
								}
							}
							long finalBytes = (File.Exists(active.Path) ? new FileInfo(active.Path).Length : 0);
							string actualHash = string.Empty;
							if (downloadSettled && File.Exists(active.Path))
							{
								FileStream retryFile = File.OpenRead(active.Path);
								try
								{
									actualHash = Convert.ToHexString(await SHA256.HashDataAsync(retryFile)).ToLowerInvariant();
								}
								finally
								{
									if (retryFile != null)
									{
										await retryFile.DisposeAsync();
									}
								}
							}
							bool hashMatches = expectedSha256 != null && string.Equals(actualHash, expectedSha256, StringComparison.OrdinalIgnoreCase);
							bool flag2 = downloadSettled && File.Exists(active.Path) && finalBytes >= prefixLengthToVerify;
							if (flag2)
							{
								flag2 = string.Equals(await HashPrefixAsync(active.Path, prefixLengthToVerify), prefixHashAtPause, StringComparison.OrdinalIgnoreCase);
							}
							bool flag3 = flag2;
							bool flag4 = expectedSha256 != null || flag3;
							bool num3 = downloadSettled && finalBytes == expectedLength && flag4 && (expectedSha256 == null || hashMatches);
							report($"http-download-resume mode={(externalEndpoint ? "external-https-user-pause" : (manualInterruptedResume ? "terminal-interruption-manual-resume" : (interruptFirstResponse ? "server-interruption-auto-range" : "user-pause")))} expectedState={((active.State == "Interrupted") ? "Interrupted" : "Paused")} cefIsPaused={active.IsPaused} cefReceivedBytesAtPause={cefReceivedBytesAtPause} cefTotalBytes={cefTotalBytes} callbackDisposedAtPause={callbackDisposedAtPause} diskBytesAtPause={bytesAtPause} prefixBytesVerified={prefixLengthToVerify} prefixPreserved={flag3} activeRowListed={activeRowListed} pausedProgressVisible={pausedProgressVisible} pausedRowStatus={pausedRow?.Status ?? "missing"} pausedRowSize={pausedRow?.Size ?? "missing"} resumeControlAccepted={resumeAccepted} bytesAfterResume={bytesAfterResume} completed={downloadSettled} expectedBytes={expectedLength} actualBytes={finalBytes} expectedSha256Available={expectedSha256 != null} hashMatches={hashMatches} rangesObserved={string.Join(',', fixture.RangeStarts)} requestCount={fixture.RequestCount} hostAllowed={!_rules.IsBlocked(downloadUri)} source={(externalEndpoint ? "public-https-random-data" : "loopback-fixture")}");
							if (!num3)
							{
								throw new InvalidOperationException("HTTP download did not resume, preserve its initial bytes, and complete with the expected byte count.");
							}
						}
						long ReadCurrentDownloadBytes()
						{
							long val = (File.Exists(active.Path) ? new FileInfo(active.Path).Length : 0);
							string text3 = active.Path + ".crdownload";
							long val2 = (File.Exists(text3) ? new FileInfo(text3).Length : 0);
							return Math.Max(val, val2);
						}
					}
					finally
					{
						BrowserDownloadHandler.ActiveDownloadChanged -= PauseFirstHttpUpdate;
						if (activeDownloadId.HasValue)
						{
							int id = activeDownloadId.GetValueOrDefault();
							if (BrowserDownloadHandler.GetActiveDownloads().Any((BrowserDownloadHandler.ActiveDownloadSnapshot item) => item.Id == id))
							{
								await BrowserDownloadHandler.CancelActiveDownloadAsync(id);
								DateTime progressDeadline2 = DateTime.UtcNow.AddSeconds(5.0);
								while (DateTime.UtcNow < progressDeadline2 && BrowserDownloadHandler.GetActiveDownloads().Any((BrowserDownloadHandler.ActiveDownloadSnapshot item) => item.Id == id))
								{
									await Task.Delay(50);
								}
							}
						}
					}
					return;
				}
			}
			Program.QaLog($"HTTP download QA startup gate timed out browserInitialized={browser.IsBrowserInitialized} browserLoading={browser.IsLoading} browserDisposed={browser.IsDisposed} initialNavigationReady={_active?.InitialNavigationReady} appliedRevision={_focusFenseDnrController.AppliedRevision} rulesRevision={_rules.RulesRevision} currentHost={(Uri.TryCreate(browser.Address, UriKind.Absolute, out Uri result) ? result.Host : "invalid")}");
			throw new TimeoutException("Initial navigation and FocusFense extension policy had not settled before HTTP download QA.");
		}
		static async Task<string> HashPrefixAsync(string path, long length)
		{
			FileStream prefixStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
			string result2;
			try
			{
				byte[] prefixBytes = new byte[checked((int)length)];
				int read;
				int num4;
				for (read = 0; read < prefixBytes.Length; read += num4)
				{
					num4 = await prefixStream.ReadAsync(prefixBytes.AsMemory(read));
					if (num4 == 0)
					{
						break;
					}
				}
				if (read != prefixBytes.Length)
				{
					throw new InvalidDataException($"Download prefix was shorter than the expected {prefixBytes.Length} bytes.");
				}
				result2 = Convert.ToHexString(SHA256.HashData(prefixBytes)).ToLowerInvariant();
			}
			finally
			{
				if (prefixStream != null)
				{
					await prefixStream.DisposeAsync();
				}
			}
			return result2;
		}
		void PauseFirstHttpUpdate(BrowserDownloadHandler.ActiveDownloadSnapshot snapshot)
		{
			if (!(Path.GetFileName(snapshot.Path) != fileName))
			{
				if (interruptFirstResponse || manualInterruptedResume)
				{
					if (snapshot.State == "Interrupted")
					{
						Program.QaLog($"HTTP interrupted callbackObserved=true disposed={snapshot.CallbackDisposed} available={snapshot.Callback != null} received={snapshot.ReceivedBytes} total={snapshot.TotalBytes}");
						pausedAtFirstUpdate.TrySetResult(snapshot);
					}
				}
				else if ((!externalEndpoint || snapshot.ReceivedBytes >= 65536) && snapshot.ReceivedBytes > 0 && snapshot.Callback != null && Interlocked.CompareExchange(ref firstPauseRequested, 1, 0) == 0)
				{
					activeDownloadId = snapshot.Id;
					try
					{
						snapshot.Callback.Pause();
						pausedAtFirstUpdate.TrySetResult(snapshot);
					}
					catch (Exception exception)
					{
						pausedAtFirstUpdate.TrySetException(exception);
					}
				}
			}
		}
	}

	internal async Task RunPageModuleHotReloadSmokeAsync(Action<string> report)
	{
		ChromiumWebBrowser browser = _active?.Browser;
		DateTime initDeadline = DateTime.UtcNow.AddSeconds(15.0);
		while (DateTime.UtcNow < initDeadline && (browser == null || browser.IsDisposed || !browser.IsBrowserInitialized || !browser.CanExecuteJavascriptInMainFrame))
		{
			await Task.Delay(100);
		}
		if (browser == null || browser.IsDisposed || !browser.IsBrowserInitialized || !browser.CanExecuteJavascriptInMainFrame)
		{
			throw new TimeoutException("Page-module QA timed out waiting for the CEF main-frame V8 context.");
		}
		string scriptPath = Path.Combine(FocusFenseResultFilter.ModulePath, "result-filter.js");
		string manifestPath = Path.Combine(FocusFenseResultFilter.ModulePath, "module.json");
		byte[] originalScript = await File.ReadAllBytesAsync(scriptPath);
		byte[] originalManifest = await File.ReadAllBytesAsync(manifestPath);
		JsonObject originalManifestJson = JsonNode.Parse(originalManifest)?.AsObject() ?? throw new InvalidDataException("QA module manifest could not be parsed.");
		try
		{
			JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync(FocusFenseResultFilter.CreateScript("{\"revision\":\"module-hot-reload-qa\",\"domains\":[],\"keywords\":[],\"videoIds\":[],\"handles\":[],\"channelIds\":[],\"searchResults\":false,\"youtubeResults\":false,\"youtubeHome\":false}"), "focusfense://module-hot-reload-initial.js", 1);
			if (!javascriptResponse.Success)
			{
				throw new InvalidOperationException("Initial module script failed: " + javascriptResponse.Message);
			}
			if (await WaitForModulePageStateAsync(browser, "1.0.0", TimeSpan.FromSeconds(5.0)) == null)
			{
				throw new InvalidOperationException("Initial page filter module did not load in the CEF page.");
			}
			string text = Encoding.UTF8.GetString(originalScript).Replace("moduleSha256:cfg.moduleSha256,page:'starting'", "moduleSha256:cfg.moduleSha256,qaReloadProbe:'1.0.1',page:'starting'", StringComparison.Ordinal);
			if (text == Encoding.UTF8.GetString(originalScript))
			{
				throw new InvalidDataException("QA hot-reload probe anchor was not found in module source.");
			}
			byte[] candidateBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
			string candidateHash = Convert.ToHexString(SHA256.HashData(candidateBytes)).ToLowerInvariant();
			JsonObject candidateManifest = JsonNode.Parse(originalManifest)?.AsObject() ?? throw new InvalidDataException("QA module manifest could not be cloned.");
			candidateManifest["version"] = "1.0.1";
			candidateManifest["sha256"] = candidateHash;
			await File.WriteAllBytesAsync(scriptPath, candidateBytes);
			await File.WriteAllTextAsync(manifestPath, candidateManifest.ToJsonString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			DateTime moduleDeadline = DateTime.UtcNow.AddSeconds(12.0);
			while (DateTime.UtcNow < moduleDeadline && FocusFenseResultFilter.LoadedVersion != "1.0.1")
			{
				await Task.Delay(100);
			}
			if (FocusFenseResultFilter.LoadedVersion != "1.0.1")
			{
				throw new InvalidOperationException("Module file watcher did not promote the valid versioned candidate.");
			}
			JavascriptResponse javascriptResponse2 = await browser.EvaluateScriptAsync(FocusFenseResultFilter.CreateScript("{\"revision\":\"module-hot-reload-qa\",\"domains\":[],\"keywords\":[],\"videoIds\":[],\"handles\":[],\"channelIds\":[],\"searchResults\":false,\"youtubeResults\":false,\"youtubeHome\":false}"), "focusfense://module-hot-reload-v1.0.1.js", 1);
			if (!javascriptResponse2.Success)
			{
				throw new InvalidOperationException("Hot-reloaded module script failed: " + javascriptResponse2.Message);
			}
			string text2 = await WaitForModulePageStateAsync(browser, "1.0.1", TimeSpan.FromSeconds(5.0));
			if (text2 == null || !text2.Contains(candidateHash, StringComparison.Ordinal) || !text2.Contains("qaReloadProbe", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("The running CEF page did not report the hot-reloaded module version/hash.");
			}
			report("page-module-hot-reload version=1.0.1 sha256=" + candidateHash + " state=" + text2);
			JsonObject jsonObject = JsonNode.Parse(originalManifest)?.AsObject() ?? throw new InvalidDataException("Stale-module manifest could not be created.");
			jsonObject["sha256"] = candidateHash;
			await File.WriteAllTextAsync(manifestPath, jsonObject.ToJsonString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			string status;
			bool flag = !FocusFenseResultFilter.TryReload(out status) && FocusFenseResultFilter.LoadedVersion == "1.0.1";
			report($"page-module-stale-rejected={flag} status={status}");
			if (!flag)
			{
				throw new InvalidOperationException("A stale page-module candidate replaced the active module.");
			}
			byte[] bytes = candidateBytes.Concat(new byte[1] { 32 }).ToArray();
			await File.WriteAllBytesAsync(scriptPath, bytes);
			candidateManifest["version"] = "1.0.2";
			await File.WriteAllTextAsync(manifestPath, candidateManifest.ToJsonString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			string status2;
			bool flag2 = !FocusFenseResultFilter.TryReload(out status2) && FocusFenseResultFilter.LoadedVersion == "1.0.1";
			report($"page-module-hash-mismatch-rejected={flag2} status={status2}");
			if (!flag2)
			{
				throw new InvalidOperationException("A hash-mismatched page-module candidate replaced the active module.");
			}
			await File.WriteAllBytesAsync(scriptPath, candidateBytes);
			if (!FocusFenseResultFilter.RollbackLast(out string rollbackStatus))
			{
				throw new InvalidOperationException("Page-module rollback had no previous known-good module.");
			}
			DateTime rollbackDeadline = DateTime.UtcNow.AddSeconds(5.0);
			while (DateTime.UtcNow < rollbackDeadline && FocusFenseResultFilter.LoadedVersion != "1.0.0")
			{
				await Task.Delay(100);
			}
			await browser.EvaluateScriptAsync("(() => { const s=window.__3fFocusFenseResultFilter; if(s?.dispose) s.dispose(); for(const n of document.querySelectorAll('[data-3f-focusfense-hidden=\"1\"]')) { try { const b=JSON.parse(n.getAttribute('data-3f-focusfense-before')||'[]'); if(b[0]) n.style.setProperty('display',b[0],b[1]); else n.style.removeProperty('display'); } catch(_) {} n.removeAttribute('data-3f-focusfense-hidden'); n.removeAttribute('data-3f-focusfense-before'); } document.querySelectorAll('[data-3f-youtube-stat-exempt=\"1\"]').forEach(n=>n.removeAttribute('data-3f-youtube-stat-exempt')); document.getElementById('threef-youtube-stat-exempt-style')?.remove(); delete window.__3fSetYoutubeBudgetVisibility; delete window.__3fFocusFenseResultFilter; })();", "3f://qa-module-rollback-reset.js", 1);
			JavascriptResponse javascriptResponse3 = await browser.EvaluateScriptAsync(FocusFenseResultFilter.CreateScript("{\"revision\":\"module-hot-reload-qa\",\"domains\":[],\"keywords\":[],\"videoIds\":[],\"handles\":[],\"channelIds\":[],\"searchResults\":false,\"youtubeResults\":false,\"youtubeHome\":false}"), "focusfense://module-hot-reload-rollback.js", 1);
			if (!javascriptResponse3.Success)
			{
				throw new InvalidOperationException("Rolled-back module failed to apply: " + javascriptResponse3.Message);
			}
			string text3 = await WaitForModulePageStateAsync(browser, "1.0.0", TimeSpan.FromSeconds(8.0));
			report("page-module-rollback " + rollbackStatus + " pageState=" + (text3 ?? "missing"));
			if (text3 == null || !text3.Contains(originalManifestJson["sha256"]?.GetValue<string>() ?? "", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("The CEF page did not recover to the previous module hash.");
			}
		}
		finally
		{
			await File.WriteAllBytesAsync(scriptPath, originalScript);
			await File.WriteAllBytesAsync(manifestPath, originalManifest);
		}
	}

	private static async Task<string?> WaitForModulePageStateAsync(ChromiumWebBrowser browser, string version, TimeSpan timeout)
	{
		DateTime deadline = DateTime.UtcNow + timeout;
		while (DateTime.UtcNow < deadline)
		{
			if (browser.IsDisposed || !browser.IsBrowserInitialized)
			{
				return null;
			}
			if (!browser.CanExecuteJavascriptInMainFrame)
			{
				await Task.Delay(150);
				continue;
			}
			try
			{
				JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fFocusFenseResultFilter || null)");
				if (javascriptResponse.Success && javascriptResponse.Result is string text && text.Contains("\"moduleVersion\":\"" + version + "\"", StringComparison.Ordinal))
				{
					return text;
				}
			}
			catch (Exception ex) when (ex is InvalidOperationException || ex.Message.Contains("V8Context", StringComparison.Ordinal))
			{
			}
			await Task.Delay(150);
		}
		return null;
	}

	private bool DispatchAddressEnterForQa()
	{
		bool keyEventSeen = false;
		KeyEventHandler value = delegate(object? _, KeyEventArgs e)
		{
			keyEventSeen |= e.KeyCode == Keys.Return;
		};
		_address.KeyDown += value;
		SendWindowMessage(_address.Handle, 256u, 13, 1);
		SendWindowMessage(_address.Handle, 257u, 13, unchecked((nint)3223060481u));
		_address.KeyDown -= value;
		return keyEventSeen;
	}

	private IRequestContext CreateRequestContext()
	{
		IRequestContext privateRequestContext = _privateRequestContext;
		return privateRequestContext ?? Cef.GetGlobalRequestContext();
	}

	private ChromiumWebBrowser CreateBrowser(Action? openAppearance = null)
	{
		ChromiumWebBrowser browser = new ChromiumWebBrowser("about:blank", CreateRequestContext())
		{
			Dock = DockStyle.Fill,
			UseParentFormMessageInterceptor = !Program.DisableParentFormMessageInterceptorForQa
		};
		browser.RequestHandler = new FocusFenseNavigationHandler(_rules, ReportBlocked, openAppearance, delegate(string url, bool openInBackground)
		{
			RouteInAppTab(browser, url, openInBackground);
		}, delegate(string url, bool userGesture, WindowOpenDisposition disposition)
		{
			ObserveQaTabIntent("open-url-from-tab", url, userGesture, disposition);
		}, (Uri uri) => _rules.CreateEarlySearchPolicy(uri, _appearance.EnableSearchResultScanning, _appearance.EnableYoutubeFeedScanning, _appearance.HideYoutubeResultsWhenBudgetExceeded), _appSpec);
		SitePermissionHandler sitePermissionHandler = new SitePermissionHandler(this, _dataRoot, _privateBrowsing);
		_sitePermissionHandlers[browser] = sitePermissionHandler;
		browser.PermissionHandler = sitePermissionHandler;
		browser.LifeSpanHandler = new BrowserPopupHandler(delegate(string url, bool openInBackground)
		{
			RouteInAppTab(browser, url, openInBackground);
		}, delegate(string url, bool userGesture, WindowOpenDisposition disposition, string targetFrameName)
		{
			ObserveQaTabIntent("before-popup", url, userGesture, disposition, targetFrameName);
		}, OnCefBrowserBeforeClose, _appSpec, ReportBlocked);
		LinkContextMenuHandler linkContextMenuHandler = new LinkContextMenuHandler(delegate(string url, LinkOpenMode mode)
		{
			RouteContextMenuLink(browser, url, mode);
		}, _qaLinkContextMenuSmoke ? ((Action<string, string, string>)delegate(string url, string tabLabel, string windowLabel)
		{
			_qaContextMenuObserved?.TrySetResult((url, tabLabel, windowLabel));
		}) : null, _qaLinkContextMenuSmoke, delegate(string? pageOrLinkUrl, string? selectedText)
		{
			if (!base.IsDisposed && base.IsHandleCreated)
			{
				try
				{
					BeginInvoke(delegate
					{
						if (!base.IsDisposed)
						{
							ShowWildcardBlockDialog(pageOrLinkUrl, selectedText);
						}
					});
				}
				catch (InvalidOperationException)
				{
				}
			}
		}, _appSpec != null);
		browser.MenuHandler = linkContextMenuHandler;
		if (_qaLinkContextMenuSmoke)
		{
			_qaLinkContextMenuHandler = linkContextMenuHandler;
		}
		BrowserDownloadHandler browserDownloadHandler = new BrowserDownloadHandler(_downloadDirectory, SetRuleStatus);
		browserDownloadHandler.DownloadStarted += delegate(string path)
		{
			_qaDownloadCompletions.TryAdd(Path.GetFullPath(path), new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
		};
		browserDownloadHandler.DownloadFinished += delegate(string path, bool success)
		{
			if (_qaDownloadCompletions.TryGetValue(Path.GetFullPath(path), out TaskCompletionSource<bool> value))
			{
				value.TrySetResult(success);
			}
		};
		browser.DownloadHandler = browserDownloadHandler;
		browser.DialogHandler = new AgentUploadDialogHandler(() => _browserTabs.FirstOrDefault((BrowserTab t) => t.Browser == browser));
		return browser;
	}

	private sealed class AgentUploadDialogHandler : IDialogHandler
	{
		private readonly Func<BrowserTab?> _resolveTab;

		public AgentUploadDialogHandler(Func<BrowserTab?> resolveTab)
		{
			_resolveTab = resolveTab;
		}

		public bool OnFileDialog(IWebBrowser chromiumWebBrowser, IBrowser browser, CefFileDialogMode mode, string title, string defaultFilePath, IReadOnlyCollection<string> acceptFilters, IReadOnlyCollection<string> acceptExtensions, IReadOnlyCollection<string> acceptDescriptions, IFileDialogCallback callback)
		{
			BrowserTab? tab = _resolveTab();
			string? pending = tab?.PendingAgentUploadFile;
			if (tab != null && !string.IsNullOrWhiteSpace(pending) && File.Exists(pending))
			{
				tab.PendingAgentUploadFile = null;
				callback.Continue(new List<string> { pending });
				return true;
			}
			return false;
		}
	}

	private void ObserveQaTabIntent(string source, string targetUrl, bool userGesture, WindowOpenDisposition disposition, string? targetFrameName = null)
	{
		if (_qaPopupAttemptObserved != null && Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri result) && result.Host.Equals("jusomoa.net", StringComparison.OrdinalIgnoreCase))
		{
			bool item = targetFrameName?.StartsWith("__3f_background_tab_", StringComparison.Ordinal) ?? false;
			_qaPopupAttemptObserved.TrySetResult((userGesture, disposition, item));
			Program.QaLog($"tab-open callback source={source} expectedTarget=true userGesture={userGesture} disposition={disposition}");
		}
	}

	private void RouteInAppTab(ChromiumWebBrowser sourceBrowser, string url, bool openInBackground)
	{
		ChromiumWebBrowser sourceBrowser2 = sourceBrowser;
		string url2 = url;
		try
		{
			BeginInvoke(delegate
			{
				if (!base.IsDisposed)
				{
					BrowserTab browserTab = _browserTabs.FirstOrDefault((BrowserTab tab) => tab.Browser == sourceBrowser2);
					if (browserTab != null)
					{
						AddTab(url2, !openInBackground && !browserTab.AgentOwned, browserTab.AgentOwned);
						Program.QaLog($"external link routed to 3F tab background={openInBackground} agentOwned={browserTab.AgentOwned}");
					}
				}
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private void RouteContextMenuLink(ChromiumWebBrowser sourceBrowser, string url, LinkOpenMode mode)
	{
		string url2 = url;
		ChromiumWebBrowser sourceBrowser2 = sourceBrowser;
		try
		{
			BeginInvoke(delegate
			{
				if (!base.IsDisposed && Uri.TryCreate(url2, UriKind.Absolute, out Uri result) && (!(result.Scheme != Uri.UriSchemeHttp) || !(result.Scheme != Uri.UriSchemeHttps)))
				{
					BrowserTab browserTab = _browserTabs.FirstOrDefault((BrowserTab tab) => tab.Browser == sourceBrowser2);
					if (browserTab != null && !browserTab.AgentOwned)
					{
						if (mode == LinkOpenMode.NewTab)
						{
							AddTab(result.AbsoluteUri);
						}
						else
						{
							OpenLinkInNewWindow(result.AbsoluteUri);
						}
					}
				}
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private void ShowSitePermissions()
	{
		if (_privateBrowsing || _sitePermissionStore == null)
		{
			return;
		}
		using SitePermissionsDialog sitePermissionsDialog = new SitePermissionsDialog(_sitePermissionStore);
		sitePermissionsDialog.ShowDialog(this);
	}

	private async Task LoadExtensionsThenNavigate(BrowserTab tab, string initialUrl)
	{
		ChromiumWebBrowser browser = tab.Browser;
		if (browser == null)
		{
			return;
		}
		try
		{
			await LoadExtensionsThenNavigateCoreAsync(tab, browser, initialUrl);
		}
		catch (InvalidOperationException ex) when (IsBrowserTabClosing(tab, browser))
		{
			Program.QaLog("initial navigation stopped after tab teardown type=" + ex.GetType().Name);
		}
		catch (TaskCanceledException ex2) when (IsBrowserTabClosing(tab, browser))
		{
			Program.QaLog("initial navigation canceled after tab teardown type=" + ex2.GetType().Name);
		}
	}

	private async Task LoadExtensionsThenNavigateCoreAsync(BrowserTab tab, ChromiumWebBrowser browser, string initialUrl)
	{
		if (tab.FocusFensePolicyControl)
		{
			if (!FocusFenseDnrController.IsControlUrl(initialUrl))
			{
				SetRuleStatus("FocusFense DNR control origin mismatch");
			}
			else if (!tab.FocusFensePolicyNavigationStarted)
			{
				tab.FocusFensePolicyNavigationStarted = true;
				tab.PendingNavigation = "chrome-extension://jihaffpcabhjidbhehagcnmmebhmokkp/control.html";
				browser.Load("chrome-extension://jihaffpcabhjidbhehagcnmmebhmokkp/control.html");
			}
			return;
		}
		if (!tab.GooglePrepaintGuardInstalled)
		{
			try
			{
				DevToolsClient devTools = browser.GetDevToolsClient();
				await devTools.Page.EnableAsync().ConfigureAwait(continueOnCapturedContext: true);
				await devTools.Page.AddScriptToEvaluateOnNewDocumentAsync("(() => {\r\n  let url;\r\n  try { url = new URL(location.href); } catch (_) { return; }\r\n  const host = url.hostname.toLowerCase().replace(/^www\\./, '').replace(/\\.$/, '');\r\n  const google = host === 'google.com' || /^google\\.(?:[a-z]{2}|co\\.[a-z]{2}|com\\.[a-z]{2})$/.test(host);\r\n  if (!google || url.pathname.toLowerCase() !== '/search' || !url.searchParams.has('q')) return;\r\n  if (window.__3fGoogleSerpPrepaintGuard) return;\r\n  const state = window.__3fGoogleSerpPrepaintGuard = { gated: false, released: false, blockedQuery: false, installedAt: performance.now(), releasedAt: 0, filterScanCount: 0, hiddenCount: 0 };\r\n  const style = document.createElement('style');\r\n  style.setAttribute('data-3f-google-serp-prepaint', '1');\r\n  style.textContent = '#main,#search,#rso,#islmp,#islrg{visibility:hidden!important}';\r\n  let observer = null;\r\n  const install = () => {\r\n    if (!document.documentElement) return false;\r\n    document.documentElement.appendChild(style);\r\n    document.documentElement.setAttribute('data-3f-google-serp-pending', '1');\r\n    state.gated = true;\r\n    if (observer) { observer.disconnect(); observer = null; }\r\n    return true;\r\n  };\r\n  if (!install()) {\r\n    observer = new MutationObserver(() => install());\r\n    observer.observe(document, { childList: true, subtree: true });\r\n  }\r\n  window.__3fGoogleSerpPrepaintRelease = (requireFilter) => {\r\n    if (!state.gated || state.released) return true;\r\n    const filter = window.__3fFocusFenseResultFilter;\r\n    if (requireFilter && (!filter || !['search','google-images'].includes(filter.page) || filter.scanCount < 1)) return false;\r\n    if (requireFilter && filter?.page === 'google-images' && filter.queryBlocked === true) {\r\n      state.blockedQuery = true;\r\n      state.filterScanCount = filter.scanCount;\r\n      state.hiddenCount = filter.hidden || 0;\r\n      return false;\r\n    }\r\n    state.blockedQuery = false;\r\n    state.filterScanCount = filter?.scanCount || 0;\r\n    state.hiddenCount = filter?.hidden || 0;\r\n    state.releasedAt = performance.now();\r\n    state.released = true;\r\n    if (observer) observer.disconnect();\r\n    style.remove();\r\n    document.documentElement?.removeAttribute('data-3f-google-serp-pending');\r\n    return true;\r\n  };\r\n  install();\r\n})();").ConfigureAwait(continueOnCapturedContext: true);
				tab.GooglePrepaintGuardInstalled = true;
				Program.QaLog("Google SERP document-start guard registered tab=" + tab.Id);
			}
			catch (Exception ex)
			{
				Program.QaLog("Google SERP document-start guard registration failed type=" + ex.GetType().Name);
				SetRuleStatus("Google result prepaint guard unavailable");
			}
		}
		if (browser.IsDisposed || !browser.IsBrowserInitialized)
		{
			return;
		}
		tab.InitialNavigationReady = true;
		await _rules.InitialRefreshTask.ConfigureAwait(continueOnCapturedContext: true);
		if (browser.IsDisposed || !browser.IsBrowserInitialized)
		{
			return;
		}
		string target = tab.PendingNavigation ?? initialUrl;
		if (!_rules.HasSnapshot)
		{
			tab.PendingNavigation = target;
			SetRuleStatus(_rules.Status);
			Program.QaLog("initial navigation held until FocusFense snapshot is available host=" + (Uri.TryCreate(target, UriKind.Absolute, out Uri result) ? result.IdnHost : "invalid"));
			return;
		}
		long navigationVersion = tab.NavigationVersion;
		await ApplyDnrBeforeNavigationAsync().ConfigureAwait(continueOnCapturedContext: true);
		if (browser.IsDisposed || tab.NavigationVersion != navigationVersion)
		{
			ResumePendingInitialNavigationAsync(tab, browser, tab.PendingNavigation ?? target);
			return;
		}
		tab.PendingNavigation = null;
		try
		{
			Uri result2;
			Uri uri = ((Uri.TryCreate(target, UriKind.Absolute, out result2) && GoogleSerpPrepaintGuard.IsGoogleSearchResults(result2)) ? result2 : new Uri("https://www.google.com/search?q=3f-policy-bootstrap"));
			await GoogleSearchEarlyInstaller.PrepareAsync(browser, _rules.CreateEarlySearchPolicy(uri, _appearance.EnableSearchResultScanning, _appearance.EnableYoutubeFeedScanning, _appearance.HideYoutubeResultsWhenBudgetExceeded)).WaitAsync(TimeSpan.FromMilliseconds(1500.0)).ConfigureAwait(continueOnCapturedContext: true);
		}
		catch (Exception ex2)
		{
			Program.QaLog("Google early policy prewarm failed; load-end guard retained type=" + ex2.GetType().Name);
		}
		Program.QaLog("initial navigation released after FocusFense snapshot revision=" + _rules.RulesRevision + " host=" + (Uri.TryCreate(target, UriKind.Absolute, out Uri result3) ? result3.IdnHost : "invalid"));
		browser.Load(target);
	}

	private bool IsBrowserTabClosing(BrowserTab tab, ChromiumWebBrowser browser)
	{
		if (base.IsDisposed || tab.Surface.IsDisposed || browser.IsDisposed || !browser.IsHandleCreated || !_browserTabs.Contains(tab))
		{
			return true;
		}
		try
		{
			return !(browser.GetBrowser()?.IsValid ?? false);
		}
		catch (InvalidOperationException)
		{
			return true;
		}
	}

	private async Task ApplyGoogleSearchFilterAndRevealAsync(ChromiumWebBrowser browser, string? filterScript, string navigationUrl)
	{
		ChromiumWebBrowser browser2 = browser;
		if (browser2.IsDisposed || !browser2.IsBrowserInitialized || !IsCurrentGoogleResultsPage())
		{
			return;
		}
		bool requireFilter = filterScript != null;
		try
		{
			if (filterScript != null)
			{
				JavascriptResponse javascriptResponse = await browser2.EvaluateScriptAsync(filterScript, "focusfense://3f-google-prepaint-filter.js", 1).ConfigureAwait(continueOnCapturedContext: true);
				if (!javascriptResponse.Success)
				{
					Program.QaLog("Google SERP kept hidden: FocusFense filter apply failed message=" + (javascriptResponse.Message ?? "unknown"));
					SetRuleStatus("Google results remain hidden · FocusFense filter did not confirm");
					return;
				}
			}
			if (browser2.IsDisposed || !IsCurrentGoogleResultsPage())
			{
				return;
			}
			browser2.ExecuteScriptAsync(GoogleSerpPrepaintGuard.ReleaseScript(requireFilter), "focusfense://3f-google-prepaint-release.js", 1);
			await Task.Delay(40).ConfigureAwait(continueOnCapturedContext: true);
			if (!browser2.IsDisposed && IsCurrentGoogleResultsPage())
			{
				JavascriptResponse javascriptResponse2 = await browser2.EvaluateScriptAsync("JSON.stringify(window.__3fGoogleSerpPrepaintGuard || null)").ConfigureAwait(continueOnCapturedContext: true);
				if (requireFilter && javascriptResponse2.Success && javascriptResponse2.Result is string text && text.Contains("\"gated\":true", StringComparison.Ordinal) && text.Contains("\"released\":false", StringComparison.Ordinal) && text.Contains("\"blockedQuery\":true", StringComparison.Ordinal))
				{
					Program.QaLog("Google Images gate remains closed for a FocusFense-blocked query state=" + text);
					SetRuleStatus("Google Images blocked · FocusFense search rule");
				}
				else if (!javascriptResponse2.Success || !(javascriptResponse2.Result is string text2) || !text2.Contains("\"gated\":true", StringComparison.Ordinal) || !text2.Contains("\"released\":true", StringComparison.Ordinal) || (requireFilter && !text2.Contains("\"filterScanCount\":", StringComparison.Ordinal)))
				{
					Program.QaLog($"Google SERP kept hidden: prepaint release unconfirmed url={navigationUrl} state={javascriptResponse2.Result ?? "missing"}");
					SetRuleStatus("Google results remain hidden · reveal was not confirmed");
				}
				else
				{
					Program.QaLog("Google SERP prepaint gate released url=" + navigationUrl + " state=" + text2);
				}
			}
		}
		catch (Exception ex)
		{
			Program.QaLog("Google SERP kept hidden: prepaint pipeline error type=" + ex.GetType().Name);
			SetRuleStatus("Google results remain hidden · " + ex.GetType().Name);
		}
		bool IsCurrentGoogleResultsPage()
		{
			if (Uri.TryCreate(browser2.GetBrowser()?.MainFrame?.Url, UriKind.Absolute, out Uri result))
			{
				return GoogleSerpPrepaintGuard.IsGoogleSearchResults(result);
			}
			return false;
		}
	}

	private string? ReadBackgroundDataUri()
	{
		string backgroundImagePath = _appearance.BackgroundImagePath;
		if (string.IsNullOrWhiteSpace(backgroundImagePath) || !File.Exists(backgroundImagePath))
		{
			return null;
		}
		try
		{
			using Image image = Image.FromFile(backgroundImagePath);
			double num = Math.Min(1.0, Math.Min(1920.0 / (double)image.Width, 1200.0 / (double)image.Height));
			int width = Math.Max(1, (int)((double)image.Width * num));
			int height = Math.Max(1, (int)((double)image.Height * num));
			using Bitmap bitmap = new Bitmap(width, height);
			using (Graphics graphics = Graphics.FromImage(bitmap))
			{
				graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
				graphics.DrawImage(image, 0, 0, width, height);
			}
			using MemoryStream memoryStream = new MemoryStream();
			bitmap.Save(memoryStream, ImageFormat.Jpeg);
			string text = Convert.ToBase64String(memoryStream.ToArray());
			return (text.Length <= 7000000) ? ("data:image/jpeg;base64," + text) : null;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is OutOfMemoryException) ? 1 : 0) != 0)
		{
			return null;
		}
	}

	private void AddressKeyDown(object? sender, KeyEventArgs e)
	{
		if (e.KeyCode != Keys.Return)
		{
			return;
		}
		e.SuppressKeyPress = true;
		string text = _address.Text.Trim();
		if (text.Length == 0)
		{
			return;
		}
		string text2 = AddressBarNavigationRequest.Resolve(text, _appearance.SearchProvider);
		if (text2 != null)
		{
			_address.Clear();
			BrowserTab active = _active;
			if (active != null && active.Browser != null)
			{
				NavigateTab(active, text2);
			}
			else
			{
				AddTab(text2);
			}
		}
	}

	private void NavigateTab(BrowserTab tab, string target)
	{
		ChromiumWebBrowser browser = tab.Browser;
		if (browser == null || browser.IsDisposed)
		{
			AddTab(target);
			return;
		}
		Program.QaLog($"NavigateTab requested agentOwned={tab.AgentOwned} initialized={browser.IsBrowserInitialized} host={(Uri.TryCreate(target, UriKind.Absolute, out Uri result) ? result.IdnHost : "invalid")}");
		tab.NavigationVersion++;
		tab.PendingNavigation = target;
		string text = BrowserSessionStore.NormalizeUrl(target);
		if (text != null)
		{
			NavigationPolicyDecision navigationPolicyDecision = (_rules.HasSnapshot ? FocusFenseNavigationPolicy.DecideNavigation(text, _rules) : null);
			if ((object)navigationPolicyDecision == null || navigationPolicyDecision.Action == NavigationPolicyAction.Allow)
			{
				tab.LastSafeUrl = text;
			}
			else if (navigationPolicyDecision.Action == NavigationPolicyAction.Rewrite)
			{
				tab.LastSafeUrl = navigationPolicyDecision.Replacement?.AbsoluteUri;
			}
		}
		tab.StartPage = false;
		tab.Title = "Loading…";
		RefreshTabLabel(tab);
		if (browser.IsBrowserInitialized && tab.InitialNavigationReady)
		{
			ResumePendingInitialNavigationAsync(tab, browser, target);
		}
		if (!tab.AgentOwned)
		{
			MarkSessionDirty();
		}
	}

	private void RestoreSessionOrOpen(string? initialUrl, BrowserSessionStore.Snapshot? restoredSession = null)
	{
		if (!_sessionPersistenceEnabled)
		{
			AddTab(initialUrl);
			return;
		}
		BrowserSessionStore.Snapshot snapshot = restoredSession;
		if (_ownsSharedServices && (object)snapshot == null)
		{
			BrowserWindowSessionStore.Snapshot manifest = BrowserWindowSessionStore.Load(_dataRoot);
			if ((object)manifest != null)
			{
				IReadOnlyList<BrowserWindowSessionStore.Window> windows = manifest.Windows;
				if (windows != null && windows.Count > 0)
				{
					BrowserWindowSessionStore.Window active = manifest.Windows.FirstOrDefault((BrowserWindowSessionStore.Window item) => item.Id == manifest.ActiveWindowId) ?? manifest.Windows[0];
					_windowSessionId = active.Id;
					snapshot = active.Session;
					foreach (BrowserWindowSessionStore.Window item3 in manifest.Windows.Where((BrowserWindowSessionStore.Window item) => item.Id != active.Id))
					{
						string dataRoot = _dataRoot;
						BrowserAppearance appearance = _appearance;
						FocusFenseRuleAdapter rules = _rules;
						BrowserDesignTokens theme = _theme;
						bool backgroundQaMode = _backgroundQaMode;
						bool sessionPersistenceEnabled = _sessionPersistenceEnabled;
						bool dailyYoutubeBudgetQa = _dailyYoutubeBudgetQa;
						MainForm item2 = new MainForm(dataRoot, appearance, rules, theme, enableOnlyChatBridgeForQa: false, null, backgroundQaMode, this, sessionPersistenceEnabled, dailyYoutubeBudgetQa, item3.Id, item3.Session, youtubeAccountSyncSmoke: false, _qaAllowNewWindowCreation);
						_restoredWindowsToShow.Add(item2);
					}
					Program.QaLog($"restored browser window manifest windows={manifest.Windows.Count} active={active.Id}");
					goto IL_01f0;
				}
			}
			if (!BrowserWindowSessionStore.HasManifest(_dataRoot))
			{
				snapshot = BrowserSessionStore.Load(_dataRoot);
			}
		}
		goto IL_01f0;
		IL_01f0:
		if ((object)snapshot == null)
		{
			AddTab(initialUrl);
			return;
		}
		foreach (string tab in snapshot.Tabs)
		{
			AddTab(tab, activate: false);
			if (_browserTabs.Count > 0)
			{
				_browserTabs[_browserTabs.Count - 1].RestoredAutoplayBlocked = true;
			}
		}
		if (!string.IsNullOrWhiteSpace(initialUrl))
		{
			AddTab(initialUrl);
		}
		else
		{
			ActivateTab(_browserTabs[Math.Clamp(snapshot.ActiveIndex, 0, _browserTabs.Count - 1)]);
		}
		Program.QaLog($"restored user tab session count={snapshot.Tabs.Count} activeIndex={snapshot.ActiveIndex} launchUrlAdded={!string.IsNullOrWhiteSpace(initialUrl)}");
	}

	private void MarkSessionDirty()
	{
		if (_sessionPersistenceEnabled && !base.IsDisposed && base.IsHandleCreated)
		{
			_sessionSaveTimer.Stop();
			_sessionSaveTimer.Start();
		}
	}

	private void SaveSessionSnapshot()
	{
		_sessionSaveTimer.Stop();
		if (!_sessionPersistenceEnabled || base.IsDisposed)
		{
			return;
		}
		BrowserTab[] array = _browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ToArray();
		if (array.Length != 0 && array.Length <= 100)
		{
			string[] urls = array.Select(GetRestorableUrl).ToArray();
			int num = Array.FindIndex(array, (BrowserTab tab) => tab == _active);
			if (num < 0)
			{
				num = 0;
			}
			if (!BrowserWindowSessionStore.SaveWindow(_dataRoot, _windowSessionId, urls, num, makeActive: false))
			{
				Program.QaLog($"user window session snapshot rejected window={_windowSessionId} tabCount={array.Length}");
			}
		}
	}

	private string? GetRestorableUrl(BrowserTab tab)
	{
		string[] array = new string[3]
		{
			tab.PendingNavigation,
			tab.Browser?.Address,
			tab.LastSafeUrl
		};
		for (int i = 0; i < array.Length; i++)
		{
			string text = BrowserSessionStore.NormalizeUrl(array[i]);
			if (text != null)
			{
				if (!_rules.HasSnapshot)
				{
					return text;
				}
				NavigationPolicyDecision navigationPolicyDecision = FocusFenseNavigationPolicy.DecideNavigation(text, _rules);
				if (navigationPolicyDecision.Action == NavigationPolicyAction.Allow)
				{
					return text;
				}
				if (navigationPolicyDecision.Action == NavigationPolicyAction.Rewrite)
				{
					return navigationPolicyDecision.Replacement?.AbsoluteUri;
				}
			}
		}
		return null;
	}

	private void RemoveSessionWindow()
	{
		if (_sessionPersistenceEnabled && !BrowserWindowSessionStore.RemoveWindow(_dataRoot, _windowSessionId))
		{
			Program.QaLog("user window session removal failed window=" + _windowSessionId);
		}
	}

	private void CloseWindowIndividually()
	{
		_closingWindowIndividually = true;
		if (!_privateBrowsing)
		{
			RemoveSessionWindow();
		}
		Close();
	}

	private void SaveAllOpenWindowSessions()
	{
		MainForm mainForm = _sharedWindowOwner ?? this;
		foreach (MainForm item in from item in new MainForm[1] { mainForm }.Concat(mainForm._childWindows)
			where !item._privateBrowsing && !item.IsDisposed && !item._hiddenCoordinator
			select item)
		{
			item.SaveSessionSnapshot();
		}
		string text = new MainForm[1] { mainForm }.Concat(mainForm._childWindows).FirstOrDefault((MainForm item) => !item._privateBrowsing && !item.IsDisposed && item.Visible && item.ContainsFocus)?._windowSessionId;
		if (text == null)
		{
			text = BrowserWindowSessionStore.Load(_dataRoot)?.ActiveWindowId ?? mainForm._windowSessionId;
		}
		BrowserWindowSessionStore.SetActiveWindow(_dataRoot, text);
	}

	private void RequestApplicationExit()
	{
		MainForm mainForm = _sharedWindowOwner ?? this;
		mainForm.SaveAllOpenWindowSessions();
		mainForm._applicationShutdownRequested = true;
		MainForm[] array = mainForm._childWindows.ToArray();
		foreach (MainForm obj in array)
		{
			obj._applicationShutdownRequested = true;
			obj.Close();
		}
		mainForm.Close();
	}

	internal bool VerifyRestoredSessionForQa(BrowserSessionStore.Snapshot expected, out string result)
	{
		BrowserTab[] array = _browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ToArray();
		string[] actual2 = array.Select((BrowserTab tab) => BrowserSessionStore.NormalizeUrl(tab.PendingNavigation) ?? BrowserSessionStore.NormalizeUrl(tab.Browser?.Address)).ToArray();
		int num = Array.FindIndex(array, (BrowserTab tab) => tab == _active);
		bool result2 = array.Length == expected.Tabs.Count && activeUrlsMatch(actual2, expected.Tabs) && num == expected.ActiveIndex;
		result = $"tabCount={array.Length}/{expected.Tabs.Count} activeIndex={num}/{expected.ActiveIndex} urlOrderMatch={activeUrlsMatch(actual2, expected.Tabs)}";
		return result2;
		static bool activeUrlsMatch(IReadOnlyList<string?> actual, IReadOnlyList<string?> wanted)
		{
			if (actual.Count == wanted.Count)
			{
				return actual.Zip(wanted).All<(string, string)>(((string First, string Second) pair) => string.Equals(pair.First, pair.Second, StringComparison.Ordinal));
			}
			return false;
		}
	}

	internal bool VerifyRestoredWindowSetForQa(BrowserWindowSessionStore.Snapshot expected, out string result)
	{
		MainForm[] array = new MainForm[1] { this }.Concat(_childWindows).ToArray();
		Dictionary<string, BrowserSessionStore.Snapshot> expectedById = expected.Windows.ToDictionary<BrowserWindowSessionStore.Window, string, BrowserSessionStore.Snapshot>((BrowserWindowSessionStore.Window item) => item.Id, (BrowserWindowSessionStore.Window item) => item.Session, StringComparer.Ordinal);
		bool flag = array.Length == expected.Windows.Count && array.All(delegate(MainForm window)
		{
			if (!expectedById.TryGetValue(window._windowSessionId, out var value))
			{
				return false;
			}
			BrowserTab[] array2 = window._browserTabs.Where((BrowserTab tab) => !tab.AgentOwned).ToArray();
			string[] array3 = array2.Select((BrowserTab tab) => BrowserSessionStore.NormalizeUrl(tab.PendingNavigation) ?? BrowserSessionStore.NormalizeUrl(tab.Browser?.Address)).ToArray();
			return array3.Length == value.Tabs.Count && array3.Zip(value.Tabs).All<(string, string)>(((string First, string Second) pair) => pair.First == pair.Second) && Math.Max(0, Array.FindIndex(array2, (BrowserTab tab) => tab == window._active)) == value.ActiveIndex;
		});
		string activeId = BrowserWindowSessionStore.Load(_dataRoot)?.ActiveWindowId;
		bool flag2 = activeId == expected.ActiveWindowId && (activeId == null || array.Any((MainForm window) => window._windowSessionId == activeId));
		result = $"windowCount={array.Length}/{expected.Windows.Count} activeWindowMatch={flag2} tabSetsMatch={flag}";
		return flag && flag2;
	}

	internal async Task<(bool Success, string Result)> WaitForRestoredWindowSetForQaAsync(BrowserWindowSessionStore.Snapshot expected)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(10.0);
		MainForm[] windows = new MainForm[1] { this }.Concat(_childWindows).ToArray();
		while (DateTime.UtcNow < deadline && windows.Any((MainForm window) => !((window._active?.Browser)?.IsBrowserInitialized ?? false)))
		{
			await Task.Delay(50);
		}
		string result;
		bool num = VerifyRestoredWindowSetForQa(expected, out result);
		bool flag = windows.All(delegate(MainForm window)
		{
			BrowserTab? active = window._active;
			return active != null && (active.Browser?.IsBrowserInitialized).GetValueOrDefault();
		});
		return (Success: num && flag, Result: result + $" activeWindowTabsInitialized={flag}");
	}

	private void ShowMainMenu(Control anchor)
	{
		ContextMenuStrip obj = new ContextMenuStrip
		{
			ShowImageMargin = false,
			Font = new Font(_theme.FontFamily, _theme.FontSize),
			BackColor = _appearance.NightMode ? Color.White : _theme.Surface,
			ForeColor = _appearance.NightMode ? Color.FromArgb(24, 24, 27) : _theme.Text,
			Padding = new Padding(5, 7, 5, 7),
			Items = { 
			{
				"New Tab\tCtrl+T",
				(Image?)null,
				(EventHandler?)delegate
				{
					AddTab();
				}
			} }
		};
		ToolStripMenuItem toolStripMenuItem = new ToolStripMenuItem("New Window")
		{
			ShortcutKeyDisplayString = "Ctrl+N"
		};
		toolStripMenuItem.Click += delegate
		{
			OpenNewBrowserWindow();
		};
		obj.Items.Add(toolStripMenuItem);
		ToolStripMenuItem toolStripMenuItem2 = new ToolStripMenuItem("New Private Window (FocusFense protection unavailable)")
		{
			ShortcutKeyDisplayString = "Ctrl+Shift+N",
			Enabled = false,
			ToolTipText = "Private windows will be enabled after FocusFense WebSocket rules can be installed in their isolated CEF context."
		};
		toolStripMenuItem2.Click += delegate
		{
			OpenPrivateBrowserWindow();
		};
		obj.Items.Add(toolStripMenuItem2);
		obj.Items.Add(new ToolStripSeparator());
		obj.Items.Add("History", null, delegate
		{
			ShowHistory();
		});
		obj.Items.Add("FocusFense viewing time…", null, async delegate
		{
			await ShowFocusFenseUsageAsync();
		});
		obj.Items.Add("와일드카드 차단하기…", null, delegate
		{
			ShowWildcardBlockDialog();
		});
		obj.Items.Add("3F 앱으로 설치 (전용 창)…", null, delegate
		{
			InstallCurrentPageAsWebApp();
		});
		obj.Items.Add("Bookmarks", null, delegate
		{
			ShowBookmarks();
		});
		obj.Items.Add("Downloads", null, delegate
		{
			using DownloadsDialog downloadsDialog = new DownloadsDialog(_downloadDirectory);
			downloadsDialog.ShowDialog(this);
		});
		obj.Items.Add("Extensions and Themes\tCtrl+Shift+A", null, delegate
		{
			ShowExtensions();
		});
		obj.Items.Add("Site permissions…", null, delegate
		{
			ShowSitePermissions();
		});
		obj.Items.Add(new ToolStripSeparator());
		obj.Items.Add("Find in Page…\tCtrl+F", null, delegate
		{
			FindInPage();
		});
		ToolStripMenuItem value = new ToolStripMenuItem("Zoom")
		{
			DropDownItems = 
			{
				{
					"−",
					(Image?)null,
					(EventHandler?)delegate
					{
						ChangeZoom(-0.1);
					}
				},
				{
					"100%",
					(Image?)null,
					(EventHandler?)delegate
					{
						(_active?.Browser)?.GetBrowser().GetHost().SetZoomLevel(0.0);
					}
				},
				{
					"+",
					(Image?)null,
					(EventHandler?)delegate
					{
						ChangeZoom(0.1);
					}
				}
			}
		};
		obj.Items.Add(value);
		obj.Items.Add(new ToolStripSeparator());
		obj.Items.Add("Settings", null, delegate
		{
			OpenAppearance();
		});
		obj.Items.Add("기본 브라우저로 설정…", null, delegate
		{
			(bool, string) tuple = DefaultBrowserSettingsLauncher.Open();
			MessageBox.Show(this, tuple.Item2, "3F Browser", MessageBoxButtons.OK, tuple.Item1 ? MessageBoxIcon.Asterisk : MessageBoxIcon.Exclamation);
		});
		obj.Items.Add("Toggle Bookmarks Bar", null, delegate
		{
			_showBookmarks = !_showBookmarks;
			_layout.RowStyles[2].Height = (_showBookmarks ? 35 : 0);
			_bookmarks.Visible = _showBookmarks;
		});
		obj.Items.Add(File.Exists(Path.Combine(_dataRoot, "Integrations", "OnlyChat.token")) ? "Disable Only Chat browser access" : "Enable Only Chat browser access", null, delegate
		{
			OpenOnlyChat();
		});
		obj.Items.Add(new ToolStripSeparator());
		obj.Items.Add("Exit\tCtrl+Shift+Q", null, delegate
		{
			RequestApplicationExit();
		});
		BrowserDesignTokens.ApplyMenuTheme(obj, _appearance.NightMode);
		obj.Show(anchor, new Point(anchor.Width, anchor.Height));
	}

	private async Task ShowFocusFenseUsageAsync()
	{
		if (!_backgroundQaMode)
		{
			await Task.WhenAll<bool>(_youtubeBudgetSync.TrySyncAsync(_rules.LocalApiPort, DateTimeOffset.UtcNow), _webtoonBudgetSync.TrySyncAsync(_rules.LocalApiPort, DateTimeOffset.UtcNow));
		}
		DateTimeOffset utcNow = DateTimeOffset.UtcNow;
		string lastSyncStatus = _youtubeBudgetSync.LastSyncStatus;
		string lastSyncStatus2 = _webtoonBudgetSync.LastSyncStatus;
		YoutubeBudgetSyncClient.BudgetSnapshot snapshot = _youtubeBudgetSync.GetSnapshot(utcNow);
		string text = $"오늘의 FF 공유 시청량\r\n\r\nYouTube: {Display(snapshot.TodayUsedMs, lastSyncStatus)}\r\n최근 1시간: {Format(snapshot.HourUsedMs)} / {(snapshot.HourlyEnabled ? ViewingTimeFormatter.FormatLimit((long)(snapshot.HourlyLimitMinutes * 60000.0)) : "제한 꺼짐")}\r\n한도 기준: {((snapshot.PolicySource == "focusfense-shared-policy") ? "FF 공유 설정" : "Firefox 기본값 (일 180분 · 시간당 10분) · FF 공유 정책 미수신")}\r\n동기화: {lastSyncStatus}\r\n\r\n웹툰: {Display(_webtoonBudgetSync.TodayUsageMs(utcNow), lastSyncStatus2)}\r\n동기화: {lastSyncStatus2}\r\n\r\n3F는 방문 URL·영상 제목을 보내지 않고, 지원 사이트에서 창이 앞에 있고 탭에 포커스가 있을 때의 시간 구간만 전송합니다.";
		MessageBox.Show(this, text, "FocusFense viewing time", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
		static string Display(long ms, string status)
		{
			if (status != null)
			{
				int length = status.Length;
				if (length <= 22)
				{
					if (length != 15)
					{
						if (length != 16)
						{
							if (length == 22 && status == "intervals-acknowledged")
							{
								goto IL_00d7;
							}
						}
						else if (status == "account-readback")
						{
							goto IL_00d7;
						}
					}
					else
					{
						char c = status[0];
						if (c != 'c')
						{
							if (c == 'p' && status == "policy-readback")
							{
								goto IL_00d7;
							}
						}
						else if (status == "cached-readback")
						{
							goto IL_00d7;
						}
					}
				}
				else if (length <= 36)
				{
					if (length != 29)
					{
						if (length == 36 && status == "shared-usage-readback-policy-default")
						{
							goto IL_00d7;
						}
					}
					else if (status == "shared-usage-readback-partial")
					{
						goto IL_00d7;
					}
				}
				else if (length != 37)
				{
					if (length == 44 && status == "shared-usage-readback-partial-policy-default")
					{
						goto IL_00d7;
					}
				}
				else if (status == "intervals-acknowledged-policy-default")
				{
					goto IL_00d7;
				}
			}
			bool flag = false;
			goto IL_00dd;
			IL_00d7:
			flag = true;
			goto IL_00dd;
			IL_00dd:
			if (!flag)
			{
				return $"마지막 저장값 {Format(ms)} ({status})";
			}
			return Format(ms);
		}
		static string Format(long ms)
		{
			return ViewingTimeFormatter.FormatUsage(ms);
		}
	}

	private void ShowExtensions()
	{
		using ExtensionManagerDialog extensionManagerDialog = new ExtensionManagerDialog(_dataRoot);
		extensionManagerDialog.ShowDialog(this);
	}

	private void ShowHistory()
	{
		using BrowserLibraryDialog browserLibraryDialog = new BrowserLibraryDialog(_library, history: true, _active?.Title, _active?.Browser?.Address, Navigate, (HistoryEntry entry) => !_rules.IsHistoryHidden(entry.Title, entry.Url));
		browserLibraryDialog.ShowDialog(this);
	}

	private void ShowWildcardBlockDialog(string? overrideUrl = null, string? initialPattern = null)
	{
		string? currentUrl = (!string.IsNullOrWhiteSpace(overrideUrl) && IsHttpPage(overrideUrl))
			? overrideUrl
			: _active?.Browser?.Address;
		using WildcardBlockDialog dialog = new WildcardBlockDialog(currentUrl, initialPattern, _rules.WildcardRules);
		if (dialog.ShowDialog(this) != DialogResult.OK || dialog.CreatedRules.Count == 0)
		{
			return;
		}
		if (dialog.ReplacedRule is WildcardBlockRule replacedRule)
		{
			SetRuleStatus($"FF 수정 예약됨: {replacedRule.Pattern} → {dialog.CreatedRules[0].Pattern} (3시간 뒤, FF 잠금 중이면 해제 후 적용)");
			return;
		}
		foreach (WildcardBlockRule rule in dialog.CreatedRules)
		{
			_rules.AddLocalWildcardRule(rule);
			if (rule.MatchUrl)
			{
				BlockOpenTabsMatchingWildcardRule(rule);
			}
		}
		_ = RefreshOpenPageFiltersAsync();
		_ = _rules.RefreshNowAsync();
		SetRuleStatus(dialog.CreatedRules.Count == 1
			? $"개인 계정에 와일드카드 차단 적용됨: {dialog.CreatedRules[0].Pattern} ({dialog.CreatedRules[0].ScopeLabel})"
			: $"개인 계정에 와일드카드 차단 {dialog.CreatedRules.Count}개 적용됨");
	}

	private void BlockOpenTabsMatchingWildcardRule(WildcardBlockRule rule)
	{
		string blockedHtml = BuildWildcardBlockedHtml(rule);
		string dataUrl = "data:text/html;charset=utf-8," + Uri.EscapeDataString(blockedHtml);
		foreach (BrowserTab tab in _browserTabs.ToArray())
		{
			ChromiumWebBrowser? browser = tab.Browser;
			if (browser == null || browser.IsDisposed || !browser.IsBrowserInitialized)
			{
				continue;
			}
			string? url = browser.Address;
			if (IsHttpPage(url) && rule.MatchesUrl(url))
			{
				tab.PendingNavigation = null;
				tab.LastSafeUrl = null;
				tab.Title = "FocusFense 차단됨";
				RefreshTabLabel(tab);
				browser.LoadUrl(dataUrl);
			}
		}
	}

	private static string BuildWildcardBlockedHtml(WildcardBlockRule rule)
	{
		string encodedPattern = System.Net.WebUtility.HtmlEncode(rule.Pattern);
		return "<!doctype html><html><head><meta charset='utf-8'><title>FocusFense 차단됨</title>"
			+ "<style>html,body{margin:0;height:100%;background:#181512;color:#f5efe6;font-family:'Segoe UI',sans-serif;display:flex;align-items:center;justify-content:center}"
			+ ".card{max-width:460px;padding:28px 32px;border-radius:14px;background:#241e19;border:1px solid #d4884e;box-shadow:0 12px 32px rgba(0,0,0,.45)}"
			+ "h1{margin:0 0 10px;font-size:20px;color:#d4884e}p{margin:0;line-height:1.6;color:#bfaea0;font-size:14px}</style></head>"
			+ $"<body><div class='card'><h1>FocusFense 와일드카드 차단됨</h1><p>개인 계정에 등록된 와일드카드 규칙(<strong>{encodedPattern}</strong>)에 의해 이 페이지가 차단되었습니다.</p></div></body></html>";
	}

	private void ShowBookmarks()
	{
		using BrowserLibraryDialog browserLibraryDialog = new BrowserLibraryDialog(_library, history: false, _active?.Title, _active?.Browser?.Address, Navigate);
		browserLibraryDialog.ShowDialog(this);
		RefreshBookmarksBar();
	}

	private void RefreshBookmarksBar()
	{
		if (_bookmarks.IsDisposed)
		{
			return;
		}
		_bookmarks.SuspendLayout();
		_bookmarks.Controls.Clear();
		(string, string)[] array = new(string, string)[5]
		{
			("▶ YouTube", "https://youtube.com"),
			("◈ ChatGPT", "https://chatgpt.com"),
			("✦ Gemini", "https://gemini.google.com"),
			("▣ Drive", "https://drive.google.com"),
			("▤ Docs", "https://docs.google.com")
		};
		for (int i = 0; i < array.Length; i++)
		{
			(string, string) tuple = array[i];
			_bookmarks.Controls.Add(Bookmark(tuple.Item1, tuple.Item2));
		}
		foreach (BookmarkEntry item in _library.LoadBookmarks())
		{
			_bookmarks.Controls.Add(Bookmark(item.Title, item.Url));
		}
		_bookmarks.ResumeLayout();
	}

	private void OpenAppearance()
	{
		using AppearanceDialog appearanceDialog = new AppearanceDialog(_dataRoot, _appearance);
		if (appearanceDialog.ShowDialog(this) != DialogResult.OK)
		{
			return;
		}
		BrowserAppearance result = appearanceDialog.Result;
		if ((object)result == null)
		{
			return;
		}
		bool num = _appearance.EnableSearchResultScanning != result.EnableSearchResultScanning || _appearance.EnableYoutubeFeedScanning != result.EnableYoutubeFeedScanning || _appearance.HideYoutubeResultsWhenBudgetExceeded != result.HideYoutubeResultsWhenBudgetExceeded;
		_appearance = result;
		AppearanceSettingsStore.Save(_dataRoot, result);
		_theme.SaveAppearance(_dataRoot, result);
		ApplyTheme();
		ApplyNightModeToAllBrowsers();
		if (num)
		{
			foreach (BrowserTab item in _browserTabs.Where((BrowserTab tab) => tab.Browser?.IsBrowserInitialized ?? false))
			{
				try
				{
					IFrame frame = item.Browser.GetBrowser()?.MainFrame;
					if (frame != null && Uri.TryCreate(frame.Url, UriKind.Absolute, out Uri result2))
					{
						frame.ExecuteJavaScriptAsync("(() => { const s=window.__3fFocusFenseResultFilter; if(s?.dispose) s.dispose(); for(const n of document.querySelectorAll('[data-3f-focusfense-hidden=\"1\"]')) { try { const b=JSON.parse(n.getAttribute('data-3f-focusfense-before')||'[]'); if(b[0]) n.style.setProperty('display',b[0],b[1]); else n.style.removeProperty('display'); } catch(_) {} n.removeAttribute('data-3f-focusfense-hidden'); n.removeAttribute('data-3f-focusfense-before'); } document.querySelectorAll('[data-3f-youtube-stat-exempt=\"1\"]').forEach(n=>n.removeAttribute('data-3f-youtube-stat-exempt')); document.getElementById('threef-youtube-stat-exempt-style')?.remove(); delete window.__3fSetYoutubeBudgetVisibility; delete window.__3fFocusFenseResultFilter; })();", "3f://reset-page-content-filter.js");
						string text = _rules.CreateResultFilterScript(result2, result.EnableSearchResultScanning, result.EnableYoutubeFeedScanning, result.HideYoutubeResultsWhenBudgetExceeded);
						if (text != null)
						{
							frame.ExecuteJavaScriptAsync(text, "focusfense://3f-result-filter.js");
							UpdateYoutubeBudgetMeter(item, item.Browser);
						}
					}
				}
				catch (Exception ex) when (ex is InvalidOperationException)
				{
				}
			}
		}
		BrowserTab[] array = _browserTabs.Where((BrowserTab x) => x.StartPage).ToArray();
		foreach (BrowserTab browserTab in array)
		{
			bool num2 = browserTab == _active;
			int index = _browserTabs.IndexOf(browserTab);
			_browserTabs.Remove(browserTab);
			_tabs.Controls.Remove(browserTab.Button);
			browserTab.Surface.Dispose();
			browserTab.Button.Dispose();
			AddTabAt(index);
			if (!num2 && _active != null)
			{
				ActivateTab(_active);
			}
		}
	}

	private void AddTabAt(int index)
	{
		int count = _browserTabs.Count;
		AddTab();
		List<BrowserTab> browserTabs = _browserTabs;
		BrowserTab browserTab = browserTabs[browserTabs.Count - 1];
		_browserTabs.RemoveAt(count);
		_browserTabs.Insert(Math.Clamp(index, 0, _browserTabs.Count), browserTab);
		_tabs.Controls.SetChildIndex(browserTab.Button, Math.Clamp(index, 0, _tabs.Controls.Count - 1));
	}

	private void OpenOnlyChat()
	{
		string currentUrl = _active?.Browser?.Address;
		if (File.Exists(Path.Combine(_dataRoot, "Integrations", "OnlyChat.token")))
		{
			_controlServer.DisableForOnlyChat();
		}
		else
		{
			_controlServer.EnableForOnlyChat(currentUrl);
		}
	}

	private void InitializeAiAsidePanel()
	{
		_aiAsideSplitter.Dock = DockStyle.Right;
		_aiAsideSplitter.Width = 4;
		_aiAsideSplitter.BackColor = BrowserDesignTokens.Current.Border;
		_aiAsideSplitter.Visible = false;

		_aiAsidePanel.Dock = DockStyle.Right;
		_aiAsidePanel.Width = 430;
		_aiAsidePanel.BackColor = BrowserDesignTokens.Current.Canvas;
		_aiAsidePanel.Visible = false;

		Panel header = new Panel
		{
			Dock = DockStyle.Top,
			Height = 64,
			Padding = new Padding(10, 6, 8, 6),
			BackColor = BrowserDesignTokens.Current.Surface
		};
		Panel topRow = new Panel
		{
			Dock = DockStyle.Top,
			Height = 28
		};
		Label titleLabel = new Label
		{
			Text = "AI 비서",
			Dock = DockStyle.Left,
			Width = 54,
			Font = new Font(BrowserDesignTokens.Current.FontFamily, 10f, FontStyle.Bold),
			ForeColor = BrowserDesignTokens.Current.Text,
			TextAlign = ContentAlignment.MiddleLeft
		};
		_selectedAiProvider = LoadSavedAiProvider();
		_aiProviderCombo = new ComboBox
		{
			Dock = DockStyle.Fill,
			DropDownStyle = ComboBoxStyle.DropDownList,
			Font = new Font(BrowserDesignTokens.Current.FontFamily, 8.5f),
			FlatStyle = FlatStyle.Flat
		};
		_aiProviderCombo.Items.AddRange(new object[]
		{
			"Only Chat (자동)",
			"AI Router (내 계정)",
			"ChatGPT",
			"Gemini",
			"Claude"
		});
		_aiProviderCombo.SelectedIndex = _selectedAiProvider switch
		{
			"airouter" => 1,
			"chatgpt" => 2,
			"gemini" => 3,
			"claude" => 4,
			_ => 0
		};
		_aiProviderCombo.SelectedIndexChanged += delegate
		{
			_selectedAiProvider = _aiProviderCombo.SelectedIndex switch
			{
				1 => "airouter",
				2 => "chatgpt",
				3 => "gemini",
				4 => "claude",
				_ => "onlychat"
			};
			SaveAiProvider(_selectedAiProvider);
			if (_aiAsidePanel.Visible)
			{
				_ = EnsureAiAsideBrowserLoadedAsync(forceReload: true);
			}
		};
		FlowLayoutPanel actions = new FlowLayoutPanel
		{
			Dock = DockStyle.Right,
			Width = 104,
			FlowDirection = FlowDirection.RightToLeft,
			WrapContents = false
		};
		Button closeBtn = IconButton("✕", "AI 패널 닫기");
		closeBtn.Width = 28;
		closeBtn.Height = 26;
		closeBtn.Click += delegate
		{
			_aiAsidePanel.Visible = false;
			_aiAsideSplitter.Visible = false;
			SaveAiAsideState();
		};
		Button popoutBtn = IconButton("↗", "Only Chat 별도 창 열기");
		popoutBtn.Width = 28;
		popoutBtn.Height = 26;
		popoutBtn.Click += delegate
		{
			if (!OnlyChatLauncher.TryLaunch(out string error))
			{
				MessageBox.Show(this, error, "Only Chat", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
			}
		};
		Button reloadBtn = IconButton("↻", "Only Chat 새로고침");
		reloadBtn.Width = 28;
		reloadBtn.Height = 26;
		reloadBtn.Click += delegate
		{
			_ = EnsureAiAsideBrowserLoadedAsync(forceReload: true);
		};
		actions.Controls.Add(closeBtn);
		actions.Controls.Add(popoutBtn);
		actions.Controls.Add(reloadBtn);
		topRow.Controls.Add(_aiProviderCombo);
		topRow.Controls.Add(titleLabel);
		topRow.Controls.Add(actions);

		Panel modeRow = new Panel
		{
			Dock = DockStyle.Bottom,
			Height = 24
		};
		_aiIsolateCheckBox = new CheckBox
		{
			Text = "독립 AI 탭 (내 탭 방해 금지)",
			Checked = _aiIsolateToAgentTabOnly,
			AutoSize = true,
			Dock = DockStyle.Left,
			Font = new Font(BrowserDesignTokens.Current.FontFamily, 8.5f),
			ForeColor = BrowserDesignTokens.Current.Text
		};
		_aiIsolateCheckBox.CheckedChanged += delegate
		{
			_aiIsolateToAgentTabOnly = _aiIsolateCheckBox.Checked;
			UpdateAiAsideStatusLabel();
		};
		_aiAsideStatusLabel = new Label
		{
			Dock = DockStyle.Fill,
			TextAlign = ContentAlignment.MiddleRight,
			Font = new Font(BrowserDesignTokens.Current.FontFamily, 8f),
			ForeColor = BrowserDesignTokens.Current.Muted
		};
		UpdateAiAsideStatusLabel();
		modeRow.Controls.Add(_aiAsideStatusLabel);
		modeRow.Controls.Add(_aiIsolateCheckBox);

		header.Controls.Add(topRow);
		header.Controls.Add(modeRow);
		_aiAsidePanel.Controls.Add(header);
	}

	private void UpdateAiAsideStatusLabel()
	{
		if (_aiAsideStatusLabel == null)
		{
			return;
		}
		_aiAsideStatusLabel.Text = _aiIsolateToAgentTabOnly
			? "AI 전용 탭만 제어"
			: "현재 탭 공유 허용";
	}

	private static string ResolveOnlyChatEndpointUrl()
	{
		try
		{
			string endpointPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OnlyChat", "endpoint.json");
			if (File.Exists(endpointPath))
			{
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(endpointPath));
				if (doc.RootElement.TryGetProperty("url", out JsonElement urlEl) && urlEl.ValueKind == JsonValueKind.String)
				{
					string? u = urlEl.GetString();
					if (!string.IsNullOrWhiteSpace(u) && Uri.TryCreate(u, UriKind.Absolute, out _))
					{
						return u;
					}
				}
			}
		}
		catch
		{
		}
		return "http://127.0.0.1:50471";
	}

	private async Task<bool> IsOnlyChatReachableAsync(string url)
	{
		try
		{
			using HttpClient client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(900) };
			using HttpResponseMessage res = await client.GetAsync(url.TrimEnd('/') + "/").ConfigureAwait(false);
			return res.IsSuccessStatusCode;
		}
		catch
		{
			return false;
		}
	}

	private string LoadSavedAiProvider()
	{
		try
		{
			string statePath = Path.Combine(_dataRoot, "Integrations", "ai-aside-state.json");
			if (File.Exists(statePath))
			{
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(statePath));
				JsonElement root = doc.RootElement;
				if (root.TryGetProperty("isOpen", out JsonElement openEl) && openEl.ValueKind == JsonValueKind.True)
				{
					_savedAiAsideOpen = true;
				}
				if (root.TryGetProperty("lastSessionId", out JsonElement sidEl) && sidEl.ValueKind == JsonValueKind.String)
				{
					_lastAiOnlyChatSessionId = sidEl.GetString();
				}
				if (root.TryGetProperty("lastExternalUrl", out JsonElement urlEl) && urlEl.ValueKind == JsonValueKind.String)
				{
					_lastAiExternalUrl = urlEl.GetString();
				}
				if (root.TryGetProperty("provider", out JsonElement provEl) && provEl.ValueKind == JsonValueKind.String)
				{
					return provEl.GetString() ?? "onlychat";
				}
			}
			string p = Path.Combine(_dataRoot, "Integrations", "ai-aside-provider.json");
			if (File.Exists(p))
			{
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(p));
				if (doc.RootElement.TryGetProperty("provider", out JsonElement el) && el.ValueKind == JsonValueKind.String)
				{
					return el.GetString() ?? "onlychat";
				}
			}
		}
		catch
		{
		}
		return "onlychat";
	}

	private void SaveAiAsideState()
	{
		try
		{
			string dir = Path.Combine(_dataRoot, "Integrations");
			Directory.CreateDirectory(dir);
			var state = new
			{
				provider = _selectedAiProvider,
				isOpen = _aiAsidePanel.Visible,
				lastSessionId = _lastAiOnlyChatSessionId,
				lastExternalUrl = _lastAiExternalUrl
			};
			File.WriteAllText(Path.Combine(dir, "ai-aside-state.json"), JsonSerializer.Serialize(state));
		}
		catch
		{
		}
	}

	private void SaveAiProvider(string provider)
	{
		try
		{
			string dir = Path.Combine(_dataRoot, "Integrations");
			Directory.CreateDirectory(dir);
			File.WriteAllText(Path.Combine(dir, "ai-aside-provider.json"), JsonSerializer.Serialize(new { provider }));
			SaveAiAsideState();
		}
		catch
		{
		}
	}

	private static async Task<string?> ResolveAiRouterEndpointUrlAsync(string onlyChatUrl)
	{
		try
		{
			using HttpClient client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(900) };
			string body = await client.GetStringAsync(onlyChatUrl.TrimEnd('/') + "/api/ai-router/info").ConfigureAwait(false);
			using JsonDocument doc = JsonDocument.Parse(body);
			if (doc.RootElement.TryGetProperty("ok", out JsonElement ok) && ok.ValueKind == JsonValueKind.True &&
				doc.RootElement.TryGetProperty("endpoint", out JsonElement ep) && ep.ValueKind == JsonValueKind.String)
			{
				string? u = ep.GetString();
				if (!string.IsNullOrWhiteSpace(u)) return u;
			}
		}
		catch
		{
		}
		try
		{
			string routerEp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AI Account Router", "endpoint.json");
			if (File.Exists(routerEp))
			{
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(routerEp));
				if (doc.RootElement.TryGetProperty("url", out JsonElement urlEl) && urlEl.ValueKind == JsonValueKind.String)
				{
					string? u = urlEl.GetString();
					if (!string.IsNullOrWhiteSpace(u)) return u;
				}
			}
		}
		catch
		{
		}
		return null;
	}

	private static string BuildSteamAiLoginHubDataUrl()
	{
		string html = @"<!doctype html><html lang='ko'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>
<style>
body{margin:0;padding:20px 16px;font:13.5px/1.5 system-ui,-apple-system,sans-serif;background:#f8fafc;color:#1e293b}
h2{margin:0 0 6px;font-size:17px} p{margin:0 0 16px;color:#475569;font-size:12.5px}
.grid{display:flex;flex-direction:column;gap:10px}
a{display:flex;align-items:center;justify-content:space-between;padding:12px 14px;border-radius:12px;background:#fff;border:1px solid #cbd5e1;color:#0f172a;text-decoration:none;font-weight:600;box-shadow:0 1px 3px rgba(15,23,42,.05)}
a:hover{border-color:#6366f1;background:#eef2ff}
.sub{font-size:11.5px;font-weight:400;color:#64748b}
</style></head><body>
<h2>3F AI 어시스턴트 로그인</h2>
<p>본인의 AI 계정 또는 AI Router에 로그인하면 3F 브라우저에서 바로 AI 기능을 사용할 수 있습니다.</p>
<div class='grid'>
  <a href='https://chatgpt.com'><span>ChatGPT 로그인 <div class='sub'>OpenAI 계정으로 바로 사용</div></span><span>→</span></a>
  <a href='https://gemini.google.com'><span>Google Gemini 로그인 <div class='sub'>Google 계정으로 바로 사용</div></span><span>→</span></a>
  <a href='https://claude.ai'><span>Claude 로그인 <div class='sub'>Anthropic 계정으로 바로 사용</div></span><span>→</span></a>
</div></body></html>";
		return "data:text/html;charset=utf-8," + Uri.EscapeDataString(html);
	}

	private async Task EnsureAiAsideBrowserLoadedAsync(bool forceReload = false)
	{
		string url;
		if (_selectedAiProvider == "chatgpt")
		{
			url = (_lastAiExternalUrl != null && _lastAiExternalUrl.StartsWith("https://chatgpt.com", StringComparison.OrdinalIgnoreCase))
				? _lastAiExternalUrl
				: "https://chatgpt.com";
		}
		else if (_selectedAiProvider == "gemini")
		{
			url = (_lastAiExternalUrl != null && _lastAiExternalUrl.StartsWith("https://gemini.google.com", StringComparison.OrdinalIgnoreCase))
				? _lastAiExternalUrl
				: "https://gemini.google.com";
		}
		else if (_selectedAiProvider == "claude")
		{
			url = (_lastAiExternalUrl != null && _lastAiExternalUrl.StartsWith("https://claude.ai", StringComparison.OrdinalIgnoreCase))
				? _lastAiExternalUrl
				: "https://claude.ai";
		}
		else if (_selectedAiProvider == "airouter")
		{
			string? routerUrl = await ResolveAiRouterEndpointUrlAsync(ResolveOnlyChatEndpointUrl()).ConfigureAwait(true);
			url = !string.IsNullOrWhiteSpace(routerUrl) ? routerUrl : BuildSteamAiLoginHubDataUrl();
		}
		else
		{
			url = ResolveOnlyChatEndpointUrl();
			if (!await IsOnlyChatReachableAsync(url).ConfigureAwait(true))
			{
				bool launched = false;
				if (OnlyChatLauncher.TryLaunch(out _))
				{
					for (int i = 0; i < 16; i++)
					{
						await Task.Delay(350).ConfigureAwait(true);
						url = ResolveOnlyChatEndpointUrl();
						if (await IsOnlyChatReachableAsync(url).ConfigureAwait(true))
						{
							launched = true;
							break;
						}
					}
				}
				if (!launched)
				{
					url = BuildSteamAiLoginHubDataUrl();
				}
			}
		}
		if (base.IsDisposed || _aiAsidePanel.IsDisposed)
		{
			return;
		}
		if (_aiAsideBrowser == null || _aiAsideBrowser.IsDisposed)
		{
			_aiAsideBrowser = new ChromiumWebBrowser(url)
			{
				Dock = DockStyle.Fill
			};
			_aiAsideBrowser.DragHandler = new AiAsideDragHandler(delegate(IReadOnlyList<string> paths)
			{
				_pendingAsideDragPaths = paths.ToList();
			});
			_aiAsideBrowser.AddressChanged += delegate(object? _, AddressChangedEventArgs e)
			{
				if (!string.IsNullOrWhiteSpace(e.Address) && e.Address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
				{
					_lastAiExternalUrl = e.Address;
					SaveAiAsideState();
				}
			};
			_aiAsideBrowser.JavascriptMessageReceived += delegate(object? _, JavascriptMessageReceivedEventArgs e)
			{
				if (e.Message is string msg)
				{
					if (msg.Contains("3f-aside-file-drop", StringComparison.Ordinal))
					{
						List<string> dropped = _pendingAsideDragPaths.ToList();
						_pendingAsideDragPaths.Clear();
						if (dropped.Count > 0 && !base.IsDisposed)
						{
							BeginInvoke(delegate
							{
								HandleAiAsideFileDropPaths(dropped);
							});
						}
					}
					else if (msg.Contains("3f-aside-session", StringComparison.Ordinal))
					{
						try
						{
							using JsonDocument doc = JsonDocument.Parse(msg);
							if (doc.RootElement.TryGetProperty("sessionId", out JsonElement sidEl))
							{
								string? sid = sidEl.ValueKind == JsonValueKind.String ? sidEl.GetString() : null;
								if (!string.Equals(_lastAiOnlyChatSessionId, sid, StringComparison.Ordinal))
								{
									_lastAiOnlyChatSessionId = sid;
									SaveAiAsideState();
								}
							}
						}
						catch
						{
						}
					}
				}
			};
			_aiAsideBrowser.FrameLoadEnd += delegate(object? _, FrameLoadEndEventArgs e)
			{
				if (e.Frame.IsMain)
				{
					ApplyAiAsideCompactLayout();
				}
			};
			_aiAsidePanel.Controls.Add(_aiAsideBrowser);
			_aiAsideBrowser.BringToFront();
		}
		else if (forceReload || !string.Equals(_aiAsideBrowser.Address, url, StringComparison.OrdinalIgnoreCase))
		{
			_aiAsideBrowser.Load(url);
		}
		_aiAsideBrowser.Focus();
	}

	private void ApplyAiAsideCompactLayout()
	{
		if (_aiAsideBrowser == null || !_aiAsideBrowser.IsBrowserInitialized || _aiAsideBrowser.IsDisposed)
		{
			return;
		}
		string currentAddr = _aiAsideBrowser.Address ?? string.Empty;
		if (!currentAddr.StartsWith("http://127.0.0.1:", StringComparison.OrdinalIgnoreCase) &&
			!currentAddr.StartsWith("http://localhost:", StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		string script = @"(() => {
  if (!document.getElementById('threef-aside-style')) {
    const style = document.createElement('style');
    style.id = 'threef-aside-style';
    style.textContent = `
      html, body { overflow: hidden !important; height: 100% !important; margin: 0 !important; }
      .mac-titlebar, .activity-rail, .sidebar-footer-drop { display: none !important; }
      .app-layout {
        display: flex !important;
        flex-direction: column !important;
        height: 100vh !important;
        width: 100vw !important;
        padding-top: 38px !important;
        box-sizing: border-box !important;
      }
      #sidebar {
        display: none !important;
        position: fixed !important;
        top: 38px !important;
        left: 0 !important;
        bottom: 0 !important;
        width: 270px !important;
        max-width: 85vw !important;
        z-index: 9500 !important;
        box-shadow: 6px 0 24px rgba(15, 23, 42, 0.22) !important;
        background: #ffffff !important;
      }
      body.threef-drawer-open #sidebar {
        display: flex !important;
        flex-direction: column !important;
      }
      main.chat-stage {
        display: flex !important;
        flex-direction: column !important;
        flex: 1 1 auto !important;
        width: 100% !important;
        min-width: 0 !important;
        height: 100% !important;
        margin: 0 !important;
        padding: 0 !important;
        overflow: hidden !important;
      }
      #timeline {
        flex: 1 1 auto !important;
        overflow-y: auto !important;
        padding: 12px 12px 8px !important;
        width: 100% !important;
        box-sizing: border-box !important;
      }
      .empty-state {
        padding: 18px 12px !important;
        margin: 0 auto !important;
      }
      .empty-state .quick-prompts, .empty-state .brand-hero-desc {
        display: none !important;
      }
      footer.composer-floating-wrapper {
        position: static !important;
        inset: auto !important;
        transform: none !important;
        width: 100% !important;
        max-width: none !important;
        flex-shrink: 0 !important;
        padding: 8px 10px 10px !important;
        margin: 0 !important;
        background: #f8fafc !important;
        border-top: 1px solid #e2e8f0 !important;
        box-sizing: border-box !important;
      }
      .composer-card {
        width: 100% !important;
        max-width: none !important;
        margin: 0 !important;
        padding: 10px 12px !important;
        border-radius: 12px !important;
        box-shadow: 0 2px 8px rgba(15, 23, 42, 0.06) !important;
        box-sizing: border-box !important;
      }
      #composerInput {
        width: 100% !important;
        min-height: 54px !important;
        max-height: 160px !important;
        font-size: 13.5px !important;
        line-height: 1.45 !important;
      }
      .composer-bottom-bar {
        display: flex !important;
        flex-wrap: wrap !important;
        align-items: center !important;
        justify-content: space-between !important;
        gap: 6px !important;
        margin-top: 6px !important;
      }
      #btnQA, #btnScheduleChat, #btnAdminManager, #adminManagerStatus,
      #managerGoalOrgan, #chatOutbox, #chatSchedules {
        display: none !important;
      }
      #threef-aside-bar {
        position: fixed !important;
        top: 0 !important;
        left: 0 !important;
        right: 0 !important;
        height: 38px !important;
        z-index: 9600 !important;
        display: flex !important;
        align-items: center !important;
        gap: 8px !important;
        padding: 0 10px !important;
        background: #ffffff !important;
        border-bottom: 1px solid #e2e8f0 !important;
        font: 12px/1.2 system-ui, -apple-system, sans-serif !important;
        box-sizing: border-box !important;
      }
      .threef-bar-btn {
        border: 1px solid #cbd5e1;
        background: #f8fafc;
        color: #1e293b;
        border-radius: 7px;
        padding: 5px 9px;
        font-size: 12px;
        font-weight: 600;
        cursor: pointer;
        white-space: nowrap;
      }
      .threef-bar-btn:hover { background: #eef2ff; border-color: #818cf8; }
      .threef-bar-title {
        flex: 1 1 auto;
        min-width: 0;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
        color: #475569;
        font-weight: 500;
      }
      #threef-sending-badge {
        display: none;
        padding: 3px 8px;
        border-radius: 999px;
        background: #eef2ff;
        color: #4f46e5;
        font-size: 11px;
        font-weight: 700;
        white-space: nowrap;
      }
      #threef-sending-badge.active { display: inline-block; }
      .threef-optimistic-msg { opacity: 0.72; }
    `;
    document.head.appendChild(style);
  }
  if (!document.getElementById('threef-aside-bar')) {
    const bar = document.createElement('div');
    bar.id = 'threef-aside-bar';
    const menuBtn = document.createElement('button');
    menuBtn.type = 'button';
    menuBtn.className = 'threef-bar-btn';
    menuBtn.textContent = '☰ 대화목록';
    menuBtn.onclick = () => document.body.classList.toggle('threef-drawer-open');
    const newBtn = document.createElement('button');
    newBtn.type = 'button';
    newBtn.className = 'threef-bar-btn';
    newBtn.textContent = '+ 새 채팅';
    newBtn.onclick = () => {
      document.body.classList.remove('threef-drawer-open');
      document.getElementById('btnNewChat')?.click();
      setTimeout(() => document.getElementById('composerInput')?.focus(), 80);
    };
    const titleSpan = document.createElement('span');
    titleSpan.className = 'threef-bar-title';
    titleSpan.textContent = document.getElementById('titlebarThreadTitle')?.textContent || 'Only Chat';
    const sendingBadge = document.createElement('span');
    sendingBadge.id = 'threef-sending-badge';
    sendingBadge.textContent = '전송 중...';
    bar.append(menuBtn, newBtn, titleSpan, sendingBadge);
    document.body.appendChild(bar);
    document.getElementById('sidebar')?.addEventListener('click', (e) => {
      if (e.target.closest('.session-item, .btn-new-chat-codex')) {
        setTimeout(() => {
          document.body.classList.remove('threef-drawer-open');
          titleSpan.textContent = document.getElementById('titlebarThreadTitle')?.textContent || 'Only Chat';
        }, 60);
      }
    });
  }
  const ci = document.getElementById('composerInput');
  if (ci) {
    ci.placeholder = '여기에 요청 입력 · 파일 드래그&드롭 / Ctrl+V 가능...';
  }
  if (!window.__3fAsideSessionSyncHooked) {
    window.__3fAsideSessionSyncHooked = true;
    const savedSid = " + JsonSerializer.Serialize(_lastAiOnlyChatSessionId ?? string.Empty) + @";
    let restored = false;
    let lastReportedSid = null;
    const tryRestore = () => {
      if (restored || !savedSid) return;
      const cur = window.onlyChatNavigationHost?.state?.currentSessionId || '';
      if (cur === savedSid) { restored = true; return; }
      const item = document.querySelector('[data-session-id=""' + savedSid + '""]');
      if (item) {
        restored = true;
        item.click();
      }
    };
    let attempts = 0;
    const restoreTimer = setInterval(() => {
      attempts++;
      tryRestore();
      if (restored || attempts > 20) clearInterval(restoreTimer);
    }, 250);
    setInterval(() => {
      const cur = window.onlyChatNavigationHost?.state?.currentSessionId || null;
      if (cur !== lastReportedSid) {
        lastReportedSid = cur;
        try { CefSharp.PostMessage(JSON.stringify({ type: '3f-aside-session', sessionId: cur })); } catch {}
      }
    }, 800);
  }
  if (!window.__3fAsideSendFeedbackHooked) {
    window.__3fAsideSendFeedbackHooked = true;
    const tl = document.getElementById('timeline');
    const clearOptimistic = () => {
      document.querySelectorAll('.threef-optimistic-msg').forEach(el => el.remove());
      document.getElementById('threef-sending-badge')?.classList.remove('active');
      const sb = document.getElementById('btnSend');
      if (sb) sb.style.opacity = '';
    };
    if (tl) {
      new MutationObserver((mutations) => {
        for (const m of mutations) {
          for (const node of m.addedNodes) {
            if (node instanceof Element && node.classList.contains('message-row') && !node.classList.contains('threef-optimistic-msg')) {
              clearOptimistic();
              return;
            }
          }
        }
      }).observe(tl, { childList: true });
    }
    const triggerInstantFeedback = () => {
      const box = document.getElementById('composerInput');
      const text = (box?.value || '').trim();
      const hasAtt = !document.getElementById('composerAttachments')?.hidden || !document.getElementById('composerImageAttachments')?.hidden;
      if (!text && !hasAtt) return;
      document.getElementById('threef-sending-badge')?.classList.add('active');
      const sb = document.getElementById('btnSend');
      if (sb) sb.style.opacity = '0.6';
      const timelineEl = document.getElementById('timeline');
      if (timelineEl && !document.querySelector('.threef-optimistic-msg')) {
        const empty = document.getElementById('emptyState');
        if (empty) empty.style.display = 'none';
        const row = document.createElement('div');
        row.className = 'message-row user threef-optimistic-msg';
        const bubble = document.createElement('div');
        bubble.className = 'bubble';
        const body = document.createElement('div');
        body.className = 'markdown-body';
        body.textContent = text || '첨부 전송 중...';
        bubble.appendChild(body);
        row.appendChild(bubble);
        timelineEl.appendChild(row);
        timelineEl.scrollTop = timelineEl.scrollHeight;
      }
      setTimeout(clearOptimistic, 15000);
    };
    document.getElementById('composerInput')?.addEventListener('keydown', (e) => {
      if (e.isComposing || e.keyCode === 229 || e.repeat) return;
      if (e.key === 'Enter' && !e.shiftKey && !e.ctrlKey && !e.metaKey) {
        triggerInstantFeedback();
      }
    }, true);
    document.getElementById('btnSend')?.addEventListener('click', () => {
      triggerInstantFeedback();
    }, true);
  }
  if (!window.__3fAsideDropHooked) {
    window.__3fAsideDropHooked = true;
    const setHighlight = (on) => {
      const card = document.querySelector('.composer-card');
      if (card) card.style.outline = on ? '2px dashed #6366f1' : '';
    };
    window.addEventListener('dragover', (e) => {
      e.preventDefault();
      setHighlight(true);
    }, true);
    window.addEventListener('dragleave', (e) => {
      if (e.relatedTarget === null) setHighlight(false);
    }, true);
    window.addEventListener('drop', (e) => {
      e.preventDefault();
      e.stopImmediatePropagation();
      setHighlight(false);
      try { CefSharp.PostMessage(JSON.stringify({ type: '3f-aside-file-drop' })); } catch {}
    }, true);
  }
})();";
		_aiAsideBrowser.ExecuteScriptAsync(script);
	}

	private sealed class AiAsideDragHandler : IDragHandler
	{
		private readonly Action<IReadOnlyList<string>> _onFilesDragged;

		public AiAsideDragHandler(Action<IReadOnlyList<string>> onFilesDragged)
		{
			_onFilesDragged = onFilesDragged;
		}

		public bool OnDragEnter(IWebBrowser chromiumWebBrowser, IBrowser browser, IDragData dragData, CefSharp.Enums.DragOperationsMask mask)
		{
			if (dragData.IsFile && dragData.FileNames != null && dragData.FileNames.Count > 0)
			{
				List<string> valid = dragData.FileNames.Where((string f) => !string.IsNullOrWhiteSpace(f) && File.Exists(f)).ToList();
				if (valid.Count > 0)
				{
					_onFilesDragged(valid);
				}
			}
			return false;
		}

		public void OnDraggableRegionsChanged(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IList<DraggableRegion> regions)
		{
		}
	}

	private void HandleAiAsideFileDropPaste(System.Collections.Specialized.StringCollection files)
	{
		HandleAiAsideFileDropPaths(files.Cast<string?>());
	}

	private void HandleAiAsideFileDropPaths(IEnumerable<string?> files)
	{
		if (_aiAsideBrowser == null || !_aiAsideBrowser.IsBrowserInitialized || _aiAsideBrowser.IsDisposed)
		{
			return;
		}
		List<object> payload = new List<object>();
		foreach (string? rawPath in files)
		{
			if (string.IsNullOrWhiteSpace(rawPath) || !File.Exists(rawPath))
			{
				continue;
			}
			try
			{
				FileInfo fi = new FileInfo(rawPath);
				string ext = fi.Extension.ToLowerInvariant();
				bool isImg = ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".webp";
				string mime = ext switch
				{
					".png" => "image/png",
					".jpg" or ".jpeg" => "image/jpeg",
					".webp" => "image/webp",
					".txt" => "text/plain",
					".md" => "text/markdown",
					".json" => "application/json",
					".csv" => "text/csv",
					_ => "application/octet-stream"
				};
				string? base64 = fi.Length <= 8 * 1024 * 1024 ? Convert.ToBase64String(File.ReadAllBytes(rawPath)) : null;
				payload.Add(new { name = fi.Name, path = fi.FullName, size = fi.Length, mime, isImage = isImg, base64 });
			}
			catch
			{
			}
		}
		if (payload.Count == 0)
		{
			return;
		}
		string json = JsonSerializer.Serialize(payload);
		string script = $@"(() => {{
  const items = {json};
  const dt = new DataTransfer();
  for (const it of items) {{
    if (it.base64) {{
      const bin = atob(it.base64);
      const bytes = new Uint8Array(bin.length);
      for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
      const f = new File([bytes], it.name, {{ type: it.mime }});
      try {{ Object.defineProperty(f, 'path', {{ value: it.path }}); }} catch {{}}
      dt.items.add(f);
    }}
  }}
  const composer = document.getElementById('composerInput') || document.querySelector('textarea');
  if (composer) {{
    if (dt.files.length > 0) {{
      const ev = new ClipboardEvent('paste', {{ bubbles: true, cancelable: true, clipboardData: dt }});
      composer.dispatchEvent(ev);
    }}
    const paths = items.map(x => x.path).filter(Boolean);
    if (paths.length) {{
      const cur = composer.value || '';
      const hints = paths.filter(p => !cur.includes(p)).map(p => '[첨부 파일 경로: ' + p + ']');
      if (hints.length) {{
        const hintText = hints.join('\n');
        composer.value = cur ? (cur + '\n' + hintText) : hintText;
        composer.dispatchEvent(new Event('input', {{ bubbles: true }}));
      }}
    }}
    composer.focus();
  }}
}})();";
		_aiAsideBrowser.ExecuteScriptAsync(script);
	}

	private void SaveAiAsideClipboardImageHint()
	{
		if (_aiAsideBrowser == null || !_aiAsideBrowser.IsBrowserInitialized || _aiAsideBrowser.IsDisposed)
		{
			return;
		}
		try
		{
			using Image? img = Clipboard.GetImage();
			if (img == null)
			{
				return;
			}
			string tempDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OnlyChat", "temp");
			Directory.CreateDirectory(tempDir);
			string savedPath = Path.Combine(tempDir, $"3f-paste-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.png");
			img.Save(savedPath, System.Drawing.Imaging.ImageFormat.Png);
			string pathJson = JsonSerializer.Serialize("[첨부 이미지 경로: " + savedPath + "]");
			_ = Task.Run(async () =>
			{
				await Task.Delay(80).ConfigureAwait(false);
				if (!base.IsDisposed && _aiAsideBrowser != null && !_aiAsideBrowser.IsDisposed)
				{
					_aiAsideBrowser.ExecuteScriptAsync($@"(() => {{
  const c = document.getElementById('composerInput') || document.querySelector('textarea');
  if (!c) return;
  const h = {pathJson};
  if (!(c.value || '').includes(h)) {{
    c.value = c.value ? (c.value + '\n' + h) : h;
    c.dispatchEvent(new Event('input', {{ bubbles: true }}));
  }}
}})();");
				}
			});
		}
		catch
		{
		}
	}

	private void OpenOnlyChatAi()
	{
		if (!_aiAsidePanel.Visible)
		{
			if (!File.Exists(Path.Combine(_dataRoot, "Integrations", "OnlyChat.token")))
			{
				_controlServer.EnableForOnlyChat(_active?.Browser?.Address);
			}
			_aiAsideSplitter.Visible = true;
			_aiAsidePanel.Visible = true;
			SaveAiAsideState();
			_ = EnsureAiAsideBrowserLoadedAsync();
		}
		else
		{
			_aiAsidePanel.Visible = false;
			_aiAsideSplitter.Visible = false;
			SaveAiAsideState();
		}
	}

	internal IReadOnlyList<BrowserControlSnapshot> GetControlTabs()
	{
		return (from tab in _browserTabs.Where(delegate(BrowserTab tab)
			{
				ChromiumWebBrowser browser = tab.Browser;
				return browser != null && browser.IsBrowserInitialized && !browser.IsDisposed && IsHttpPage(browser.Address);
			})
			select ToControlSnapshot(tab)).ToArray();
	}

	internal BrowserControlStatus GetControlStatus()
	{
		return new BrowserControlStatus(_rules.Status, _rules.HasSnapshot, _rules.RulesRevision, GetControlTabs());
	}

	internal async Task<BrowserControlSnapshot> OpenControlTabAsync(string url, string? tabId = null)
	{
		NavigationPolicyDecision navigationPolicyDecision = FocusFenseNavigationPolicy.DecideNavigation(url, _rules);
		if (navigationPolicyDecision.Action == NavigationPolicyAction.Block)
		{
			string text = navigationPolicyDecision.Message ?? "blocked by FocusFense";
			SetRuleStatus("FocusFense blocked Only Chat navigation · " + text);
			throw new InvalidOperationException("Blocked by FocusFense: " + text);
		}
		if (navigationPolicyDecision.Action == NavigationPolicyAction.Rewrite && (object)navigationPolicyDecision.Replacement != null)
		{
			url = navigationPolicyDecision.Replacement.AbsoluteUri;
		}
		if (tabId != null)
		{
			BrowserTab tab = ResolveControlTab(tabId);
			NavigateTab(tab, url);
			return ToControlSnapshot(tab, url);
		}
		BrowserTab source = _controlTab;
		if (source == null || source.Browser == null || source.Browser.IsDisposed)
		{
			AddTab(url, activate: false, agentOwned: true);
			source = _controlTab;
			if (source?.Browser == null)
			{
				throw new InvalidOperationException("3F could not create an Only Chat browser tab.");
			}
			source.Surface.CreateControl();
			source.Browser.CreateControl();
			if (!source.Browser.IsBrowserInitialized)
			{
				await WaitForBrowserInitializedAsync(source.Browser).ConfigureAwait(continueOnCapturedContext: true);
			}
			if (!source.Browser.IsDisposed)
			{
				NavigateTab(source, url);
			}
			await WaitForControlPageReadyAsync(source.Browser).ConfigureAwait(continueOnCapturedContext: true);
			return ToControlSnapshot(source);
		}
		if (!source.Browser.IsDisposed)
		{
			NavigateTab(source, url);
		}
		return ToControlSnapshot(source);
	}

	internal async Task<object> InjectPublishDraftAsync(string platform, string? url, string title, string subtitle, string body)
	{
		string targetUrl = !string.IsNullOrWhiteSpace(url)
			? url.Trim()
			: (platform == "naver" ? "https://blog.naver.com/GoBlogWrite.naver" : "https://brunch.co.kr/write");

		// Backup manuscript to Windows clipboard so user can also paste immediately after login if needed
		try
		{
			string clipText = string.IsNullOrWhiteSpace(title) ? body : $"{title}\n\n{body}";
			if (!string.IsNullOrEmpty(clipText))
			{
				Clipboard.SetText(clipText);
			}
		}
		catch
		{
		}

		try
		{
			if (WindowState == FormWindowState.Minimized)
			{
				WindowState = FormWindowState.Normal;
			}
			ShowWindow(Handle, SW_RESTORE);
			BringToFront();
			Activate();
			SetForegroundWindow(Handle);
		}
		catch
		{
		}

		AddTab(targetUrl, activate: true, agentOwned: false);
		BrowserTab? tab = _active;
		if (tab?.Browser == null)
		{
			throw new InvalidOperationException("3F could not open publish tab.");
		}
		tab.Surface.CreateControl();
		tab.Browser.CreateControl();
		if (!tab.Browser.IsBrowserInitialized)
		{
			await WaitForBrowserInitializedAsync(tab.Browser).ConfigureAwait(continueOnCapturedContext: true);
		}
		await WaitForControlPageReadyAsync(tab.Browser).ConfigureAwait(continueOnCapturedContext: true);
		await Task.Delay(700).ConfigureAwait(continueOnCapturedContext: true);

		string payloadJson = JsonSerializer.Serialize(new
		{
			platform,
			title,
			subtitle,
			body
		});

		string script = $@"(() => {{
			const payload = {payloadJson};
			const url = window.location.href || '';
			if (url.includes('accounts.kakao.com') || url.includes('nid.naver.com') || url.includes('/auth')) {{
				return JSON.stringify({{ injected: false, needsLogin: true, url, titleFound: false, bodyFound: false }});
			}}
			const setText = (el, text, asHtml) => {{
				if (!el) return false;
				el.focus();
				if ('value' in el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA')) {{
					el.value = text;
					el.dispatchEvent(new Event('input', {{ bubbles: true }}));
					el.dispatchEvent(new Event('change', {{ bubbles: true }}));
					return true;
				}}
				if (asHtml) {{
					const lines = String(text || '').split(/\r?\n/);
					el.innerHTML = lines.map(l => {{
						const esc = l.replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;');
						return esc.trim().length ? '<p>' + esc + '</p>' : '<p><br></p>';
					}}).join('');
				}} else {{
					el.textContent = text;
				}}
				el.dispatchEvent(new Event('input', {{ bubbles: true }}));
				el.dispatchEvent(new Event('keyup', {{ bubbles: true }}));
				el.dispatchEvent(new Event('change', {{ bubbles: true }}));
				return true;
			}};
			let titleEl = null;
			let subEl = null;
			let bodyEl = null;
			if (payload.platform === 'naver') {{
				const frame = document.querySelector('iframe#mainFrame');
				const doc = (frame && frame.contentDocument) ? frame.contentDocument : document;
				titleEl = doc.querySelector('.se-title-text [contenteditable=""true""], .se-documentTitle [contenteditable=""true""], input[placeholder*=""제목""]');
				bodyEl = doc.querySelector('.se-component.se-text [contenteditable=""true""], .se-main-container [contenteditable=""true""]');
			}} else {{
				titleEl = document.querySelector('.wrap_project_title .project_title, .project_title, [data-ph*=""제목""], .tit_subject[contenteditable=""true""]');
				subEl = document.querySelector('.wrap_sub_title .sub_title, .sub_title, [data-ph*=""소제목""]');
				bodyEl = document.querySelector('.wrap_body .body[contenteditable=""true""], .wrap_body [contenteditable=""true""], .editor_area [contenteditable=""true""], [contenteditable=""true""].body');
			}}
			const titleFound = setText(titleEl, payload.title || '', false);
			if (subEl && payload.subtitle) setText(subEl, payload.subtitle, false);
			const bodyFound = setText(bodyEl, payload.body || '', true);
			return JSON.stringify({{ injected: Boolean(titleFound || bodyFound), needsLogin: false, url, titleFound, bodyFound }});
		}})()";

		try
		{
			JavascriptResponse resp = await tab.Browser.EvaluateScriptAsync(script).ConfigureAwait(continueOnCapturedContext: true);
			if (resp.Success && resp.Result is string rawJson && !string.IsNullOrWhiteSpace(rawJson))
			{
				return JsonDocument.Parse(rawJson).RootElement.Clone();
			}
		}
		catch
		{
		}

		return new
		{
			injected = false,
			needsLogin = false,
			url = tab.Browser.Address ?? targetUrl,
			titleFound = false,
			bodyFound = false
		};
	}

	private BrowserControlSnapshot ToControlSnapshot(BrowserTab tab, string? url = null)
	{
		return new BrowserControlSnapshot(Math.Max(0, _browserTabs.IndexOf(tab)), tab.Title, url ?? tab.Browser?.Address ?? string.Empty, !tab.AgentOwned && tab == _active, tab.Id, tab.AgentOwned);
	}

	private BrowserTab ResolveControlTab(string? tabId)
	{
		string tabId2 = tabId;
		if (tabId2 != null && string.IsNullOrWhiteSpace(tabId2))
		{
			throw new ArgumentException("A selected 3F tab ID cannot be empty.");
		}
		BrowserTab browserTab = ((tabId2 == null)
			? (_controlTab ?? (!_aiIsolateToAgentTabOnly ? _active : null))
			: _browserTabs.FirstOrDefault((BrowserTab candidate) => string.Equals(candidate.Id, tabId2, StringComparison.Ordinal)));
		if (browserTab == null)
		{
			throw new InvalidOperationException((tabId2 == null) ? "3F has no Only Chat browser tab." : "The selected 3F tab no longer exists. Refresh the tab list and select it again.");
		}
		if (browserTab.FocusFensePolicyControl)
		{
			throw new InvalidOperationException("FocusFense policy control tab cannot be accessed.");
		}
		if (_aiIsolateToAgentTabOnly && !browserTab.AgentOwned)
		{
			throw new InvalidOperationException("독립 AI 탭(방해 금지) 모드가 켜져 있어 사용자의 탭은 건드릴 수 없습니다. AI 전용 탭만 사용됩니다.");
		}
		if (browserTab.Browser == null || browserTab.Browser.IsDisposed || !browserTab.Browser.IsBrowserInitialized)
		{
			throw new InvalidOperationException("The selected 3F tab is not ready for browser control.");
		}
		if (browserTab.AgentOwned)
		{
			browserTab.LastAgentActivityUtc = DateTime.UtcNow;
		}
		return browserTab;
	}

	private void ReapStaleAgentTabs()
	{
		if (_cefCloseDeferralStarted || base.IsDisposed)
		{
			return;
		}
		DateTime now = DateTime.UtcNow;
		List<BrowserTab> agentTabs = _browserTabs
			.Where((BrowserTab t) => t.AgentOwned && !t.FocusFensePolicyControl)
			.OrderBy((BrowserTab t) => t.LastAgentActivityUtc)
			.ToList();
		foreach (BrowserTab tab in agentTabs)
		{
			bool expired = (now - tab.LastAgentActivityUtc) > TimeSpan.FromMinutes(10);
			bool overCap = agentTabs.Count > 3 && agentTabs.IndexOf(tab) < (agentTabs.Count - 3);
			if (expired || overCap)
			{
				if (_controlTab == tab)
				{
					_controlTab = null;
				}
				Program.QaLog($"Reaping stale AgentOwned tab id={tab.Id} idleSec={(int)(now - tab.LastAgentActivityUtc).TotalSeconds}");
				CloseTab(tab);
			}
		}
	}

	internal Task<object> CloseControlTabAsync(string? tabId = null)
	{
		BrowserTab browserTab = ((tabId == null) ? _controlTab : ResolveControlTab(tabId));
		if (browserTab != null && browserTab.FocusFensePolicyControl)
		{
			throw new ArgumentException("FocusFense policy control tab cannot be closed.");
		}
		if (tabId != null && browserTab != null && !browserTab.AgentOwned && _browserTabs.Count((BrowserTab candidate) => !candidate.AgentOwned) <= 1)
		{
			throw new InvalidOperationException("3F will not close the final user tab through the Only Chat bridge.");
		}
		if (browserTab != null)
		{
			if (_controlTab == browserTab)
			{
				_controlTab = null;
			}
			CloseTab(browserTab);
		}
		return Task.FromResult((object)new
		{
			closed = (browserTab != null)
		});
	}

	internal async Task<string> ReadControlPageAsync(string? tabId = null)
	{
		ChromiumWebBrowser browser = ResolveControlTab(tabId).Browser;
		if (!IsHttpPage(await ReadControlUrlAsync(browser)))
		{
			return "3F page is still loading. Retry shortly.";
		}
		JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync("document.body?.innerText?.slice(0,12000) || ''").WaitAsync(TimeSpan.FromSeconds(10.0));
		return (javascriptResponse.Success && javascriptResponse.Result is string text) ? text : string.Empty;
	}

	internal Task<string> GetControlAriaAsync(string? tabId = null)
	{
		return GetControlAriaV2Async(tabId);
	}

	internal Task<string> ActControlPageAsync(string action, string? tabId = null)
	{
		return ActControlPageV2Async(action, tabId);
	}

	private static bool IsHttpPage(string? value)
	{
		Uri result;
		bool flag = Uri.TryCreate(value, UriKind.Absolute, out result);
		if (flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = flag2;
		}
		return flag;
	}

	private static async Task WaitForBrowserInitializedAsync(ChromiumWebBrowser browser)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(10.0);
		while (DateTime.UtcNow < deadline)
		{
			if (browser.IsDisposed)
			{
				throw new InvalidOperationException("3F controlled browser tab was closed.");
			}
			if (browser.IsBrowserInitialized)
			{
				return;
			}
			await Task.Delay(50).ConfigureAwait(continueOnCapturedContext: true);
		}
		throw new TimeoutException("3F background browser tab did not initialize.");
	}

	private static async Task WaitForControlPageReadyAsync(ChromiumWebBrowser browser)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(15.0);
		while (DateTime.UtcNow < deadline)
		{
			if (browser.IsDisposed)
			{
				throw new InvalidOperationException("3F controlled browser tab was closed.");
			}
			string value = browser.GetBrowser()?.MainFrame?.Url;
			if (!browser.IsLoading && IsHttpPage(value))
			{
				return;
			}
			await Task.Delay(100).ConfigureAwait(continueOnCapturedContext: true);
		}
		throw new TimeoutException("3F controlled page is still loading.");
	}

	private static Task<string?> ReadControlUrlAsync(ChromiumWebBrowser browser)
	{
		if (browser.IsDisposed || !browser.IsHandleCreated)
		{
			throw new InvalidOperationException("3F controlled browser tab is unavailable.");
		}
		if (browser.IsBrowserInitialized)
		{
			return Task.FromResult(browser.GetBrowser()?.MainFrame?.Url);
		}
		return Task.FromResult<string>(null);
	}

	private void FindInPage()
	{
		ChromiumWebBrowser chromiumWebBrowser = _active?.Browser;
		if (chromiumWebBrowser != null)
		{
			string text = Interaction.InputBox("Find in page", "3F");
			if (text.Length > 0)
			{
				chromiumWebBrowser.GetBrowser().GetHost().Find(text, forward: true, matchCase: false, findNext: false);
			}
		}
	}

	private void ChangeZoom(double amount)
	{
		IBrowser? browser = _active?.Browser?.GetBrowser();
		IBrowserHost? host = browser?.GetHost();
		if (host == null)
		{
			return;
		}
		host.SetZoomLevel(Math.Clamp(host.GetZoomLevel() + amount, -5.0, 5.0));
	}

	private void SetRuleStatus(string value)
	{
		string value2 = value;
		if (base.IsDisposed || !base.IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				_status.Text = "3F  ·  " + value2;
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private void OnFocusFenseStatusChanged(string value)
	{
		SetRuleStatus($"{value} · page module {FocusFenseResultFilter.LoadedVersion} · {FocusFenseResultFilter.LoadedHash.Substring(0, Math.Min(12, FocusFenseResultFilter.LoadedHash.Length))}");
		string rulesRevision = _rules.RulesRevision;
		if (string.IsNullOrEmpty(rulesRevision))
		{
			return;
		}
		bool revisionChanged = rulesRevision != _lastAppliedFocusFenseRevision;
		if (revisionChanged)
		{
			_lastAppliedFocusFenseRevision = rulesRevision;
		}
		if (base.IsDisposed || !base.IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				RefreshFocusFenseWebSocketPoliciesAsync();
				if (revisionChanged)
				{
					ResumePendingInitialNavigations();
					RefreshOpenPageFiltersAsync();
				}
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private void ResumePendingInitialNavigations()
	{
		if (!_rules.HasSnapshot || base.IsDisposed)
		{
			return;
		}
		MainForm[] array = (((_sharedWindowOwner ?? this) == this) ? new MainForm[1] { this }.Concat(_childWindows.ToArray()).ToArray() : new MainForm[1] { this });
		foreach (MainForm mainForm in array)
		{
			if (mainForm.IsDisposed || mainForm._privateBrowsing != _privateBrowsing || mainForm._focusFenseDnrController != _focusFenseDnrController || !mainForm._rules.HasSnapshot)
			{
				continue;
			}
			BrowserTab[] array2 = mainForm._browserTabs.ToArray();
			foreach (BrowserTab browserTab in array2)
			{
				ChromiumWebBrowser browser = browserTab.Browser;
				string pendingNavigation = browserTab.PendingNavigation;
				if (browserTab.InitialNavigationReady && !string.IsNullOrWhiteSpace(pendingNavigation) && browser != null && !browser.IsDisposed && browser.IsBrowserInitialized)
				{
					mainForm.ResumePendingInitialNavigationAsync(browserTab, browser, pendingNavigation);
				}
			}
		}
	}

	private async Task ResumePendingInitialNavigationAsync(BrowserTab tab, ChromiumWebBrowser browser, string target)
	{
		long navigationVersion = tab.NavigationVersion;
		await _rules.InitialRefreshTask.ConfigureAwait(continueOnCapturedContext: true);
		if (!base.IsDisposed && !browser.IsDisposed && tab.NavigationVersion == navigationVersion && string.Equals(tab.PendingNavigation, target, StringComparison.Ordinal))
		{
			if (!_rules.HasSnapshot)
			{
				SetRuleStatus("FocusFense rules unavailable · navigation held");
				Program.QaLog("pending navigation held because no FocusFense snapshot is available host=" + (Uri.TryCreate(target, UriKind.Absolute, out Uri result) ? result.IdnHost : "invalid"));
			}
			else
			{
				await ApplyDnrBeforeNavigationAsync().ConfigureAwait(continueOnCapturedContext: true);
				if (!base.IsDisposed && !browser.IsDisposed && tab.NavigationVersion == navigationVersion && string.Equals(tab.PendingNavigation, target, StringComparison.Ordinal))
			{
				tab.PendingNavigation = null;
				Program.QaLog("held initial navigation released after FocusFense snapshot revision=" + _rules.RulesRevision + " host=" + (Uri.TryCreate(target, UriKind.Absolute, out Uri result2) ? result2.IdnHost : "invalid"));
				browser.Load(target);
				}
			}
		}
	}

	// The DNR extension only covers WebSockets; page blocking is enforced in-process by
	// FocusFenseNavigationHandler, so a DNR failure must never hold navigation.
	private async Task ApplyDnrBeforeNavigationAsync()
	{
		if (_dnrDegraded)
		{
			return;
		}
		try
		{
			await ApplyFocusFenseDnrPolicyAsync().WaitAsync(TimeSpan.FromSeconds(3.0)).ConfigureAwait(continueOnCapturedContext: true);
		}
		catch (TimeoutException)
		{
			Program.QaLog("FocusFense DNR policy still pending after 3s; navigating with in-process blocking");
		}
	}

	private async Task HealFocusFenseDnrAsync()
	{
		MainForm owner = _sharedWindowOwner ?? this;
		if (owner._dnrHealing || DateTime.UtcNow < owner._dnrHealNotBeforeUtc || !owner._ownsFocusFenseDnrController || owner.IsDisposed)
		{
			return;
		}
		owner._dnrHealing = true;
		try
		{
			int[] delaySeconds = { 2, 10, 30 };
			for (int attempt = 0; attempt < delaySeconds.Length && !owner.IsDisposed; attempt++)
			{
				await Task.Delay(TimeSpan.FromSeconds(delaySeconds[attempt])).ConfigureAwait(continueOnCapturedContext: true);
				if (owner.IsDisposed)
				{
					return;
				}
				// CloseTab closes a window that has no user tab, so only recreate beside one.
				if (!owner._focusFenseDnrController.IsRegistered && owner._browserTabs.Any((BrowserTab item) => !item.AgentOwned))
				{
					Program.QaLog("FocusFense DNR self-heal recreating control tab attempt=" + (attempt + 1));
					owner._focusFenseDnrController.ResetRegistration();
					if (owner._focusFenseDnrTab != null)
					{
						owner.CloseTab(owner._focusFenseDnrTab);
						owner._focusFenseDnrTab = null;
					}
					owner.EnsureFocusFenseDnrControlTab();
				}
				if (await owner.ApplyFocusFenseDnrPolicyAsync().ConfigureAwait(continueOnCapturedContext: true))
				{
					Program.QaLog("FocusFense DNR self-heal succeeded attempt=" + (attempt + 1));
					return;
				}
			}
			owner._dnrHealNotBeforeUtc = DateTime.UtcNow.AddMinutes(10.0);
			Program.QaLog("FocusFense DNR self-heal gave up for 10 minutes; in-process navigation blocking stays active");
		}
		catch (Exception ex)
		{
			Program.QaLog("FocusFense DNR self-heal error type=" + ex.GetType().Name + " message=" + ex.Message);
		}
		finally
		{
			owner._dnrHealing = false;
		}
	}

	private async Task RefreshFocusFenseWebSocketPoliciesAsync()
	{
		if (!(await ApplyFocusFenseDnrPolicyAsync().ConfigureAwait(continueOnCapturedContext: true)))
		{
			SetRuleStatus("FocusFense WebSocket policy refresh failed · pages still filtered in 3F");
		}
		if (_rules.HasSnapshot)
		{
			ResumePendingInitialNavigations();
		}
	}

	private async Task<bool> ApplyFocusFenseDnrPolicyAsync()
	{
		FocusFenseDnrSnapshot snapshot = _rules.CreateFocusFenseDnrSnapshot();
		bool num = await _focusFenseDnrController.ApplyAsync(snapshot, delegate(string detail)
		{
			Program.QaLog("FocusFense DNR policy acknowledged " + detail);
		}).ConfigureAwait(continueOnCapturedContext: true);
		_dnrDegraded = !num;
		if (!num)
		{
			Program.QaLog($"FocusFense DNR policy apply failed revision={snapshot.Revision} rules={snapshot.Rules.Count} reason={_focusFenseDnrController.LastApplyDiagnostic}");
			_ = HealFocusFenseDnrAsync();
		}
		return num;
	}

	private async Task RefreshOpenPageFiltersAsync(bool rollbackInvalidCandidate = false)
	{
		if (base.IsDisposed)
		{
			return;
		}
		foreach (BrowserTab browserTab in _browserTabs)
		{
			ChromiumWebBrowser browser = browserTab.Browser;
			if (browser == null || browser.IsDisposed || !browser.IsBrowserInitialized || !browser.CanExecuteJavascriptInMainFrame)
			{
				continue;
			}
			IFrame frame = browser.GetBrowser()?.MainFrame;
			if (frame == null || !Uri.TryCreate(frame.Url, UriKind.Absolute, out Uri result))
			{
				continue;
			}
			try
			{
				frame.ExecuteJavaScriptAsync("(() => { const s=window.__3fFocusFenseResultFilter; if(s?.dispose) s.dispose(); for(const n of document.querySelectorAll('[data-3f-focusfense-hidden=\"1\"]')) { try { const b=JSON.parse(n.getAttribute('data-3f-focusfense-before')||'[]'); if(b[0]) n.style.setProperty('display',b[0],b[1]); else n.style.removeProperty('display'); } catch(_) {} n.removeAttribute('data-3f-focusfense-hidden'); n.removeAttribute('data-3f-focusfense-before'); } document.querySelectorAll('[data-3f-youtube-stat-exempt=\"1\"]').forEach(n=>n.removeAttribute('data-3f-youtube-stat-exempt')); document.getElementById('threef-youtube-stat-exempt-style')?.remove(); delete window.__3fSetYoutubeBudgetVisibility; delete window.__3fFocusFenseResultFilter; })();", "3f://replace-page-filter-module.js");
			}
			catch (Exception ex) when (ex is InvalidOperationException || ex.Message.Contains("V8Context", StringComparison.Ordinal))
			{
				continue;
			}
			string text = _rules.CreateResultFilterScript(result, _appearance.EnableSearchResultScanning, _appearance.EnableYoutubeFeedScanning, _appearance.HideYoutubeResultsWhenBudgetExceeded);
			if (text == null)
			{
				continue;
			}
			try
			{
				JavascriptResponse applied = await browser.EvaluateScriptAsync(text, "focusfense://3f-result-filter.js", 1);
				JavascriptResponse javascriptResponse = ((!applied.Success) ? null : (await browser.EvaluateScriptAsync("JSON.stringify(window.__3fFocusFenseResultFilter || null)")));
				JavascriptResponse javascriptResponse2 = javascriptResponse;
				if (!applied.Success || javascriptResponse2 == null || !javascriptResponse2.Success || !(javascriptResponse2.Result is string text2) || !text2.Contains("\"moduleVersion\":\"" + FocusFenseResultFilter.LoadedVersion + "\"", StringComparison.Ordinal) || !text2.Contains("\"moduleSha256\":\"" + FocusFenseResultFilter.LoadedHash + "\"", StringComparison.Ordinal))
				{
					Program.QaLog("FocusFense page module apply unconfirmed version=" + FocusFenseResultFilter.LoadedVersion + " message=" + (applied.Message ?? "state/hash mismatch"));
					if (rollbackInvalidCandidate && FocusFenseResultFilter.RollbackLast(out string status, notify: false))
					{
						Program.QaLog("FocusFense page module auto-rollback " + status);
						SetRuleStatus("FocusFense page module rolled back to " + FocusFenseResultFilter.LoadedVersion);
						await RefreshOpenPageFiltersAsync();
						return;
					}
					SetRuleStatus("FocusFense live filter refresh unconfirmed · " + FocusFenseResultFilter.LoadedVersion);
				}
			}
			catch (Exception ex2)
			{
				Program.QaLog("FocusFense page module apply error type=" + ex2.GetType().Name);
				if (rollbackInvalidCandidate && FocusFenseResultFilter.RollbackLast(out string status2, notify: false))
				{
					Program.QaLog("FocusFense page module auto-rollback " + status2);
					SetRuleStatus("FocusFense page module rolled back to " + FocusFenseResultFilter.LoadedVersion);
					await RefreshOpenPageFiltersAsync();
					return;
				}
				SetRuleStatus("FocusFense live filter refresh failed · " + ex2.GetType().Name);
			}
		}
	}

	private void OnFilterModuleFileChanged(object sender, FileSystemEventArgs e)
	{
		QueueFilterModuleReload();
	}

	private void OnFilterModuleFileRenamed(object sender, RenamedEventArgs e)
	{
		QueueFilterModuleReload();
	}

	private void OnTabIntentModuleFileChanged(object sender, FileSystemEventArgs e)
	{
		QueueTabIntentModuleReload();
	}

	private void OnTabIntentModuleFileRenamed(object sender, RenamedEventArgs e)
	{
		QueueTabIntentModuleReload();
	}

	private void OnTabIntentModuleReloaded()
	{
		if (base.IsDisposed || !base.IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (!base.IsDisposed)
				{
					Uri result = default(Uri);
					foreach (BrowserTab browserTab in _browserTabs)
					{
						try
						{
							IFrame frame = browserTab.Browser?.GetBrowser()?.MainFrame;
							bool flag = frame != null && frame.IsValid && Uri.TryCreate(browserTab.Browser?.Address, UriKind.Absolute, out result);
							if (flag)
							{
								bool flag2;
								switch (result.Scheme)
								{
								case "http":
								case "https":
								case "about":
								case "data":
									flag2 = true;
									break;
								default:
									flag2 = false;
									break;
								}
								flag = flag2;
							}
							if (flag)
							{
								ApplyTabIntentModuleAsync(frame, "hot-reload");
							}
						}
						catch (Exception ex2)
						{
							Program.QaLog("BrowserShell tab-intent reapply failed type=" + ex2.GetType().Name);
						}
					}
					Program.QaLog("BrowserShell tab-intent reloaded version=" + BrowserTabIntentModule.LoadedVersion + " sha256=" + BrowserTabIntentModule.LoadedHash);
				}
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private async Task ApplyTabIntentModuleAsync(IFrame frame, string source)
	{
		try
		{
			string script = BrowserTabIntentModule.CreateScript() + "\nwindow.__3fBrowserTabIntent?.moduleId === '3f.browser.tab-intent' && window.__3fBrowserTabIntent?.apiVersion === 1 && typeof window.__3fBrowserTabIntent?.dispose === 'function'";
			JavascriptResponse javascriptResponse = await frame.EvaluateScriptAsync(script, "3f://browser-tab-intent.js").WaitAsync(TimeSpan.FromSeconds(3.0));
			DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(77, 5);
			defaultInterpolatedStringHandler.AppendLiteral("BrowserShell tab-intent module apply source=");
			defaultInterpolatedStringHandler.AppendFormatted(source);
			defaultInterpolatedStringHandler.AppendLiteral(" success=");
			defaultInterpolatedStringHandler.AppendFormatted(javascriptResponse.Success);
			defaultInterpolatedStringHandler.AppendLiteral(" ready=");
			object result = javascriptResponse.Result;
			defaultInterpolatedStringHandler.AppendFormatted(result is bool && (bool)result);
			defaultInterpolatedStringHandler.AppendLiteral(" version=");
			defaultInterpolatedStringHandler.AppendFormatted(BrowserTabIntentModule.LoadedVersion);
			defaultInterpolatedStringHandler.AppendLiteral(" sha256=");
			defaultInterpolatedStringHandler.AppendFormatted(BrowserTabIntentModule.LoadedHash);
			Program.QaLog(defaultInterpolatedStringHandler.ToStringAndClear());
		}
		catch (Exception ex)
		{
			Program.QaLog("BrowserShell tab-intent module apply failed source=" + source + " type=" + ex.GetType().Name);
		}
	}

	private void QueueTabIntentModuleReload()
	{
		if (base.IsDisposed || !base.IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				_tabIntentModuleReloadTimer.Stop();
				_tabIntentModuleReloadTimer.Start();
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private void ReloadTabIntentModule(object? sender, EventArgs e)
	{
		_tabIntentModuleReloadTimer.Stop();
		if (!BrowserTabIntentModule.TryReload(out string status))
		{
			Program.QaLog("BrowserShell tab-intent module unchanged · " + status);
		}
		else if (status.StartsWith("loaded ", StringComparison.Ordinal))
		{
			Program.QaLog("BrowserShell tab-intent module candidate accepted " + status);
		}
	}

	private void OnPageFilterModuleReloaded()
	{
		if (base.IsDisposed || !base.IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				RefreshOpenPageFiltersAsync(rollbackInvalidCandidate: true);
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private void QueueFilterModuleReload()
	{
		if (base.IsDisposed || !base.IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				_filterModuleReloadTimer.Stop();
				_filterModuleReloadTimer.Start();
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private void ReloadFilterModule(object? sender, EventArgs e)
	{
		_filterModuleReloadTimer.Stop();
		if (!FocusFenseResultFilter.TryReload(out string status))
		{
			SetRuleStatus("FocusFense page module unchanged · " + status);
		}
		else if (status.StartsWith("loaded ", StringComparison.Ordinal))
		{
			Program.QaLog("FocusFense page module hot-reloaded " + status);
			SetRuleStatus("FocusFense page module " + FocusFenseResultFilter.LoadedVersion + " loaded");
		}
	}

	private void ApplyTheme()
	{
		if (base.IsDisposed)
		{
			return;
		}
		if (base.InvokeRequired)
		{
			try
			{
				BeginInvoke(ApplyTheme);
				return;
			}
			catch (InvalidOperationException)
			{
				return;
			}
		}
		bool lightOverride = _appearance.NightMode;
		Color canvasColor = lightOverride ? Color.FromArgb(242, 242, 244) : BrowserDesignTokens.Current.Canvas;
		Color surfaceColor = lightOverride ? Color.FromArgb(255, 255, 255) : BrowserDesignTokens.Current.Surface;
		Color raisedColor = lightOverride ? Color.FromArgb(255, 255, 255) : BrowserDesignTokens.Current.Raised;
		Color textColor = lightOverride ? Color.FromArgb(24, 24, 27) : BrowserDesignTokens.Current.Text;
		Color hoverColor = lightOverride ? Color.FromArgb(228, 228, 232) : Color.FromArgb(52, 52, 58);
		Color borderColor = lightOverride ? Color.FromArgb(212, 212, 218) : BrowserDesignTokens.Current.Border;
		BackColor = canvasColor;
		ForeColor = textColor;
		Font = new Font(BrowserDesignTokens.Current.FontFamily, BrowserDesignTokens.Current.FontSize);
		_layout.BackColor = canvasColor;
		_toolbar.BackColor = canvasColor;
		_addressFrame.BackColor = raisedColor;
		_addressFrame.BorderColor = borderColor;
		_address.BackColor = raisedColor;
		_address.ForeColor = textColor;
		_bookmarks.BackColor = canvasColor;
		_tabs.BackColor = canvasColor;
		if (_tabRow != null && !_tabRow.IsDisposed)
		{
			_tabRow.BackColor = canvasColor;
		}
		_newTabButton.ForeColor = textColor;
		_newTabButton.FlatAppearance.MouseOverBackColor = hoverColor;
		foreach (Button wbtn in new[] { _minimizeWindowButton, _maximizeWindowButton, _closeWindowButton })
		{
			if (!wbtn.IsDisposed)
			{
				wbtn.ForeColor = textColor;
				wbtn.FlatAppearance.MouseOverBackColor = (wbtn == _closeWindowButton) ? Color.FromArgb(196, 43, 28) : hoverColor;
			}
		}
		if (_nightModeButton != null && !_nightModeButton.IsDisposed)
		{
			_nightModeButton.Text = lightOverride ? "🌙" : "☀";
			_nightModeButton.ForeColor = textColor;
		}
		foreach (Control c in _toolbar.Controls)
		{
			if (c is Button btn)
			{
				btn.ForeColor = textColor;
				btn.FlatAppearance.MouseOverBackColor = hoverColor;
			}
		}
		foreach (Control c in _bookmarks.Controls)
		{
			if (c is LinkLabel link)
			{
				link.LinkColor = textColor;
				link.VisitedLinkColor = textColor;
				link.ActiveLinkColor = BrowserDesignTokens.Current.Accent;
			}
			else if (c is Button bbtn)
			{
				bbtn.ForeColor = textColor;
				bbtn.FlatAppearance.MouseOverBackColor = hoverColor;
			}
		}
		foreach (Control lc in _layout.Controls)
		{
			if (lc is FlowLayoutPanel rail && rail != _tabs && rail != _bookmarks && rail != _windowControls)
			{
				rail.BackColor = canvasColor;
				foreach (Control rc in rail.Controls)
				{
					if (rc is Button rbtn)
					{
						rbtn.ForeColor = textColor;
						rbtn.FlatAppearance.MouseOverBackColor = hoverColor;
					}
				}
			}
		}
		foreach (BrowserTab browserTab in _browserTabs)
		{
			RefreshTabLabel(browserTab);
		}
		Invalidate(invalidateChildren: true);
	}

	private void ToggleNightMode()
	{
		_appearance = _appearance with { NightMode = !_appearance.NightMode };
		try
		{
			AppearanceSettingsStore.Save(_dataRoot, _appearance);
		}
		catch
		{
		}
		ApplyTheme();
		ApplyNightModeToAllBrowsers();
	}

	private void ApplyNightModeToAllBrowsers()
	{
		foreach (BrowserTab tab in _browserTabs.ToArray())
		{
			if (tab.Browser != null && !tab.Browser.IsDisposed && tab.Browser.IsBrowserInitialized)
			{
				_ = ApplyNightModeToBrowserAsync(tab.Browser);
			}
		}
		if (_aiAsideBrowser != null && !_aiAsideBrowser.IsDisposed && _aiAsideBrowser.IsBrowserInitialized)
		{
			_ = ApplyNightModeToBrowserAsync(_aiAsideBrowser);
		}
	}

	private static void SetEmulatedColorScheme(ChromiumWebBrowser browser, bool dark)
	{
		try
		{
			IBrowserHost? host = browser.GetBrowser()?.GetHost();
			if (host != null)
			{
				Dictionary<string, object> paramsDict = new Dictionary<string, object>
				{
					["media"] = string.Empty,
					["features"] = new object[]
					{
						new Dictionary<string, object>
						{
							["name"] = "prefers-color-scheme",
							["value"] = dark ? "dark" : "light"
						}
					}
				};
				host.ExecuteDevToolsMethod(0, "Emulation.setEmulatedMedia", paramsDict);
			}
		}
		catch
		{
		}
	}

	private async Task ApplyNightModeToBrowserAsync(ChromiumWebBrowser browser)
	{
		if (base.IsDisposed || browser.IsDisposed || !browser.IsBrowserInitialized)
		{
			return;
		}
		bool night = _appearance.NightMode;
		SetEmulatedColorScheme(browser, night);
		if (night)
		{
			await Task.Delay(150).ConfigureAwait(true);
		}
		if (base.IsDisposed || browser.IsDisposed || !browser.CanExecuteJavascriptInMainFrame)
		{
			return;
		}
		string script = night
			? @"(() => {
  const cleanupThreefNight = () => {
    document.getElementById('threef-night-mode-style')?.remove();
    if (window.__3fNightObserver) { window.__3fNightObserver.disconnect(); delete window.__3fNightObserver; }
    document.querySelectorAll('[data-threef-night-bg]').forEach(el => { el.style.removeProperty('background-color'); delete el.dataset.threefNightBg; });
    document.querySelectorAll('[data-threef-night-fg]').forEach(el => { el.style.removeProperty('color'); delete el.dataset.threefNightFg; });
    document.querySelectorAll('[data-threef-night-icon]').forEach(el => { el.style.removeProperty('filter'); delete el.dataset.threefNightIcon; });
  };
  const host = location.hostname.toLowerCase();
  const isYoutube = /(^|\.)youtube\.com$/.test(host);
  const isChatGpt = /(^|\.)(chatgpt\.com|chat\.openai\.com)$/.test(host);
  const isNativeDarkSite = isYoutube || isChatGpt || /(^|\.)(claude\.ai|gemini\.google\.com|github\.com)$/.test(host);
  if (isNativeDarkSite) {
    cleanupThreefNight();
    if (isYoutube) document.documentElement.setAttribute('dark', '');
    if (isChatGpt) {
      document.documentElement.classList.add('dark');
      document.documentElement.classList.remove('light');
      document.documentElement.style.colorScheme = 'dark';
    }
    return;
  }
  const parseRgb = (str) => {
    const m = String(str || '').match(/rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)(?:\s*,\s*([\d.]+))?\s*\)/i);
    if (!m) return null;
    const a = m[4] === undefined ? 1 : parseFloat(m[4]);
    return { r: +m[1], g: +m[2], b: +m[3], a };
  };
  const lum = (c) => (0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b) / 255;
  const isNeutralLight = (c) => c && c.a > 0.25 && c.r > 195 && c.g > 195 && c.b > 195 && (Math.max(c.r, c.g, c.b) - Math.min(c.r, c.g, c.b)) < 38;
  const isNeutralDark = (c) => c && c.a > 0.25 && c.r < 95 && c.g < 95 && c.b < 95 && (Math.max(c.r, c.g, c.b) - Math.min(c.r, c.g, c.b)) < 38;
  const bodyBg = parseRgb(getComputedStyle(document.body || document.documentElement).backgroundColor);
  const htmlBg = parseRgb(getComputedStyle(document.documentElement).backgroundColor);
  const effectiveBg = (bodyBg && bodyBg.a > 0.2) ? bodyBg : htmlBg;
  const alreadyDark = (effectiveBg && effectiveBg.a > 0.2 && lum(effectiveBg) < 0.35)
    || document.documentElement.classList.contains('dark')
    || document.documentElement.getAttribute('data-theme') === 'dark'
    || getComputedStyle(document.documentElement).colorScheme === 'dark';
  const isDocsSuite = /(^|\.)docs\.google\.com$/i.test(location.hostname);
  if (alreadyDark && !isDocsSuite) {
    cleanupThreefNight();
    return;
  }
  if (!document.getElementById('threef-night-mode-style')) {
    const st = document.createElement('style');
    st.id = 'threef-night-mode-style';
    st.textContent = `
      :root { color-scheme: dark !important; }
      html, body { background-color: #16151d !important; color: #e8e4f0 !important; }
      img, picture, video, canvas, svg, [role='img'] { filter: none !important; }
      ${isDocsSuite ? `
        #waffle-grid-container canvas,
        .grid-container canvas,
        .kix-canvas-tile-content,
        .punch-viewer-content canvas {
          filter: invert(0.90) hue-rotate(180deg) contrast(0.95) !important;
        }
        .docs-icon-img,
        .goog-toolbar-button .docs-icon-img-container,
        .goog-toolbar-menu-button .docs-icon-img-container {
          filter: brightness(0) invert(0.88) !important;
        }
        .docs-titlebar-badges .docs-icon-img,
        .docs-gm-app-switcher .docs-icon-img {
          filter: none !important;
        }
      ` : ''}
    `;
    (document.head || document.documentElement).appendChild(st);
  }
  const isDarkMonochromeSvg = (svg) => {
    const shapes = svg.querySelectorAll('path,rect,circle,polygon,polyline,line');
    if (shapes.length === 0 || shapes.length > 24) return false;
    let hasDark = false;
    for (const sh of shapes) {
      const cs = getComputedStyle(sh);
      const f = parseRgb(cs.fill);
      const s = parseRgb(cs.stroke);
      for (const c of [f, s]) {
        if (!c || c.a < 0.2) continue;
        const chroma = Math.max(c.r, c.g, c.b) - Math.min(c.r, c.g, c.b);
        if (chroma >= 35) return false;
        if (lum(c) < 0.42) hasDark = true;
      }
    }
    if (hasDark) return true;
    const svgColor = parseRgb(getComputedStyle(svg).color);
    if (svgColor && svgColor.a > 0.2 && (Math.max(svgColor.r, svgColor.g, svgColor.b) - Math.min(svgColor.r, svgColor.g, svgColor.b)) < 35 && lum(svgColor) < 0.42) {
      return true;
    }
    return false;
  };
  const processNode = (el) => {
    if (!(el instanceof Element)) return;
    if (el.tagName === 'SVG' || el instanceof SVGElement) {
      const rect = el.getBoundingClientRect();
      if (rect.width > 0 && rect.width <= 48 && rect.height > 0 && rect.height <= 48 && isDarkMonochromeSvg(el)) {
        el.dataset.threefNightIcon = '1';
        el.style.setProperty('filter', 'brightness(0) invert(0.9)', 'important');
      }
      return;
    }
    if (el.matches('img,picture,video,canvas,[role=""img""],script,style,link')) return;
    const cs = getComputedStyle(el);
    const bg = parseRgb(cs.backgroundColor);
    if (isNeutralLight(bg)) {
      el.dataset.threefNightBg = '1';
      el.style.setProperty('background-color', el.matches('input,textarea,select,button') ? '#262433' : '#1e1d28', 'important');
    }
    const fg = parseRgb(cs.color);
    if (isNeutralDark(fg)) {
      el.dataset.threefNightFg = '1';
      el.style.setProperty('color', '#e8e4f0', 'important');
    }
    const bc = parseRgb(cs.borderTopColor);
    if (isNeutralLight(bc)) {
      el.style.setProperty('border-color', '#343045', 'important');
    }
  };
  const scan = () => {
    const nodes = document.querySelectorAll('body,main,header,nav,aside,footer,section,article,div,table,tr,td,th,ul,ol,li,form,input,textarea,select,button,p,span,h1,h2,h3,h4,h5,h6,a,label,svg');
    for (let i = 0; i < nodes.length && i < 3000; i++) processNode(nodes[i]);
  };
  scan();
  if (!window.__3fNightObserver) {
    let t = null;
    window.__3fNightObserver = new MutationObserver(() => {
      clearTimeout(t);
      t = setTimeout(scan, 180);
    });
    window.__3fNightObserver.observe(document.documentElement, { childList: true, subtree: true });
  }
})();"
			: @"(() => {
  document.getElementById('threef-night-mode-style')?.remove();
  if (window.__3fNightObserver) { window.__3fNightObserver.disconnect(); delete window.__3fNightObserver; }
  document.querySelectorAll('[data-threef-night-bg]').forEach(el => { el.style.removeProperty('background-color'); delete el.dataset.threefNightBg; });
  document.querySelectorAll('[data-threef-night-fg]').forEach(el => { el.style.removeProperty('color'); delete el.dataset.threefNightFg; });
  document.querySelectorAll('[data-threef-night-icon]').forEach(el => { el.style.removeProperty('filter'); delete el.dataset.threefNightIcon; });
})();";
		try
		{
			browser.ExecuteScriptAsync(script, "3f://night-mode.js");
		}
		catch
		{
		}
	}

	private void RefreshTabLabel(BrowserTab tab)
	{
		if (!tab.Button.IsDisposed)
		{
			tab.Button.Text = tab.Title;
			bool flag = tab == _active;
			bool lightOverride = _appearance.NightMode;
			Color surface = lightOverride ? Color.FromArgb(255, 255, 255) : BrowserDesignTokens.Current.Surface;
			Color text = lightOverride ? Color.FromArgb(24, 24, 27) : BrowserDesignTokens.Current.Text;
			tab.Button.BackColor = (flag ? surface : Color.Transparent);
			tab.Button.ForeColor = text;
			tab.Button.FlatAppearance.BorderSize = (flag ? 1 : 0);
			tab.Button.FlatAppearance.BorderColor = BrowserDesignTokens.Current.Accent;
			foreach (Control child in tab.Button.Controls)
			{
				child.ForeColor = text;
			}
		}
	}

	private void AddGlyph(Control parent, string glyph, string tip, Action action)
	{
		Action action2 = action;
		Button button = IconButton(glyph, tip);
		button.Dock = DockStyle.None;
		button.Width = 36;
		button.Height = 38;
		button.Margin = new Padding(0, 0, 0, 5);
		button.Click += delegate
		{
			action2();
		};
		parent.Controls.Add(button);
	}

	private Button IconButton(string glyph, string tip)
	{
		Button button = new Button
		{
			Text = glyph,
			Dock = DockStyle.Fill,
			FlatStyle = FlatStyle.Flat,
			Font = new Font("Segoe UI Symbol", 12.5f),
			TextAlign = ContentAlignment.MiddleCenter,
			Padding = new Padding(0),
			ForeColor = _appearance.NightMode ? Color.FromArgb(24, 24, 27) : BrowserDesignTokens.Current.Text,
			BackColor = Color.Transparent,
			Margin = new Padding(0),
			Cursor = Cursors.Hand
		};
		button.FlatAppearance.BorderSize = 0;
		button.FlatAppearance.MouseOverBackColor = _appearance.NightMode ? Color.FromArgb(228, 228, 232) : Color.FromArgb(52, 52, 58);
		new ToolTip().SetToolTip(button, tip);
		return button;
	}

	private Control Bookmark(string title, string url)
	{
		string url2 = url;
		LinkLabel linkLabel = new LinkLabel();
		linkLabel.Text = title;
		linkLabel.AutoSize = true;
		linkLabel.LinkBehavior = LinkBehavior.NeverUnderline;
		linkLabel.Margin = new Padding(6, 5, 15, 2);
		linkLabel.Font = new Font(BrowserDesignTokens.Current.FontFamily, 9.5f);
		linkLabel.LinkColor = _appearance.NightMode ? Color.FromArgb(24, 24, 27) : BrowserDesignTokens.Current.Text;
		linkLabel.ActiveLinkColor = BrowserDesignTokens.Current.Accent;
		linkLabel.Click += delegate
		{
			Navigate(url2);
		};
		return linkLabel;
	}

	private void Navigate(string url)
	{
		BrowserTab active = _active;
		if (active != null)
		{
			NavigateTab(active, url);
		}
		else
		{
			AddTab(url);
		}
	}

	private void NavigateBackActive()
	{
		ChromiumWebBrowser? browser = _active?.Browser;
		if (browser == null || browser.IsDisposed || !browser.IsBrowserInitialized)
		{
			return;
		}
		IBrowser? core = browser.GetBrowser();
		if (core != null && core.CanGoBack)
		{
			core.GoBack();
			return;
		}
		try
		{
			browser.ExecuteScriptAsync("window.history.back();");
		}
		catch
		{
		}
	}

	private void NavigateForwardActive()
	{
		ChromiumWebBrowser? browser = _active?.Browser;
		if (browser == null || browser.IsDisposed || !browser.IsBrowserInitialized)
		{
			return;
		}
		IBrowser? core = browser.GetBrowser();
		if (core != null && core.CanGoForward)
		{
			core.GoForward();
			return;
		}
		try
		{
			browser.ExecuteScriptAsync("window.history.forward();");
		}
		catch
		{
		}
	}

	private void OpenLinkInNewWindow(string url)
	{
		if (!_backgroundQaMode || _qaAllowNewWindowCreation)
		{
			MainForm mainForm = _sharedWindowOwner ?? this;
			string dataRoot = mainForm._dataRoot;
			BrowserAppearance appearance = mainForm._appearance;
			FocusFenseRuleAdapter rules = mainForm._rules;
			BrowserDesignTokens theme = mainForm._theme;
			MainForm sharedWindowOwner = mainForm;
			MainForm mainForm2 = new MainForm(dataRoot, appearance, rules, theme, enableOnlyChatBridgeForQa: false, url, _backgroundQaMode, sharedWindowOwner, enableSessionPersistenceForQa: false, dailyYoutubeBudgetQa: false, null, null, youtubeAccountSyncSmoke: false, _qaAllowNewWindowCreation, _privateBrowsing);
			mainForm2.Show();
			if (!_backgroundQaMode)
			{
				mainForm2.Activate();
			}
		}
	}

	private void OpenNewBrowserWindow()
	{
		if (!_backgroundQaMode || _qaAllowNewWindowCreation)
		{
			MainForm mainForm = _sharedWindowOwner ?? this;
			string dataRoot = mainForm._dataRoot;
			BrowserAppearance appearance = mainForm._appearance;
			FocusFenseRuleAdapter rules = mainForm._rules;
			BrowserDesignTokens theme = mainForm._theme;
			MainForm sharedWindowOwner = mainForm;
			MainForm mainForm2 = new MainForm(dataRoot, appearance, rules, theme, enableOnlyChatBridgeForQa: false, null, _backgroundQaMode, sharedWindowOwner, _sessionPersistenceEnabled, dailyYoutubeBudgetQa: false, null, null, youtubeAccountSyncSmoke: false, _qaAllowNewWindowCreation);
			mainForm2.Show();
			if (!_backgroundQaMode)
			{
				mainForm2.Activate();
			}
		}
	}

	private void OpenPrivateBrowserWindow()
	{
		if (_backgroundQaMode && !_qaAllowNewWindowCreation)
		{
			return;
		}
		if (!_backgroundQaMode)
		{
			SetRuleStatus("Private window unavailable · FocusFense context protection missing");
			Program.QaLog("private window launch rejected; isolated CEF context cannot acknowledge FocusFense DNR policy");
			return;
		}
		MainForm mainForm = _sharedWindowOwner ?? this;
		string dataRoot = mainForm._dataRoot;
		BrowserAppearance appearance = mainForm._appearance;
		FocusFenseRuleAdapter rules = mainForm._rules;
		BrowserDesignTokens theme = mainForm._theme;
		MainForm sharedWindowOwner = mainForm;
		MainForm mainForm2 = new MainForm(dataRoot, appearance, rules, theme, enableOnlyChatBridgeForQa: false, null, _backgroundQaMode, sharedWindowOwner, _sessionPersistenceEnabled, dailyYoutubeBudgetQa: false, null, null, youtubeAccountSyncSmoke: false, _qaAllowNewWindowCreation, privateBrowsing: true);
		mainForm2.Text = "3F Browser · Private";
		mainForm2.Show();
		if (!_backgroundQaMode)
		{
			mainForm2.Activate();
		}
		Program.QaLog($"private browser window opened requestContextCachePathEmpty={mainForm2._privateRequestContext?.CachePath == string.Empty} sessionPersistence={mainForm2._sessionPersistenceEnabled}");
	}

	protected override void OnActivated(EventArgs e)
	{
		base.OnActivated(e);
		if (_sessionPersistenceEnabled && !_privateBrowsing)
		{
			BrowserWindowSessionStore.SetActiveWindow(_dataRoot, _windowSessionId);
		}
	}

	private void OnCefBrowserBeforeClose(int browserId)
	{
		if (!_cefCloseDeferralStarted || base.IsDisposed || !base.IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (_cefClosePendingBrowserIds.Remove(browserId))
				{
					Program.QaLog($"CEF deferred-close callback received id={browserId} pending={_cefClosePendingBrowserIds.Count}");
				}
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private async Task RequestCefCloseAndContinueAsync(IBrowser[] targets)
	{
		IBrowser[] targets2 = targets;
		try
		{
			await Cef.UIThreadTaskFactory.StartNew(delegate
			{
				IBrowser[] array = targets2;
				foreach (IBrowser browser in array)
				{
					if (!browser.IsDisposed)
					{
						try
						{
							browser.GetHost()?.CloseBrowser(forceClose: false);
						}
						catch (ObjectDisposedException)
						{
						}
						catch (InvalidOperationException)
						{
						}
					}
				}
			});
		}
		catch (Exception ex)
		{
			Program.QaLog("CEF deferred-close request failed type=" + ex.GetType().Name);
			RestoreAfterCefCloseTimeout("Browser close could not be requested · try closing again");
			return;
		}
		DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(15.0);
		while (!base.IsDisposed && _cefClosePendingBrowserIds.Count > 0 && DateTimeOffset.UtcNow < deadline)
		{
			await Task.Delay(50);
		}
		if (!base.IsDisposed)
		{
			if (_cefClosePendingBrowserIds.Count > 0)
			{
				int count = _cefClosePendingBrowserIds.Count;
				Program.QaLog($"CEF deferred-close timed out pending={count}; form and browser controls remain open");
				RestoreAfterCefCloseTimeout($"Browser close still waiting for {count} CEF callback(s) · try closing again");
			}
			else
			{
				_cefCloseDeferralCompleted = true;
				Program.QaLog("CEF deferred-close drained all browser callbacks; closing form");
				Close();
			}
		}
	}

	private void RestoreAfterCefCloseTimeout(string message)
	{
		_cefCloseDeferralStarted = false;
		_cefCloseDeferralCompleted = false;
		_cefClosePendingBrowserIds.Clear();
		base.Enabled = true;
		if (!base.IsDisposed && base.IsHandleCreated)
		{
			SetRuleStatus(message);
		}
	}

	protected override void OnFormClosing(FormClosingEventArgs e)
	{
		Program.QaLog($"main form closing reason={e.CloseReason} stack={Environment.StackTrace}");
		MainForm mainForm = _sharedWindowOwner ?? this;
		if (_ownsSharedServices && !_applicationShutdownRequested && !_closingWindowIndividually && _childWindows.Count > 0)
		{
			SaveAllOpenWindowSessions();
			_applicationShutdownRequested = true;
			MainForm[] array = _childWindows.ToArray();
			foreach (MainForm obj in array)
			{
				obj._applicationShutdownRequested = true;
				obj.Close();
			}
		}
		if (!_privateBrowsing)
		{
			if (_closingWindowIndividually || (!_ownsSharedServices && !mainForm._applicationShutdownRequested))
			{
				RemoveSessionWindow();
			}
			else
			{
				SaveSessionSnapshot();
			}
		}
		base.OnFormClosing(e);
		if (e.Cancel)
		{
			return;
		}
		if (!_cefCloseDeferralCompleted && !_cefCloseDeferralStarted)
		{
			IBrowser[] array2 = (from tab in _browserTabs
				select tab.Browser into browser
				where browser != null && !browser.IsDisposed && browser.IsBrowserInitialized
				select browser.GetBrowser() into browser
				where browser != null && !browser.IsDisposed
				select browser).Cast<IBrowser>().DistinctBy((IBrowser browser) => browser.Identifier).ToArray();
			if (array2.Length != 0)
			{
				e.Cancel = true;
				_cefCloseDeferralStarted = true;
				_cefClosePendingBrowserIds.Clear();
				IBrowser[] array3 = array2;
				foreach (IBrowser browser2 in array3)
				{
					_cefClosePendingBrowserIds.Add(browser2.Identifier);
				}
				base.Enabled = false;
				SetRuleStatus("Closing browser pages safely…");
				Program.QaLog($"CEF deferred-close started browsers={array2.Length}; window close postponed until OnBeforeClose callbacks");
				RequestCefCloseAndContinueAsync(array2);
				return;
			}
		}
		if (!_ownsSharedServices || _applicationShutdownRequested || !_closingWindowIndividually || _childWindows.Count <= 0)
		{
			return;
		}
		e.Cancel = true;
		_hiddenCoordinator = true;
		Hide();
		BrowserTab[] array4 = _browserTabs.Where((BrowserTab item) => !item.AgentOwned).ToArray();
		foreach (BrowserTab browserTab in array4)
		{
			_browserTabs.Remove(browserTab);
			_tabs.Controls.Remove(browserTab.Button);
			ChromiumWebBrowser browser3 = browserTab.Browser;
			if (browser3 != null && _sitePermissionHandlers.Remove(browser3, out SitePermissionHandler value))
			{
				value.Dispose();
			}
			browserTab.Browser?.Dispose();
			browserTab.Surface.Dispose();
			browserTab.Button.Dispose();
		}
		_active = null;
		_sessionSaveTimer.Stop();
		Program.QaLog($"root browser window closed individually; shared coordinator hidden childWindows={_childWindows.Count}");
	}

	protected override void OnFormClosed(FormClosedEventArgs e)
	{
		Program.QaLog($"main form closed reason={e.CloseReason}");
		if (!_ownsSharedServices)
		{
			MainForm sharedWindowOwner = _sharedWindowOwner;
			sharedWindowOwner?._childWindows.Remove(this);
			if (sharedWindowOwner != null && sharedWindowOwner._hiddenCoordinator && !sharedWindowOwner._applicationShutdownRequested && sharedWindowOwner._childWindows.Count == 0)
			{
				sharedWindowOwner._applicationShutdownRequested = true;
				sharedWindowOwner.Close();
			}
		}
		_filterModuleWatcher.EnableRaisingEvents = false;
		_filterModuleWatcher.Changed -= OnFilterModuleFileChanged;
		_filterModuleWatcher.Created -= OnFilterModuleFileChanged;
		_filterModuleWatcher.Renamed -= OnFilterModuleFileRenamed;
		_filterModuleWatcher.Dispose();
		FocusFenseResultFilter.ModuleReloaded -= OnPageFilterModuleReloaded;
		_filterModuleReloadTimer.Stop();
		_filterModuleReloadTimer.Dispose();
		_tabIntentModuleWatcher.EnableRaisingEvents = false;
		_tabIntentModuleWatcher.Changed -= OnTabIntentModuleFileChanged;
		_tabIntentModuleWatcher.Created -= OnTabIntentModuleFileChanged;
		_tabIntentModuleWatcher.Renamed -= OnTabIntentModuleFileRenamed;
		_tabIntentModuleWatcher.Dispose();
		BrowserTabIntentModule.ModuleReloaded -= OnTabIntentModuleReloaded;
		_tabIntentModuleReloadTimer.Stop();
		_tabIntentModuleReloadTimer.Dispose();
		_sessionSaveTimer.Stop();
		_sessionSaveTimer.Dispose();
		_sharedBudgetSyncTimer.Stop();
		_sharedBudgetSyncTimer.Dispose();
		_theme.ThemeChanged -= ApplyTheme;
		_rules.StatusChanged -= OnFocusFenseStatusChanged;
		_controlServer.StatusChanged -= SetRuleStatus;
		if (_ownsSharedServices)
		{
			_controlServer.Dispose();
			_youtubeBudgetSync.Dispose();
			_webtoonBudgetSync.Dispose();
		}
		if (_ownsFocusFenseDnrController)
		{
			_focusFenseDnrController.Dispose();
		}
		foreach (SitePermissionHandler value in _sitePermissionHandlers.Values)
		{
			value.Dispose();
		}
		_sitePermissionHandlers.Clear();
		BrowserTab[] array = _browserTabs.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			array[i].Browser?.Dispose();
		}
		_privateRequestContext?.Dispose();
		base.OnFormClosed(e);
	}

	private string _lastBlockedNotifyHost = string.Empty;
	private DateTime _lastBlockedNotifyUtc = DateTime.MinValue;
	private Label? _blockedBannerLabel;
	private System.Windows.Forms.Timer? _blockedBannerTimer;
	private NotifyIcon? _blockedNotifyIcon;

	private void ReportBlocked(string host)
	{
		string host2 = host;
		if (base.IsDisposed || !base.IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				_status.Text = "FocusFense blocked " + host2 + " · rules " + _rules.RulesRevision;
				DateTime now = DateTime.UtcNow;
				if (string.Equals(_lastBlockedNotifyHost, host2, StringComparison.OrdinalIgnoreCase) &&
					(now - _lastBlockedNotifyUtc).TotalSeconds < 3.0)
				{
					return;
				}
				_lastBlockedNotifyHost = host2;
				_lastBlockedNotifyUtc = now;
				ShowBlockedAlert(host2);
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private void ShowBlockedAlert(string host)
	{
		if (base.IsDisposed || _backgroundQaMode)
		{
			return;
		}
		string msg = $"🚫 사이트 차단됨: {host} (FocusFense 규칙)";
		if (_blockedBannerLabel == null)
		{
			_blockedBannerLabel = new Label
			{
				AutoSize = false,
				Height = 36,
				TextAlign = ContentAlignment.MiddleCenter,
				BackColor = Color.FromArgb(148, 42, 34),
				ForeColor = Color.FromArgb(245, 239, 230),
				Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
				Padding = new Padding(12, 0, 12, 0),
				Visible = false,
				Cursor = Cursors.Hand
			};
			_blockedBannerLabel.Click += delegate
			{
				if (_blockedBannerLabel != null)
				{
					_blockedBannerLabel.Visible = false;
				}
			};
			Controls.Add(_blockedBannerLabel);
		}
		_blockedBannerLabel.Text = msg;
		int bannerWidth = Math.Clamp(ClientSize.Width - 48, 280, 680);
		_blockedBannerLabel.Bounds = new Rectangle((ClientSize.Width - bannerWidth) / 2, 92, bannerWidth, 36);
		_blockedBannerLabel.Visible = true;
		_blockedBannerLabel.BringToFront();

		if (_blockedBannerTimer == null)
		{
			_blockedBannerTimer = new System.Windows.Forms.Timer { Interval = 6000 };
			_blockedBannerTimer.Tick += delegate
			{
				_blockedBannerTimer?.Stop();
				if (_blockedBannerLabel != null && !_blockedBannerLabel.IsDisposed)
				{
					_blockedBannerLabel.Visible = false;
				}
			};
		}
		_blockedBannerTimer.Stop();
		_blockedBannerTimer.Start();

		try
		{
			if (_blockedNotifyIcon == null)
			{
				_blockedNotifyIcon = new NotifyIcon
				{
					Icon = Icon ?? SystemIcons.Warning,
					Visible = true,
					Text = "3F Browser"
				};
				FormClosed += delegate
				{
					if (_blockedNotifyIcon != null)
					{
						_blockedNotifyIcon.Visible = false;
						_blockedNotifyIcon.Dispose();
						_blockedNotifyIcon = null;
					}
					_blockedBannerTimer?.Dispose();
					_blockedBannerTimer = null;
				};
			}
			_blockedNotifyIcon.ShowBalloonTip(4000, "3F Browser · 사이트 차단 알림", $"{host} 사이트가 FocusFense 규칙에 의해 차단되었습니다.", ToolTipIcon.Warning);
		}
		catch
		{
		}
	}
}
