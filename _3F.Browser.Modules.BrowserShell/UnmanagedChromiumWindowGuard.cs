using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CefSharp;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class UnmanagedChromiumWindowGuard : IDisposable
{
	private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

	private const uint WmClose = 0x0010u;
	private const uint GwOwner = 4u;
	private const uint GaRoot = 2u;
	private const int GwlStyle = -16;
	private const uint WsCaptionAndSysMenu = 0x00C80000u;

	private static readonly ConcurrentDictionary<int, (nint Raw, nint Root)> AuthorizedPopupHandles = new();
	private static readonly ConcurrentDictionary<nint, long> AdoptedPopupHwnds = new();
	private static long _authorizedPopupGraceUntilTick;
	private static int _pendingAuthorizedPopupSlots;

	private readonly string _logPath;
	private readonly System.Windows.Forms.Timer _timer;
	private readonly long _startedTick;
	private readonly int _currentPid = Environment.ProcessId;
	private bool _disposed;

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool IsWindow(nint hWnd);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hWnd);

	[DllImport("user32.dll")]
	private static extern nint GetParent(nint hWnd);

	[DllImport("user32.dll")]
	private static extern nint GetWindow(nint hWnd, uint uCmd);

	[DllImport("user32.dll")]
	private static extern nint GetAncestor(nint hWnd, uint gaFlags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassNameW(nint hWnd, StringBuilder lpClassName, int nMaxCount);

	[DllImport("user32.dll")]
	private static extern int GetWindowTextLengthW(nint hWnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetWindowTextW(nint hWnd, StringBuilder lpString, int nMaxCount);

	[DllImport("user32.dll")]
	private static extern int GetWindowLongW(nint hWnd, int nIndex);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

	[DllImport("user32.dll")]
	private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

	internal UnmanagedChromiumWindowGuard(string dataRoot)
	{
		_logPath = Path.Combine(dataRoot, "Logs", "chromium-window-guard.log");
		_startedTick = Environment.TickCount64;
		_timer = new System.Windows.Forms.Timer
		{
			Interval = 500
		};
		_timer.Tick += OnTick;
	}

	internal static void NotifyAuthorizedPopupOpening(long graceMs = 8000L)
	{
		long now = Environment.TickCount64;
		long prevGrace = Interlocked.Read(ref _authorizedPopupGraceUntilTick);
		if (now > prevGrace)
		{
			Interlocked.Exchange(ref _pendingAuthorizedPopupSlots, 0);
		}
		int slots = Interlocked.Increment(ref _pendingAuthorizedPopupSlots);
		if (slots > 8)
		{
			Interlocked.Exchange(ref _pendingAuthorizedPopupSlots, 8);
		}
		long targetTick = now + Math.Max(1000L, graceMs);
		while (true)
		{
			long current = Interlocked.Read(ref _authorizedPopupGraceUntilTick);
			if (current >= targetTick)
			{
				return;
			}
			if (Interlocked.CompareExchange(ref _authorizedPopupGraceUntilTick, targetTick, current) == current)
			{
				return;
			}
		}
	}

	private static bool TryConsumePendingPopupSlot()
	{
		if (Environment.TickCount64 > Interlocked.Read(ref _authorizedPopupGraceUntilTick))
		{
			Interlocked.Exchange(ref _pendingAuthorizedPopupSlots, 0);
			return false;
		}
		while (true)
		{
			int current = Volatile.Read(ref _pendingAuthorizedPopupSlots);
			if (current <= 0)
			{
				return false;
			}
			if (Interlocked.CompareExchange(ref _pendingAuthorizedPopupSlots, current - 1, current) == current)
			{
				return true;
			}
		}
	}

	internal static void RegisterAuthorizedPopupBrowser(IBrowser? browser)
	{
		if (browser == null || !browser.IsPopup)
		{
			return;
		}
		nint raw = browser.GetHost()?.GetWindowHandle() ?? 0;
		nint root = raw != 0 ? GetAncestor(raw, GaRoot) : 0;
		if (raw != 0 || root != 0)
		{
			AuthorizedPopupHandles[browser.Identifier] = (raw, root);
			if (root != 0)
			{
				AdoptedPopupHwnds[root] = Environment.TickCount64;
			}
			if (raw != 0)
			{
				AdoptedPopupHwnds[raw] = Environment.TickCount64;
			}
			Program.QaLog($"UnmanagedChromiumWindowGuard allowlisted popup id={browser.Identifier} raw=0x{raw:X} root=0x{root:X}");
		}
		else
		{
			Program.QaLog($"UnmanagedChromiumWindowGuard popup handle pending id={browser.Identifier}");
		}
	}

	internal static void UnregisterAuthorizedPopupBrowser(int browserId)
	{
		if (AuthorizedPopupHandles.TryRemove(browserId, out (nint Raw, nint Root) entry))
		{
			if (entry.Raw != 0)
			{
				AdoptedPopupHwnds.TryRemove(entry.Raw, out _);
			}
			if (entry.Root != 0)
			{
				AdoptedPopupHwnds.TryRemove(entry.Root, out _);
			}
			Program.QaLog($"UnmanagedChromiumWindowGuard removed popup id={browserId} raw=0x{entry.Raw:X} root=0x{entry.Root:X}");
		}
	}

	internal static bool IsAuthorizedPopupHandle(nint hwnd)
	{
		if (hwnd == 0)
		{
			return false;
		}
		if (AdoptedPopupHwnds.ContainsKey(hwnd))
		{
			return true;
		}
		foreach (var pair in AuthorizedPopupHandles)
		{
			if ((pair.Value.Raw != 0 && pair.Value.Raw == hwnd) || (pair.Value.Root != 0 && pair.Value.Root == hwnd))
			{
				return true;
			}
		}
		return false;
	}

	private static void PruneClosedAdoptedHandles()
	{
		foreach (nint hwnd in AdoptedPopupHwnds.Keys)
		{
			if (!IsWindow(hwnd))
			{
				AdoptedPopupHwnds.TryRemove(hwnd, out _);
			}
		}
		if (Environment.TickCount64 > Interlocked.Read(ref _authorizedPopupGraceUntilTick))
		{
			Interlocked.Exchange(ref _pendingAuthorizedPopupSlots, 0);
		}
	}

	internal void Start()
	{
		if (_disposed)
		{
			return;
		}
		ScanOnce();
		_timer.Start();
	}

	private void OnTick(object? sender, EventArgs e)
	{
		if (_disposed)
		{
			return;
		}
		if (_timer.Interval < 2000 && Environment.TickCount64 - _startedTick >= 15000L)
		{
			_timer.Interval = 2000;
		}
		ScanOnce();
	}

	internal int ScanOnce()
	{
		if (_disposed)
		{
			return 0;
		}
		PruneClosedAdoptedHandles();
		HashSet<nint> knownFormHandles = new HashSet<nint>();
		try
		{
			foreach (Form form in Application.OpenForms)
			{
				if (!form.IsDisposed && form.IsHandleCreated)
				{
					knownFormHandles.Add(form.Handle);
				}
			}
		}
		catch
		{
		}

		List<nint> hwnds = new List<nint>();
		EnumWindows(delegate(nint hWnd, nint _)
		{
			hwnds.Add(hWnd);
			return true;
		}, 0);

		int closed = 0;
		foreach (nint hwnd in hwnds)
		{
			if (knownFormHandles.Contains(hwnd))
			{
				continue;
			}
			if (!TrySnapshotTarget(hwnd, out string className, out string title, out uint pid))
			{
				continue;
			}
			if (!TrySnapshotTarget(hwnd, out string verifyClass, out string verifyTitle, out uint verifyPid))
			{
				continue;
			}
			if (pid != verifyPid || !string.Equals(className, verifyClass, StringComparison.Ordinal) || !string.Equals(title, verifyTitle, StringComparison.Ordinal))
			{
				continue;
			}
			if (TryConsumePendingPopupSlot())
			{
				AdoptedPopupHwnds[hwnd] = Environment.TickCount64;
				WriteAuditLine($"at={DateTimeOffset.UtcNow:O} pid={pid} hwnd=0x{hwnd:X} class={className} action=ADOPT_POPUP");
				continue;
			}
			if (PostMessageW(hwnd, WmClose, 0, 0))
			{
				closed++;
				WriteAuditLine($"at={DateTimeOffset.UtcNow:O} pid={pid} hwnd=0x{hwnd:X} class={className} action=WM_CLOSE");
			}
		}
		return closed;
	}

	private bool TrySnapshotTarget(nint hwnd, out string className, out string title, out uint pid)
	{
		className = string.Empty;
		title = string.Empty;
		pid = 0;
		if (hwnd == 0 || !IsWindowVisible(hwnd) || IsAuthorizedPopupHandle(hwnd))
		{
			return false;
		}
		if (GetParent(hwnd) != 0 || GetWindow(hwnd, GwOwner) != 0)
		{
			return false;
		}
		GetWindowThreadProcessId(hwnd, out pid);
		if (pid != (uint)_currentPid)
		{
			return false;
		}
		StringBuilder cls = new StringBuilder(256);
		int clsLen = GetClassNameW(hwnd, cls, cls.Capacity);
		if (clsLen <= 0)
		{
			return false;
		}
		className = cls.ToString();
		if (!string.Equals(className, "Chrome_WidgetWin_1", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		int len = GetWindowTextLengthW(hwnd);
		if (len <= 0)
		{
			return false;
		}
		StringBuilder tb = new StringBuilder(len + 1);
		GetWindowTextW(hwnd, tb, tb.Capacity);
		title = tb.ToString().Trim();
		if (title.Length == 0 || title.StartsWith("3F Browser", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		if (string.Equals(title, "Chromium", StringComparison.OrdinalIgnoreCase) || title.EndsWith(" - Chromium", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		uint style = unchecked((uint)GetWindowLongW(hwnd, GwlStyle));
		return (style & WsCaptionAndSysMenu) == WsCaptionAndSysMenu && title.Contains("Chromium", StringComparison.OrdinalIgnoreCase);
	}

	private void WriteAuditLine(string line)
	{
		try
		{
			string? dir = Path.GetDirectoryName(_logPath);
			if (!string.IsNullOrEmpty(dir))
			{
				Directory.CreateDirectory(dir);
			}
			File.AppendAllText(_logPath, line + Environment.NewLine);
		}
		catch
		{
		}
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		_timer.Stop();
		_timer.Tick -= OnTick;
		_timer.Dispose();
	}
}
