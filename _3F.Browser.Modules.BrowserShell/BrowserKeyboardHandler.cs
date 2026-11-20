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

	protected override bool OnPreKeyEvent(IWebBrowser chromiumWebBrowser, IBrowser browser, KeyType type, int windowsKeyCode, int nativeKeyCode, CefEventFlags modifiers, bool isSystemKey, ref bool isKeyboardShortcut)
	{
		if (type != 0 || modifiers.HasFlag(CefEventFlags.IsRepeat))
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
		if (!BrowserShortcutRouter.IsRouted(keys))
		{
			return false;
		}
		Program.QaLog($"CEF shortcut intercepted key={keys}");
		isKeyboardShortcut = true;
		return _003Cdispatch_003EP(keys);
	}
}
