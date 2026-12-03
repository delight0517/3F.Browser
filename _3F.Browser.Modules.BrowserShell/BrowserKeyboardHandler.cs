using System;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using CefSharp;
using CefSharp.Handler;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class BrowserKeyboardHandler : KeyboardHandler
{
	[CompilerGenerated]
	private Func<Keys, bool> _003Cdispatch_003EP;

	public BrowserKeyboardHandler(Func<Keys, bool> dispatch)
	{
		_003Cdispatch_003EP = dispatch;
	}

	internal static bool IsDisallowedPopupShortcut(Keys keyData)
	{
		Keys key = keyData & Keys.KeyCode;
		bool ctrl = (keyData & Keys.Control) != 0;
		bool shift = (keyData & Keys.Shift) != 0;
		bool alt = (keyData & Keys.Alt) != 0;

		if (key is Keys.F6 or Keys.F11 or Keys.F12 or Keys.BrowserBack or Keys.BrowserForward or Keys.BrowserHome or Keys.BrowserSearch)
		{
			return true;
		}
		if (alt && key is Keys.Left or Keys.Right or Keys.Home)
		{
			return true;
		}
		if (ctrl && shift && key is Keys.I or Keys.J or Keys.C or Keys.N or Keys.T)
		{
			return true;
		}
		if (ctrl && !alt && !shift && key is Keys.L or Keys.K or Keys.E or Keys.T or Keys.N or Keys.H or Keys.J or Keys.D or Keys.B or Keys.O or Keys.U or Keys.P)
		{
			return true;
		}
		return false;
	}

	private static bool TryNormalizeZoomVirtualKey(int virtualKey, out Keys zoomKey)
	{
		switch (virtualKey)
		{
		case 0x6B: // VK_ADD
		case 0xBB: // VK_OEM_PLUS
		case 0x2B: // '+' character from alternate keyboard layouts
			zoomKey = Keys.Add;
			return true;
		case 0x6D: // VK_SUBTRACT
		case 0xBD: // VK_OEM_MINUS
		case 0x2D: // '-' character from alternate keyboard layouts
			zoomKey = Keys.Subtract;
			return true;
		default:
			zoomKey = Keys.None;
			return false;
		}
	}

	protected override bool OnPreKeyEvent(IWebBrowser chromiumWebBrowser, IBrowser browser, KeyType type, int windowsKeyCode, int nativeKeyCode, CefEventFlags modifiers, bool isSystemKey, ref bool isKeyboardShortcut)
	{
		// Never intercept Windows IME composition keystrokes (VK_PROCESSKEY = 229),
		// otherwise Korean IME detaches to top-left (0,0) and shifts characters.
		if (windowsKeyCode == 229 || type != 0 || modifiers.HasFlag(CefEventFlags.IsRepeat))
		{
			return false;
		}
		Keys keys = (Keys)(windowsKeyCode & 0xFFFF);
		if ((modifiers & CefEventFlags.ControlDown) != 0)
		{
			keys |= Keys.Control;
		}
		if ((modifiers & CefEventFlags.ShiftDown) != 0)
		{
			keys |= Keys.Shift;
		}
		if ((modifiers & CefEventFlags.AltDown) != 0)
		{
			keys |= Keys.Alt;
		}
		if (browser.IsPopup)
		{
			Keys key = keys & Keys.KeyCode;
			bool ctrl = (keys & Keys.Control) != 0;
			if (key == Keys.Escape || (ctrl && key == Keys.W))
			{
				Program.QaLog($"3F dedicated popup closing via key={keys} id={browser.Identifier}");
				isKeyboardShortcut = true;
				browser.CloseBrowser(false);
				return true;
			}
			if (IsDisallowedPopupShortcut(keys))
			{
				Program.QaLog($"3F dedicated popup blocked control shortcut key={keys} id={browser.Identifier}");
				DedicatedPopupHostRegistry.NotifyBlocked(browser.Identifier, "단축키·제어 차단됨");
				isKeyboardShortcut = true;
				return true;
			}
			return false;
		}
		if ((keys & Keys.Control) != 0 && (keys & Keys.Alt) == 0 && TryNormalizeZoomVirtualKey(windowsKeyCode, out Keys zoomKey))
		{
			Keys normalized = Keys.Control | (keys & Keys.Shift) | zoomKey;
			Program.QaLog($"CEF zoom shortcut normalized vk=0x{windowsKeyCode:X} key={normalized}");
			isKeyboardShortcut = true;
			return _003Cdispatch_003EP(normalized);
		}
		if (!BrowserShortcutRouter.IsRouted(keys))
		{
			return false;
		}
		Program.QaLog($"CEF shortcut intercepted key={keys}");
		isKeyboardShortcut = true;
		return _003Cdispatch_003EP(keys);
	}
}

