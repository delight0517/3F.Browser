using System;
using System.Runtime.CompilerServices;
using CefSharp;
using CefSharp.Handler;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class LinkContextMenuHandler : ContextMenuHandler
{
	[CompilerGenerated]
	private Action<string, LinkOpenMode> _003CopenLink_003EP;

	[CompilerGenerated]
	private Action<string, string, string>? _003CcontextMenuBuilt_003EP;

	[CompilerGenerated]
	private bool _003CautoSelectNewTabForQa_003EP;

	private readonly Action<string?, string?>? _openWildcardBlock;

	private readonly bool _appMode;

	private static readonly CefMenuCommand OpenInTabCommand = (CefMenuCommand)26501;

	private static readonly CefMenuCommand OpenInWindowCommand = (CefMenuCommand)26502;

	private static readonly CefMenuCommand AddYouTubeTimeExemptionCommand = (CefMenuCommand)26503;

	private static readonly CefMenuCommand WildcardBlockCommand = (CefMenuCommand)26504;

	private const int ChromiumOpenLinkNewTabCommandId = 50100;

	private const int ChromiumOpenLinkNewWindowCommandId = 50101;

	public LinkContextMenuHandler(Action<string, LinkOpenMode> openLink, Action<string, string, string>? contextMenuBuilt = null, bool autoSelectNewTabForQa = false, Action<string?, string?>? openWildcardBlock = null, bool appMode = false)
	{
		_003CopenLink_003EP = openLink;
		_003CcontextMenuBuilt_003EP = contextMenuBuilt;
		_003CautoSelectNewTabForQa_003EP = autoSelectNewTabForQa;
		_openWildcardBlock = openWildcardBlock;
		_appMode = appMode;
	}

	internal static bool TryGetHttpLink(string? value, out string url)
	{
		url = string.Empty;
		if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? result) || (result.Scheme != Uri.UriSchemeHttp && result.Scheme != Uri.UriSchemeHttps))
		{
			return false;
		}
		url = result.AbsoluteUri;
		return true;
	}

	internal bool SelectForQa(string? linkUrl, LinkOpenMode mode)
	{
		return DispatchCommand(linkUrl, (mode == LinkOpenMode.NewTab) ? ((CefMenuCommand)50100) : ((CefMenuCommand)50101));
	}

	internal static bool TryGetOpenMode(CefMenuCommand commandId, out LinkOpenMode mode)
	{
		if (commandId == OpenInTabCommand || commandId == (CefMenuCommand)50100)
		{
			mode = LinkOpenMode.NewTab;
			return true;
		}
		if (commandId == OpenInWindowCommand || commandId == (CefMenuCommand)50101)
		{
			mode = LinkOpenMode.NewWindow;
			return true;
		}
		mode = LinkOpenMode.NewTab;
		return false;
	}

	protected override void OnBeforeContextMenu(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IContextMenuParams parameters, IMenuModel model)
	{
		if (browser.IsPopup)
		{
			// Completely strip Chromium navigation/search/devtools/source items
			// (especially "Search Google for ...") inside 3F special/payment popups.
			model.Clear();
			if (parameters.IsEditable)
			{
				model.AddItem(CefMenuCommand.Undo, "실행 취소");
				model.AddSeparator();
				model.AddItem(CefMenuCommand.Cut, "잘라내기");
				model.AddItem(CefMenuCommand.Copy, "복사");
				model.AddItem(CefMenuCommand.Paste, "붙여넣기");
				model.AddSeparator();
				model.AddItem(CefMenuCommand.SelectAll, "모두 선택");
			}
			else if (!string.IsNullOrWhiteSpace(parameters.SelectionText))
			{
				model.AddItem(CefMenuCommand.Copy, "복사");
			}
			return;
		}
		string url;
		bool num = TryGetHttpLink(parameters.LinkUrl, out url);
		if (FocusFenceYouTubeExemptionClient.IsYouTubePage(browser.MainFrame?.Url) && FocusFenceYouTubeExemptionClient.TryNormalizeKeyword(parameters.SelectionText, out url))
		{
			model.AddSeparator();
			model.AddItem(AddYouTubeTimeExemptionCommand, "이 키워드를 FF YouTube 시청량에서 제외");
		}
		bool hasPageUrl = TryGetHttpLink(browser.MainFrame?.Url, out _) || TryGetHttpLink(parameters.PageUrl, out _);
		if (_openWildcardBlock != null && !_003CautoSelectNewTabForQa_003EP && (num || hasPageUrl))
		{
			model.AddSeparator();
			model.AddItem(WildcardBlockCommand, "와일드카드 차단하기…");
		}
		if (num && !_appMode)
		{
			model.AddSeparator();
			model.AddItem(OpenInTabCommand, "새 탭에서 열기");
			model.AddItem(OpenInWindowCommand, "새 창으로 분리해서 열기");
			_003CcontextMenuBuilt_003EP?.Invoke(parameters.LinkUrl, model.GetLabel(OpenInTabCommand), model.GetLabel(OpenInWindowCommand));
			if (_003CautoSelectNewTabForQa_003EP)
			{
				model.Clear();
				DispatchCommand(parameters.LinkUrl, (CefMenuCommand)50100);
			}
		}
		if (_appMode)
		{
			model.Remove((CefMenuCommand)132); // View Source
			model.Remove((CefMenuCommand)133); // Inspect / DevTools
		}
	}

	protected override bool OnContextMenuCommand(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IContextMenuParams parameters, CefMenuCommand commandId, CefEventFlags eventFlags)
	{
		if (browser.IsPopup)
		{
			return false;
		}
		if (commandId == AddYouTubeTimeExemptionCommand)
		{
			if (FocusFenceYouTubeExemptionClient.TryNormalizeKeyword(parameters.SelectionText, out string keyword))
			{
				FocusFenceYouTubeExemptionClient.AddFromContextMenu(chromiumWebBrowser, keyword);
			}
			return true;
		}
		if (commandId == WildcardBlockCommand)
		{
			string? targetUrl = TryGetHttpLink(parameters.LinkUrl, out string linkUrl)
				? linkUrl
				: (TryGetHttpLink(browser.MainFrame?.Url, out string frameUrl)
					? frameUrl
					: (TryGetHttpLink(parameters.PageUrl, out string pageUrl) ? pageUrl : null));
			_openWildcardBlock?.Invoke(targetUrl, parameters.SelectionText);
			return true;
		}
		return DispatchCommand(parameters.LinkUrl, commandId);
	}

	private bool DispatchCommand(string? linkUrl, CefMenuCommand commandId)
	{
		if (!TryGetOpenMode(commandId, out var mode))
		{
			return false;
		}
		if (!TryGetHttpLink(linkUrl, out string url))
		{
			return true;
		}
		_003CopenLink_003EP(url, mode);
		return true;
	}
}
