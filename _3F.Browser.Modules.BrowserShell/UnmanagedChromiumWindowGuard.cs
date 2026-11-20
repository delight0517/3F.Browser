using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class UnmanagedChromiumWindowGuard : IDisposable
{
	private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

	private const uint WmClose = 0x0010u;
	private const uint GwOwner = 4u;
	private const int GwlStyle = -16;
	private const uint WsCaptionAndSysMenu = 0x00C80000u;

	private readonly string _logPath;
	private readonly Timer _timer;
	private readonly long _startedTick;
	private readonly int _currentPid = Environment.ProcessId;
	private bool _disposed;

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hWnd);

	[DllImport("user32.dll")]
	private static extern nint GetParent(nint hWnd);

	[DllImport("user32.dll")]
	private static extern nint GetWindow(nint hWnd, uint uCmd);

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
		_timer = new Timer
		{
			Interval = 500
		};
		_timer.Tick += OnTick;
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
		if (hwnd == 0 || !IsWindowVisible(hwnd))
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
