using System;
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
		try
		{
			if (commandLine != null)
			{
				List<string> args = new List<string>();
				foreach (var kvp in commandLine)
				{
					if (!string.IsNullOrEmpty(kvp.Key))
					{
						if (string.IsNullOrEmpty(kvp.Value))
						{
							args.Add(kvp.Key);
						}
						else
						{
							args.Add($"--{kvp.Key}={kvp.Value}");
						}
					}
				}
				string? url = BrowserLaunchRequest.Resolve(args);
				Program.OpenUrlInRunningInstance(url);
			}
		}
		catch (Exception ex)
		{
			Program.QaLog($"OnAlreadyRunningAppRelaunch forwarding error: {ex.Message}");
		}
		return true;
	}
}
