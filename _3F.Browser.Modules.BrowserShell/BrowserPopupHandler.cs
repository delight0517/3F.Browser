using System;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Web;
using CefSharp;
using CefSharp.Handler;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class BrowserPopupHandler : LifeSpanHandler
{
	[CompilerGenerated]
	private Action<string, bool> _003CopenInTab_003EP;

	[CompilerGenerated]
	private Action<string, bool, WindowOpenDisposition, string>? _003CobservePopupAttempt_003EP;

	[CompilerGenerated]
	private Action<int>? _003CbrowserClosed_003EP;

	internal const string ModuleId = "3f.browser.popup-routing";

	internal const string ApiVersion = "1.0.0";

	internal const string ManagedBackgroundTargetPrefix = "__3f_background_tab_";

	public BrowserPopupHandler(Action<string, bool> openInTab, Action<string, bool, WindowOpenDisposition, string>? observePopupAttempt = null, Action<int>? browserClosed = null)
	{
		_003CopenInTab_003EP = openInTab;
		_003CobservePopupAttempt_003EP = observePopupAttempt;
		_003CbrowserClosed_003EP = browserClosed;
		
	}

	protected override bool DoClose(IWebBrowser chromiumWebBrowser, IBrowser browser)
	{
		bool flag = base.DoClose(chromiumWebBrowser, browser);
		Program.QaLog($"CEF browser DoClose id={browser.Identifier} popup={browser.IsPopup} allowCefClose={flag}");
		return flag;
	}

	protected override void OnBeforeClose(IWebBrowser chromiumWebBrowser, IBrowser browser)
	{
		int identifier = browser.Identifier;
		Program.QaLog($"CEF browser OnBeforeClose id={identifier} popup={browser.IsPopup}");
		base.OnBeforeClose(chromiumWebBrowser, browser);
		try
		{
			_003CbrowserClosed_003EP?.Invoke(identifier);
		}
		catch (Exception ex)
		{
			Program.QaLog("CEF browser close observer failed type=" + ex.GetType().Name);
		}
	}

	internal static bool TryResolveUserPopup(string? targetUrl, bool userGesture, out string url)
	{
		url = string.Empty;
		if (!userGesture || string.IsNullOrWhiteSpace(targetUrl) || !Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri result) || (result.Scheme != Uri.UriSchemeHttp && result.Scheme != Uri.UriSchemeHttps) || string.IsNullOrWhiteSpace(result.Host) || !string.IsNullOrEmpty(result.UserInfo))
		{
			return false;
		}
		url = result.AbsoluteUri;
		return true;
	}

	private static bool IsTransientBlankTarget(string? targetUrl)
	{
		if (string.IsNullOrWhiteSpace(targetUrl))
		{
			return true;
		}
		if (Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri result) && result.Scheme.Equals("about", StringComparison.OrdinalIgnoreCase) && result.Host.Length == 0)
		{
			return result.AbsolutePath.Equals("blank", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	internal static bool IsFocusFenseSensitivePopupTarget(string? targetUrl)
	{
		if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri result) || (!result.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) && !result.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)) || !string.IsNullOrEmpty(result.UserInfo))
		{
			return false;
		}
		string host = result.IdnHost.TrimEnd('.').ToLowerInvariant();
		bool num = host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) || host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) || host.Equals("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
		bool flag = host.Equals("comic.naver.com", StringComparison.OrdinalIgnoreCase) || host.Equals("webtoon.kakao.com", StringComparison.OrdinalIgnoreCase) || host.Equals("toptoon.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".toptoon.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".webtoon.naver.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".webtoon.kakao.com", StringComparison.OrdinalIgnoreCase);
		int num2;
		if (Regex.IsMatch(host, @"^(?:(?:www|m)\.)?google\.(?:com|[a-z]{2}|co\.[a-z]{2}|com\.[a-z]{2})$", RegexOptions.CultureInvariant) && Uri.UnescapeDataString(result.AbsolutePath).Equals("/search", StringComparison.OrdinalIgnoreCase))
		{
			string text = HttpUtility.ParseQueryString(result.Query).Get("q");
			num2 = ((text != null && text.Length > 0) ? 1 : 0);
		}
		else
		{
			num2 = 0;
		}
		bool flag2 = (byte)num2 != 0;
		return num || flag || flag2;
	}

	internal static bool IsTabDisposition(WindowOpenDisposition disposition)
	{
		if ((uint)(disposition - 3) <= 1u)
		{
			return true;
		}
		return false;
	}

	internal static bool TryResolveTabTarget(string? targetUrl, WindowOpenDisposition disposition, bool userGesture, out string url)
	{
		url = string.Empty;
		bool flag = IsTabDisposition(disposition);
		if (flag || userGesture)
		{
			return TryResolveUserPopup(targetUrl, flag || userGesture, out url);
		}
		return false;
	}

	internal static bool TryResolveTabNavigation(string? targetUrl, WindowOpenDisposition disposition, bool userGesture, out string url, out bool openInBackground)
	{
		url = string.Empty;
		openInBackground = disposition == WindowOpenDisposition.NewBackgroundTab;
		if (IsTabDisposition(disposition))
		{
			return TryResolveTabTarget(targetUrl, disposition, userGesture, out url);
		}
		return false;
	}

	protected override bool OnBeforePopup(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, string targetUrl, string targetFrameName, WindowOpenDisposition targetDisposition, bool userGesture, IPopupFeatures popupFeatures, IWindowInfo windowInfo, IBrowserSettings browserSettings, ref bool noJavascriptAccess, out IWebBrowser newBrowser)
	{
		newBrowser = null;
		try
		{
			_003CobservePopupAttempt_003EP?.Invoke(targetUrl, userGesture, targetDisposition, targetFrameName);
		}
		catch
		{
		}
		if (ExternalProtocolLauncher.TryLaunchExternalProtocol(targetUrl))
		{
			Program.QaLog($"CEF popup routed to external OS protocol: {targetUrl}");
			return true;
		}
		bool flag = targetFrameName.StartsWith("__3f_background_tab_", StringComparison.Ordinal);
		bool value = IsTabDisposition(targetDisposition);
		string url;
		bool flag2 = TryResolveTabTarget(targetUrl, targetDisposition, userGesture, out url);
		if (flag2)
		{
			_003CopenInTab_003EP(url, flag || targetDisposition == WindowOpenDisposition.NewBackgroundTab);
		}
		Program.QaLog($"CEF popup disposition={targetDisposition} tabDisposition={value} managedBackgroundTab={flag} userGesture={userGesture} routed={flag2}");
		return true;
	}
}
