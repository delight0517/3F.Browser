using System.Collections.Generic;
using CefSharp;
using CefSharp.Handler;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class ThreeFBrowserProcessHandler : BrowserProcessHandler
{
	protected override void OnContextInitialized()
	{
		base.OnContextInitialized();
		Program.QaLog("CEF OnContextInitialized completed (Chromium session files purged; session preferences preserved)");
	}

	protected override bool OnAlreadyRunningAppRelaunch(IReadOnlyDictionary<string, string> commandLine, string currentDirectory)
	{
		Program.QaLog("CEF OnAlreadyRunningAppRelaunch intercepted and suppressed native Chromium window fallback");
		return true;
	}
}
