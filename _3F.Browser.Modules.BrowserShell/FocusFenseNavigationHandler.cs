using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using CefSharp;
using CefSharp.Handler;
using _3F.Browser.Modules.FocusFense;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class FocusFenseNavigationHandler : RequestHandler
{
	private sealed class FocusFenseResourceRequestHandler : ResourceRequestHandler
	{
		[CompilerGenerated]
		private IFocusFensePolicy _003Crules_003EP;

		[CompilerGenerated]
		private Func<Uri, GoogleSearchEarlyPolicy>? _003CearlySearchPolicy_003EP;

		private readonly WebAppSpec? _appSpec;

		public FocusFenseResourceRequestHandler(IFocusFensePolicy rules, Func<Uri, GoogleSearchEarlyPolicy>? earlySearchPolicy, WebAppSpec? appSpec = null)
		{
			_003Crules_003EP = rules;
			_003CearlySearchPolicy_003EP = earlySearchPolicy;
			_appSpec = appSpec;
		}

		protected override CefReturnValue OnBeforeResourceLoad(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, IRequestCallback callback)
		{
			if (_appSpec != null && !_appSpec.IsSubresourceAllowed(request.Url))
			{
				Program.QaLog($"3F App lockdown cancelled resource app={_appSpec.Id} url={request.Url}");
				return CefReturnValue.Cancel;
			}
			if (FocusFenseNavigationPolicy.DecideResource(request.Url, _003Crules_003EP) == ResourcePolicyAction.Cancel)
			{
				return CefReturnValue.Cancel;
			}
			if (_003CearlySearchPolicy_003EP != null && request.Method == "GET" && Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? result) && GoogleSerpPrepaintGuard.IsGoogleSearchResults(result))
			{
				try
				{
					GoogleSearchEarlyPolicy googleSearchEarlyPolicy = _003CearlySearchPolicy_003EP(result);
					if (googleSearchEarlyPolicy.ExpiresAt > DateTimeOffset.UtcNow)
					{
						PreparePolicyAsync(chromiumWebBrowser, googleSearchEarlyPolicy);
						return CefReturnValue.Continue;
					}
				}
				catch (Exception ex)
				{
					Program.QaLog("Google early policy preparation unavailable type=" + ex.GetType().Name);
				}
			}
			return CefReturnValue.Continue;
		}

		private async Task PreparePolicyAsync(IWebBrowser browser, GoogleSearchEarlyPolicy policy)
		{
			try
			{
				await GoogleSearchEarlyInstaller.PrepareAsync(browser, policy).WaitAsync(TimeSpan.FromMilliseconds(1500.0)).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (Exception ex)
			{
				Program.QaLog("Google early policy registration failed; existing load-end guard retained type=" + ex.GetType().Name);
			}
		}
	}

	private readonly IFocusFensePolicy _rules;

	private readonly Action<string> _blocked;

	private readonly Action? _openAppearance;

	private readonly Action<string, bool>? _openInTab;

	private readonly Action<string, bool, WindowOpenDisposition>? _observeTabIntent;

	private readonly Func<Uri, GoogleSearchEarlyPolicy>? _earlySearchPolicy;

	private readonly WebAppSpec? _appSpec;

	public FocusFenseNavigationHandler(IFocusFensePolicy rules, Action<string> blocked, Action? openAppearance = null, Action<string, bool>? openInTab = null, Action<string, bool, WindowOpenDisposition>? observeTabIntent = null, Func<Uri, GoogleSearchEarlyPolicy>? earlySearchPolicy = null, WebAppSpec? appSpec = null)
	{
		_rules = rules;
		_blocked = blocked;
		_openAppearance = openAppearance;
		_openInTab = openInTab;
		_observeTabIntent = observeTabIntent;
		_earlySearchPolicy = earlySearchPolicy;
		_appSpec = appSpec;
	}

	private bool TryRouteSearchOutOfPopup(int browserId, string targetUrl)
	{
		if (_openInTab == null || !Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? uri))
		{
			return false;
		}
		string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
		bool pinterest = host == "pinterest.com" || host.EndsWith(".pinterest.com", StringComparison.OrdinalIgnoreCase)
			|| host == "pinterest.co.kr" || host.EndsWith(".pinterest.co.kr", StringComparison.OrdinalIgnoreCase);
		bool search = GoogleSerpPrepaintGuard.IsGoogleSearchResults(uri);
		if (!pinterest && !search)
		{
			return false;
		}
		_openInTab(targetUrl, false);
		DedicatedPopupHostRegistry.NotifyBlocked(browserId, "검색·Pinterest는 FF 적용 메인 탭에서 열림");
		_blocked("검색과 Pinterest를 FF 규칙이 적용되는 3F 메인 탭에서 열었습니다.");
		Program.QaLog($"3F popup search routed to protected main tab id={browserId} url={targetUrl}");
		return true;
	}

	protected override bool OnOpenUrlFromTab(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, string targetUrl, WindowOpenDisposition targetDisposition, bool userGesture)
	{
		try
		{
			_observeTabIntent?.Invoke(targetUrl, userGesture, targetDisposition);
		}
		catch
		{
		}
		if (browser.IsPopup && userGesture && TryRouteSearchOutOfPopup(browser.Identifier, targetUrl))
		{
			return true;
		}
		if (browser.IsPopup)
		{
			Program.QaLog($"3F dedicated popup blocked open-url-from-tab disposition={targetDisposition} url={targetUrl}");
			DedicatedPopupHostRegistry.NotifyBlocked(browser.Identifier, "새 탭·창 열기 차단됨");
			_blocked("🔒 3F 결제·인증 전용 팝업에서는 새 탭이나 외부 창을 열 수 없습니다.");
			return true;
		}
		if (_appSpec != null)
		{
			if (_appSpec.IsTopLevelNavigationAllowed(targetUrl))
			{
				chromiumWebBrowser.LoadUrl(targetUrl);
			}
			else
			{
				Program.QaLog($"3F App lockdown blocked open-url-from-tab app={_appSpec.Id} url={targetUrl}");
				_blocked($"3F App 잠금: '{_appSpec.Name}'에서는 외부 사이트나 새 탭으로 이동할 수 없습니다.");
			}
			return true;
		}
		if (ExternalProtocolLauncher.TryLaunchExternalProtocol(targetUrl))
		{
			Program.QaLog($"CEF open-url-from-tab routed to external OS protocol: {targetUrl}");
			return true;
		}
		if (!BrowserPopupHandler.IsTabDisposition(targetDisposition))
		{
			return base.OnOpenUrlFromTab(chromiumWebBrowser, browser, frame, targetUrl, targetDisposition, userGesture);
		}
		if (!BrowserPopupHandler.TryResolveTabNavigation(targetUrl, targetDisposition, userGesture, out string url, out bool openInBackground) || _openInTab == null)
		{
			Program.QaLog($"CEF open-url-from-tab cancelled disposition={targetDisposition} userGesture={userGesture} reason=unsafe-or-unroutable");
			return true;
		}
		_openInTab(url, openInBackground);
		Program.QaLog($"CEF open-url-from-tab routed disposition={targetDisposition} userGesture={userGesture} background={openInBackground}");
		return true;
	}

	private static bool IsDisallowedPopupInternalUrl(string? url)
	{
		if (string.IsNullOrWhiteSpace(url))
		{
			return false;
		}
		if (url.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? result))
		{
			return false;
		}
		return result.Scheme.Equals("chrome", StringComparison.OrdinalIgnoreCase)
			|| result.Scheme.Equals("devtools", StringComparison.OrdinalIgnoreCase)
			|| result.Scheme.Equals("chrome-untrusted", StringComparison.OrdinalIgnoreCase)
			|| result.Scheme.Equals("edge", StringComparison.OrdinalIgnoreCase)
			|| result.Scheme.Equals(Uri.UriSchemeFile, StringComparison.OrdinalIgnoreCase);
	}

	protected override bool OnBeforeBrowse(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, bool userGesture, bool isRedirect)
	{
		string url = request.Url;
		if (browser.IsPopup)
		{
			UnmanagedChromiumWindowGuard.RegisterAuthorizedPopupBrowser(browser);
			if (frame.IsMain && IsDisallowedPopupInternalUrl(url))
			{
				Program.QaLog($"FocusFense popup navigation blocked internal scheme url={url}");
				DedicatedPopupHostRegistry.NotifyBlocked(browser.Identifier, "내부 페이지·로컬 파일 차단됨");
				_blocked("🔒 3F 전용 팝업 보안 차단: 설정·새 탭·개발자 도구·로컬 파일 열기는 허용되지 않습니다.");
				return true;
			}
		}
		if (_appSpec != null)
		{
			if (ExternalProtocolLauncher.IsExternalProtocol(url, out string blockedScheme))
			{
				Program.QaLog($"3F App lockdown blocked external protocol app={_appSpec.Id} scheme={blockedScheme} url={url}");
				_blocked($"3F App 잠금: 외부 앱/프로토콜({blockedScheme}:) 실행이 차단되었습니다.");
				return true;
			}
			if (frame.IsMain && !_appSpec.IsTopLevelNavigationAllowed(url))
			{
				Program.QaLog($"3F App lockdown blocked top-level navigation app={_appSpec.Id} url={url}");
				_blocked($"3F App 잠금: '{_appSpec.Name}' 전용 창에서는 허용되지 않은 사이트로 이동할 수 없습니다.");
				return true;
			}
		}
		if (ExternalProtocolLauncher.TryLaunchExternalProtocol(url))
		{
			Program.QaLog($"CEF OnBeforeBrowse routed to external OS protocol: {url}");
			return true;
		}
		if (browser.IsPopup && frame.IsMain)
		{
			if (TryRouteSearchOutOfPopup(browser.Identifier, url))
			{
				return true;
			}
			if (BrowserPopupHandler.IsFocusFenseSensitivePopupTarget(url))
			{
				Program.QaLog($"3F dedicated popup cancelled sensitive navigation url={url}");
				DedicatedPopupHostRegistry.NotifyBlocked(browser.Identifier, "구글 검색·외부 포털 차단됨");
				_blocked("🔒 3F 전용 팝업 차단: 구글 검색·유튜브·웹툰·외부 검색 이동은 팝업에서 허용되지 않습니다.");
				return true;
			}
			if (!BrowserPopupHandler.IsAllowedSpecialPopupDestination(browser.Identifier, url, isRedirect, out string denyReason))
			{
				Program.QaLog($"3F dedicated popup blocked out-of-scope navigation id={browser.Identifier} url={url} reason={denyReason}");
				DedicatedPopupHostRegistry.NotifyBlocked(browser.Identifier, denyReason);
				_blocked($"🔒 3F 결제·특이케이스 전용 팝업 잠금: {denyReason}");
				return true;
			}
			DedicatedPopupHostRegistry.UpdateLocation(browser.Identifier, url);
		}
		NavigationPolicyDecision navigationPolicyDecision = FocusFenseNavigationPolicy.DecideNavigation(url, _rules);
		FocusFenseRuleAdapter? focusFenseRuleAdapter = null;
		bool isHttp = false;
		if (frame.IsMain)
		{
			focusFenseRuleAdapter = _rules as FocusFenseRuleAdapter;
			if (focusFenseRuleAdapter != null && Uri.TryCreate(url, UriKind.Absolute, out Uri? result))
			{
				isHttp = result.Scheme == "http" || result.Scheme == "https";
			}
		}
		if (isHttp && focusFenseRuleAdapter != null)
		{
			string? text = navigationPolicyDecision.Action switch
			{
				NavigationPolicyAction.Block => "blocked",
				NavigationPolicyAction.Rewrite => "rewritten",
				NavigationPolicyAction.OpenAppearance => null,
				_ => "allowed",
			};
			if (text != null)
			{
				focusFenseRuleAdapter.ReportNavigationDecisionAsync(text);
			}
		}
		Program.QaLog($"CEF navigation decision action={navigationPolicyDecision.Action} host={(Uri.TryCreate(url, UriKind.Absolute, out Uri? result2) ? result2.IdnHost : "invalid")}");
		switch (navigationPolicyDecision.Action)
		{
		case NavigationPolicyAction.OpenAppearance:
			_openAppearance?.Invoke();
			return true;
		case NavigationPolicyAction.Block:
			if (browser.IsPopup)
			{
				DedicatedPopupHostRegistry.NotifyBlocked(browser.Identifier, "FocusFense 규칙 차단됨");
			}
			_blocked(navigationPolicyDecision.Message ?? "blocked by FocusFense");
			return true;
		case NavigationPolicyAction.Rewrite:
			if ((object)navigationPolicyDecision.Replacement != null)
			{
				browser.MainFrame.LoadUrl(navigationPolicyDecision.Replacement.AbsoluteUri);
			}
			return true;
		default:
			return false;
		}
	}

	protected override IResourceRequestHandler GetResourceRequestHandler(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, bool isNavigation, bool isDownload, string requestInitiator, ref bool disableDefaultHandling)
	{
		return new FocusFenseResourceRequestHandler(_rules, (isNavigation && frame.IsMain) ? _earlySearchPolicy : null, _appSpec);
	}
}

