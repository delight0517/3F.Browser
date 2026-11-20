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

		public FocusFenseResourceRequestHandler(IFocusFensePolicy rules, Func<Uri, GoogleSearchEarlyPolicy>? earlySearchPolicy)
		{
			_003Crules_003EP = rules;
			_003CearlySearchPolicy_003EP = earlySearchPolicy;
			
		}

		protected override CefReturnValue OnBeforeResourceLoad(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, IRequestCallback callback)
		{
			if (FocusFenseNavigationPolicy.DecideResource(request.Url, _003Crules_003EP) == ResourcePolicyAction.Cancel)
			{
				return CefReturnValue.Cancel;
			}
			if (_003CearlySearchPolicy_003EP != null && request.Method == "GET" && Uri.TryCreate(request.Url, UriKind.Absolute, out Uri result) && GoogleSerpPrepaintGuard.IsGoogleSearchResults(result))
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

	public FocusFenseNavigationHandler(IFocusFensePolicy rules, Action<string> blocked, Action? openAppearance = null, Action<string, bool>? openInTab = null, Action<string, bool, WindowOpenDisposition>? observeTabIntent = null, Func<Uri, GoogleSearchEarlyPolicy>? earlySearchPolicy = null)
	{
		_rules = rules;
		_blocked = blocked;
		_openAppearance = openAppearance;
		_openInTab = openInTab;
		_observeTabIntent = observeTabIntent;
		_earlySearchPolicy = earlySearchPolicy;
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

	protected override bool OnBeforeBrowse(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, bool userGesture, bool isRedirect)
	{
		string url = request.Url;
		if (ExternalProtocolLauncher.TryLaunchExternalProtocol(url))
		{
			Program.QaLog($"CEF OnBeforeBrowse routed to external OS protocol: {url}");
			return true;
		}
		if (browser.IsPopup && BrowserPopupHandler.IsFocusFenseSensitivePopupTarget(url))
		{
			_openInTab?.Invoke(url, arg2: false);
			_blocked("Chromium 팝업 차단: 웹툰·유튜브·구글 검색은 3F 브라우저 탭에서만 이용 가능합니다.");
			return true;
		}
		NavigationPolicyDecision navigationPolicyDecision = FocusFenseNavigationPolicy.DecideNavigation(url, _rules);
		FocusFenseRuleAdapter focusFenseRuleAdapter = default(FocusFenseRuleAdapter);
		int num;
		Uri result = default(Uri);
		if (frame.IsMain)
		{
			focusFenseRuleAdapter = _rules as FocusFenseRuleAdapter;
			if (focusFenseRuleAdapter != null)
			{
				num = (Uri.TryCreate(url, UriKind.Absolute, out result) ? 1 : 0);
				goto IL_006d;
			}
		}
		num = 0;
		goto IL_006d;
		IL_006d:
		bool flag = (byte)num != 0;
		if (flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			string text = navigationPolicyDecision.Action switch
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
		Program.QaLog($"CEF navigation decision action={navigationPolicyDecision.Action} host={(Uri.TryCreate(url, UriKind.Absolute, out Uri result2) ? result2.IdnHost : "invalid")}");
		switch (navigationPolicyDecision.Action)
		{
		case NavigationPolicyAction.OpenAppearance:
			_openAppearance?.Invoke();
			return true;
		case NavigationPolicyAction.Block:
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
		return new FocusFenseResourceRequestHandler(_rules, (isNavigation && frame.IsMain) ? _earlySearchPolicy : null);
	}
}
