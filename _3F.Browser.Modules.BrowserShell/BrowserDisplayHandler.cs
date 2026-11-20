using System;
using System.Runtime.CompilerServices;
using CefSharp;
using CefSharp.Handler;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class BrowserDisplayHandler : DisplayHandler
{
	[CompilerGenerated]
	private Action<bool> _003CfullscreenChanged_003EP;

	public BrowserDisplayHandler(Action<bool> fullscreenChanged)
	{
		_003CfullscreenChanged_003EP = fullscreenChanged;
		
	}

	protected override void OnFullscreenModeChange(IWebBrowser chromiumWebBrowser, IBrowser browser, bool fullscreen)
	{
		_003CfullscreenChanged_003EP(fullscreen);
	}
}
