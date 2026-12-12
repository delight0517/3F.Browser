using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Text;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using CefSharp;

namespace _3F.Browser.Modules.BrowserShell;

internal static class DedicatedPopupHostRegistry
{
	private static readonly ConcurrentQueue<DedicatedPopupForm> StandbyPool = new();
	private static readonly ConcurrentDictionary<int, DedicatedPopupForm> ActiveByBrowserId = new();
	private static readonly ConcurrentDictionary<int, DedicatedPopupForm> ActiveMediaByForm = new();
	private static readonly ConditionalWeakTable<Form, object> HookedOwners = new();
	private static Form? _primaryOwner;
	private static int _warmupScheduled;

	internal static void AttachOwnerFromCurrentThread()
	{
		try
		{
			foreach (Form openForm in Application.OpenForms)
			{
				if (openForm is DedicatedPopupForm || openForm.IsDisposed || !openForm.IsHandleCreated || !openForm.ShowInTaskbar)
				{
					continue;
				}
				AttachOwner(openForm);
				break;
			}
		}
		catch
		{
		}
	}

	internal static void AttachOwner(Form owner)
	{
		if (owner.IsDisposed)
		{
			return;
		}
		if (!HookedOwners.TryGetValue(owner, out _))
		{
			HookedOwners.Add(owner, new object());
			owner.FormClosing += (_, _) => DetachOwner(owner);
		}
		_primaryOwner ??= owner;
		EnsureStandby(owner);
	}

	internal static void DetachOwner(Form owner)
	{
		if (ReferenceEquals(_primaryOwner, owner))
		{
			_primaryOwner = null;
		}
		while (StandbyPool.TryDequeue(out DedicatedPopupForm? queued))
		{
			try
			{
				if (!queued.IsDisposed)
				{
					queued.DisposeFromOwner();
				}
			}
			catch
			{
			}
		}
		foreach (var kv in ActiveByBrowserId)
		{
			if (ReferenceEquals(kv.Value.OwnerShell, owner))
			{
				kv.Value.RequestCloseFromCef();
			}
		}
		foreach (var kv in ActiveMediaByForm)
		{
			if (ReferenceEquals(kv.Value.OwnerShell, owner))
			{
				kv.Value.RequestCloseFromCef();
			}
		}
	}

	internal static void RegisterMediaPopup(DedicatedPopupForm form)
	{
		ActiveMediaByForm[RuntimeHelpers.GetHashCode(form)] = form;
	}

	internal static void UnregisterMediaPopup(DedicatedPopupForm form)
	{
		ActiveMediaByForm.TryRemove(RuntimeHelpers.GetHashCode(form), out _);
	}

	internal static void EnsureStandby(Form? owner = null)
	{
		Form? target = owner ?? _primaryOwner;
		if (target == null || target.IsDisposed || !target.IsHandleCreated)
		{
			return;
		}
		if (!StandbyPool.IsEmpty)
		{
			return;
		}
		if (Interlocked.CompareExchange(ref _warmupScheduled, 1, 0) != 0)
		{
			return;
		}
		try
		{
			target.BeginInvoke(delegate
			{
				try
				{
					if (!target.IsDisposed && target.IsHandleCreated && StandbyPool.IsEmpty)
					{
						var form = new DedicatedPopupForm(target);
						StandbyPool.Enqueue(form);
						Program.QaLog($"3F dedicated popup standby warmed viewport=0x{form.ViewportHandle:X}");
					}
				}
				catch (Exception ex)
				{
					Program.QaLog($"3F dedicated popup warmup failed type={ex.GetType().Name} msg={ex.Message}");
				}
				finally
				{
					Interlocked.Exchange(ref _warmupScheduled, 0);
				}
			});
		}
		catch
		{
			Interlocked.Exchange(ref _warmupScheduled, 0);
		}
	}

	internal static bool TryAcquireStandby(out DedicatedPopupForm? form, out nint viewportHandle)
	{
		while (StandbyPool.TryDequeue(out DedicatedPopupForm? candidate))
		{
			if (!candidate.IsDisposed && candidate.ViewportHandle != 0)
			{
				form = candidate;
				viewportHandle = candidate.ViewportHandle;
				EnsureStandby();
				return true;
			}
		}
		form = null;
		viewportHandle = 0;
		EnsureStandby();
		return false;
	}

	internal static bool TryAcquireOrCreateMediaForm(out DedicatedPopupForm? form)
	{
		if (TryAcquireStandby(out DedicatedPopupForm? existing, out _) && existing != null && !existing.IsDisposed)
		{
			form = existing;
			return true;
		}
		Form? target = _primaryOwner;
		if (target == null || target.IsDisposed || !target.IsHandleCreated)
		{
			form = null;
			return false;
		}
		try
		{
			if (!target.InvokeRequired)
			{
				form = new DedicatedPopupForm(target);
				return true;
			}
			DedicatedPopupForm? created = null;
			target.Invoke(delegate
			{
				if (!target.IsDisposed && target.IsHandleCreated)
				{
					created = new DedicatedPopupForm(target);
				}
			});
			form = created;
			return created != null;
		}
		catch
		{
			form = null;
			return false;
		}
	}

	internal static void BindBrowser(int browserId, IBrowser browser, DedicatedPopupForm? form, string? initialUrl, int width, int height)
	{
		if (form == null || form.IsDisposed)
		{
			return;
		}
		ActiveByBrowserId[browserId] = form;
		form.AttachAndPresentAsync(browser, initialUrl, width, height);
	}

	internal static void UpdateLocation(int browserId, string? url)
	{
		if (ActiveByBrowserId.TryGetValue(browserId, out DedicatedPopupForm? form))
		{
			form.UpdateVerifiedUrlAsync(url);
		}
	}

	internal static void NotifyBlocked(int browserId, string reason)
	{
		if (ActiveByBrowserId.TryGetValue(browserId, out DedicatedPopupForm? form))
		{
			form.FlashBlockedNoticeAsync(reason);
		}
	}

	internal static void CloseForBrowser(int browserId)
	{
		if (ActiveByBrowserId.TryRemove(browserId, out DedicatedPopupForm? form))
		{
			form.RequestCloseFromCef();
		}
	}
}

internal sealed class DedicatedPopupForm : Form
{
	private const uint GwChild = 5u;

	[DllImport("user32.dll")]
	private static extern nint GetWindow(nint hWnd, uint uCmd);

	[DllImport("user32.dll")]
	private static extern bool MoveWindow(nint hWnd, int x, int y, int nWidth, int nHeight, bool bRepaint);

	private readonly Form _ownerShell;
	private readonly Panel _topBar;
	private readonly Label _lockBadge;
	private readonly Label _hostLabel;
	private readonly Label _statusLabel;
	private readonly Button _closeButton;
	private readonly Panel _viewport;
	private readonly System.Windows.Forms.Timer _alertResetTimer;

	private IBrowser? _cefBrowser;
	private bool _closingFromCef;
	private bool _presented;
	private bool _isMediaPopup;
	private ulong _nativeMediaHandle;

	[DllImport("threef_media_webview.dll", EntryPoint = "threef_media_create", ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
	private static extern ulong NativeMediaCreate(nint parentHwnd, nint urlUtf16, nint userDataUtf16, byte[] cookiesJson, nuint cookiesLength, int width, int height);

	[DllImport("threef_media_webview.dll", EntryPoint = "threef_media_resize", ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
	private static extern int NativeMediaResize(ulong id, int width, int height);

	[DllImport("threef_media_webview.dll", EntryPoint = "threef_media_close", ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
	private static extern int NativeMediaClose(ulong id);

	internal Form OwnerShell => _ownerShell;
	internal nint ViewportHandle { get; }

	internal DedicatedPopupForm(Form ownerShell)
	{
		_ownerShell = ownerShell;
		Text = "3F 결제 · 특이케이스 전용 팝업 (외부 이동 잠금)";
		ShowInTaskbar = true;
		ShowIcon = false;
		FormBorderStyle = FormBorderStyle.Sizable;
		MaximizeBox = false;
		MinimizeBox = true;
		StartPosition = FormStartPosition.Manual;
		MinimumSize = new Size(420, 420);
		Size = new Size(540, 680);
		Location = new Point(-32000, -32000);
		BackColor = Color.FromArgb(24, 21, 18); // Dune basalt #181512
		ForeColor = Color.FromArgb(245, 239, 230); // Linen white #f5efe6
		KeyPreview = true;

		_topBar = new Panel
		{
			Dock = DockStyle.Top,
			Height = 40,
			BackColor = Color.FromArgb(34, 28, 23),
			Padding = new Padding(10, 6, 10, 6)
		};

		_lockBadge = new Label
		{
			AutoSize = true,
			Text = "🔒 3F 전용 팝업",
			ForeColor = Color.FromArgb(245, 239, 230),
			BackColor = Color.FromArgb(148, 92, 46), // Dune Spice Ochre dark
			Font = new Font("Malgun Gothic", 9f, FontStyle.Bold),
			Padding = new Padding(7, 3, 7, 3),
			Location = new Point(10, 8)
		};

		_hostLabel = new Label
		{
			AutoSize = false,
			Height = 24,
			Width = 210,
			Text = "결제·인증 경로 확인 중...",
			ForeColor = Color.FromArgb(212, 136, 78),
			Font = new Font("Malgun Gothic", 9f, FontStyle.Bold),
			TextAlign = ContentAlignment.MiddleLeft,
			AutoEllipsis = true,
			Location = new Point(136, 8)
		};

		_statusLabel = new Label
		{
			AutoSize = false,
			Height = 24,
			Width = 130,
			Text = "구글검색·이탈 차단",
			ForeColor = Color.FromArgb(191, 174, 160),
			Font = new Font("Malgun Gothic", 8.5f, FontStyle.Regular),
			TextAlign = ContentAlignment.MiddleRight,
			Anchor = AnchorStyles.Top | AnchorStyles.Right,
			Location = new Point(342, 8)
		};

		_closeButton = new Button
		{
			Text = "닫기",
			Width = 54,
			Height = 26,
			FlatStyle = FlatStyle.Flat,
			BackColor = Color.FromArgb(56, 46, 38),
			ForeColor = Color.FromArgb(245, 239, 230),
			Font = new Font("Malgun Gothic", 8.5f, FontStyle.Bold),
			Anchor = AnchorStyles.Top | AnchorStyles.Right,
			Location = new Point(474, 7),
			Cursor = Cursors.Hand
		};
		_closeButton.FlatAppearance.BorderColor = Color.FromArgb(130, 118, 108);
		_closeButton.Click += (_, _) => Close();

		_topBar.Controls.Add(_lockBadge);
		_topBar.Controls.Add(_hostLabel);
		_topBar.Controls.Add(_statusLabel);
		_topBar.Controls.Add(_closeButton);
		_topBar.SizeChanged += (_, _) => LayoutHeader();

		_viewport = new Panel
		{
			Dock = DockStyle.Fill,
			BackColor = Color.FromArgb(24, 21, 18)
		};
		_viewport.SizeChanged += (_, _) => ResizeEmbeddedChromium();

		Controls.Add(_viewport);
		Controls.Add(_topBar);

		_alertResetTimer = new System.Windows.Forms.Timer { Interval = 3600 };
		_alertResetTimer.Tick += (_, _) =>
		{
			_alertResetTimer.Stop();
			if (!IsDisposed)
			{
				_statusLabel.Text = _isMediaPopup ? "영상 재생 전용" : "구글검색·이탈 차단";
				_statusLabel.ForeColor = Color.FromArgb(191, 174, 160);
			}
		};

		// Force native HWND creation offscreen without changing style flags later.
		CreateControl();
		_ = Handle;
		_viewport.CreateControl();
		ViewportHandle = _viewport.Handle;
		LayoutHeader();
	}

	private void LayoutHeader()
	{
		if (IsDisposed)
		{
			return;
		}
		int rightEdge = Math.Max(320, _topBar.ClientSize.Width - 10);
		_closeButton.Location = new Point(rightEdge - _closeButton.Width, 7);
		int statusWidth = Math.Min(155, Math.Max(90, _topBar.ClientSize.Width / 4));
		_statusLabel.Width = statusWidth;
		_statusLabel.Location = new Point(_closeButton.Left - statusWidth - 8, 8);
		int hostLeft = _lockBadge.Right + 10;
		_hostLabel.Location = new Point(hostLeft, 8);
		_hostLabel.Width = Math.Max(60, _statusLabel.Left - hostLeft - 6);
	}

	private void ResizeEmbeddedChromium()
	{
		if (IsDisposed || !_viewport.IsHandleCreated)
		{
			return;
		}
		if (_nativeMediaHandle != 0)
		{
			_ = NativeMediaResize(_nativeMediaHandle, Math.Max(1, _viewport.ClientSize.Width), Math.Max(1, _viewport.ClientSize.Height));
			return;
		}
		nint child = GetWindow(_viewport.Handle, GwChild);
		if (child != 0)
		{
			MoveWindow(child, 0, 0, Math.Max(1, _viewport.ClientSize.Width), Math.Max(1, _viewport.ClientSize.Height), true);
		}
	}

	internal void AttachAndPresentAsync(IBrowser browser, string? initialUrl, int width, int height)
	{
		_cefBrowser = browser;
		if (IsDisposed || !IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (IsDisposed)
				{
					return;
				}
				int w = Math.Clamp(width > 0 ? width : 560, 440, 1180);
				int h = Math.Clamp(height > 0 ? height + _topBar.Height : 720, 440, 920);
				Size = new Size(w, h);
				if (!_presented)
				{
					_presented = true;
					Rectangle area = (_ownerShell != null && !_ownerShell.IsDisposed)
						? Screen.FromControl(_ownerShell).WorkingArea
						: Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
					int px = area.Left + Math.Max(0, (area.Width - w) / 2);
					int py = area.Top + Math.Max(0, (area.Height - h) / 2);
					Location = new Point(px, py);
					Show();
					Activate();
				}
				UpdateHostText(initialUrl);
				ResizeEmbeddedChromium();
			});
		}
		catch
		{
		}
	}

	internal void ShowMediaPendingAsync(string url, int width, int height)
	{
		_isMediaPopup = true;
		DedicatedPopupHostRegistry.RegisterMediaPopup(this);
		if (IsDisposed || !IsHandleCreated)
		{
			DedicatedPopupHostRegistry.UnregisterMediaPopup(this);
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (IsDisposed)
				{
					DedicatedPopupHostRegistry.UnregisterMediaPopup(this);
					return;
				}
				int w = Math.Clamp(width > 0 ? width : 560, 440, 1180);
				int h = Math.Clamp(height > 0 ? height + _topBar.Height : 720, 440, 920);
				Size = new Size(w, h);
				if (!_presented)
				{
					_presented = true;
					Rectangle area = !_ownerShell.IsDisposed
						? Screen.FromControl(_ownerShell).WorkingArea
						: Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
					Location = new Point(area.Left + Math.Max(0, (area.Width - w) / 2), area.Top + Math.Max(0, (area.Height - h) / 2));
					Show();
					Activate();
				}
				_lockBadge.Text = "🎬 3F 영상 팝업";
				MaximizeBox = true;
				LayoutHeader();
				UpdateHostText(url);
				_statusLabel.Text = "영상 재생 전용 · 준비 중";
				_statusLabel.ForeColor = Color.FromArgb(212, 136, 78);
			});
		}
		catch
		{
			DedicatedPopupHostRegistry.UnregisterMediaPopup(this);
		}
	}

	internal void AttachMediaWebViewAsync(string url, string cookiesJson)
	{
		if (IsDisposed || !IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (IsDisposed || !_isMediaPopup || _nativeMediaHandle != 0)
				{
					return;
				}
				nint urlBuffer = 0;
				nint userDataBuffer = 0;
				try
				{
					string userDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3F", "MediaWebView2");
					Directory.CreateDirectory(userDataPath);
					byte[] cookieBytes = Encoding.UTF8.GetBytes(cookiesJson);
					urlBuffer = Marshal.StringToHGlobalUni(url);
					userDataBuffer = Marshal.StringToHGlobalUni(userDataPath);
					_nativeMediaHandle = NativeMediaCreate(_viewport.Handle, urlBuffer, userDataBuffer, cookieBytes, (nuint)cookieBytes.Length, Math.Max(1, _viewport.ClientSize.Width), Math.Max(1, _viewport.ClientSize.Height));
					if (_nativeMediaHandle == 0)
					{
						_statusLabel.Text = "WebView2 영상 엔진을 열지 못했습니다";
						_statusLabel.ForeColor = Color.FromArgb(255, 116, 102);
						return;
					}
					_statusLabel.Text = "영상 재생 전용";
					_statusLabel.ForeColor = Color.FromArgb(191, 174, 160);
					ResizeEmbeddedChromium();
				}
				catch (Exception ex)
				{
					_statusLabel.Text = "영상 엔진 오류: " + ex.GetType().Name;
					_statusLabel.ForeColor = Color.FromArgb(255, 116, 102);
					Program.QaLog($"3F Rust media WebView2 startup failed type={ex.GetType().Name}");
				}
				finally
				{
					if (urlBuffer != 0) Marshal.FreeHGlobal(urlBuffer);
					if (userDataBuffer != 0) Marshal.FreeHGlobal(userDataBuffer);
				}
			});
		}
		catch
		{
		}
	}

	internal void UpdateVerifiedUrlAsync(string? url)
	{
		if (IsDisposed || !IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (!IsDisposed)
				{
					UpdateHostText(url);
				}
			});
		}
		catch
		{
		}
	}

	internal void FlashBlockedNoticeAsync(string reason)
	{
		if (IsDisposed || !IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (IsDisposed)
				{
					return;
				}
				_statusLabel.Text = "🚫 " + reason;
				_statusLabel.ForeColor = Color.FromArgb(255, 116, 102);
				_alertResetTimer.Stop();
				_alertResetTimer.Start();
			});
		}
		catch
		{
		}
	}

	internal void RequestCloseFromCef()
	{
		if (IsDisposed || !IsHandleCreated)
		{
			return;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (!IsDisposed)
				{
					_closingFromCef = true;
					Close();
				}
			});
		}
		catch
		{
		}
	}

	internal void DisposeFromOwner()
	{
		if (IsDisposed)
		{
			return;
		}
		if (InvokeRequired)
		{
			try
			{
				BeginInvoke(DisposeFromOwner);
			}
			catch
			{
			}
			return;
		}
		_closingFromCef = true;
		Close();
		Dispose();
	}

	private void UpdateHostText(string? url)
	{
		if (!string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
			(uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
			 uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
		{
			_hostLabel.Text = uri.IdnHost;
			Text = _isMediaPopup
				? $"3F 영상 전용 팝업 · {uri.IdnHost}"
				: $"3F 결제·인증 전용 팝업 · {uri.IdnHost}";
		}
		else
		{
			_hostLabel.Text = "결제·인증 대기 중";
		}
	}

	protected override void OnFormClosing(FormClosingEventArgs e)
	{
		base.OnFormClosing(e);
		if (_nativeMediaHandle != 0)
		{
			_ = NativeMediaClose(_nativeMediaHandle);
			_nativeMediaHandle = 0;
		}
		if (_isMediaPopup)
		{
			DedicatedPopupHostRegistry.UnregisterMediaPopup(this);
		}
		if (!_closingFromCef && _cefBrowser != null)
		{
			try
			{
				_cefBrowser.CloseBrowser(true);
			}
			catch
			{
			}
		}
		_alertResetTimer.Stop();
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			if (_nativeMediaHandle != 0)
			{
				_ = NativeMediaClose(_nativeMediaHandle);
				_nativeMediaHandle = 0;
			}
			if (_isMediaPopup) DedicatedPopupHostRegistry.UnregisterMediaPopup(this);
			_alertResetTimer.Dispose();
		}
		base.Dispose(disposing);
	}
}
