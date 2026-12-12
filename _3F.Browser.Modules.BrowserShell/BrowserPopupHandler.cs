using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CefSharp;
using CefSharp.Handler;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class BrowserPopupHandler : LifeSpanHandler
{
	internal sealed class PopupSessionScope
	{
		internal string OpenerHost { get; }
		internal string? InitialTargetHost { get; set; }
		internal DedicatedPopupForm? HostForm { get; }
		internal int Width { get; }
		internal int Height { get; }

		internal PopupSessionScope(string openerHost, string? initialTargetHost, DedicatedPopupForm? hostForm, int width, int height)
		{
			OpenerHost = openerHost;
			InitialTargetHost = initialTargetHost;
			HostForm = hostForm;
			Width = width;
			Height = height;
		}
	}

	private static readonly ConcurrentQueue<PopupSessionScope> PendingScopes = new();
	private static readonly ConcurrentDictionary<int, PopupSessionScope> ActiveScopes = new();

	private static readonly HashSet<string> GoogleAllowedAuthOrPayHosts = new(StringComparer.OrdinalIgnoreCase)
	{
		"accounts.google.com",
		"accounts.youtube.com",
		"myaccount.google.com",
		"pay.google.com",
		"payments.google.com",
		"wallet.google.com",
		"recaptcha.net",
		"www.recaptcha.net"
	};

	private static readonly string[] DisallowedPopupHosts =
	{
		"youtube.com",
		"youtu.be",
		"youtube-nocookie.com",
		"bing.com",
		"duckduckgo.com",
		"search.naver.com",
		"m.search.naver.com",
		"search.daum.net",
		"m.search.daum.net",
		"search.yahoo.com",
		"search.zum.com",
		"baidu.com",
		"perplexity.ai",
		"kagi.com",
		"ecosia.org",
		"startpage.com",
		"comic.naver.com",
		"webtoon.kakao.com",
		"webtoon.naver.com",
		"page.kakao.com",
		"series.naver.com",
		"toptoon.com",
		"lezhin.com",
		"toomics.com",
		"bomtoon.com",
		"mrblue.com",
		"twitch.tv",
		"chzzk.naver.com",
		"sooplive.co.kr",
		"afreecatv.com",
		"netflix.com",
		"tving.com",
		"wavve.com",
		"coupangplay.com",
		"disneyplus.com",
		"tiktok.com",
		"instagram.com",
		"facebook.com",
		"x.com",
		"twitter.com",
		"reddit.com",
		"namu.wiki",
		"dcinside.com",
		"fmkorea.com",
		"arca.live",
		"ruliweb.com",
		"inven.co.kr"
	};

	private static readonly string[] AllowedPaymentAndAuthSuffixes =
	{
		"paypal.com",
		"paypalobjects.com",
		"stripe.com",
		"adyen.com",
		"braintreegateway.com",
		"xsolla.com",
		"paymentwall.com",
		"checkout.com",
		"klarna.com",
		"wise.com",
		"payoneer.com",
		"skrill.com",
		"paysafecard.com",
		"tosspayments.com",
		"toss.im",
		"kakaopay.com",
		"pay.kakao.com",
		"pay.naver.com",
		"order.pay.naver.com",
		"nicepay.co.kr",
		"inicis.com",
		"kcp.co.kr",
		"nhnkcp.co.kr",
		"danalpay.com",
		"teledit.com",
		"allatpay.com",
		"ksnet.co.kr",
		"smartropay.co.kr",
		"settlebank.co.kr",
		"hectofinancial.co.kr",
		"eximbay.com",
		"portone.io",
		"iamport.kr",
		"kftc.or.kr",
		"payco.com",
		"samsungcard.com",
		"shinhancard.com",
		"kbcard.com",
		"hyundaicard.com",
		"lottecard.co.kr",
		"bccard.com",
		"hanacard.co.kr",
		"wooricard.com",
		"nhcard.com",
		"citibank.co.kr",
		"kakaobank.com",
		"kbanknow.com",
		"tossbank.com",
		"kbstar.com",
		"shinhan.com",
		"wooribank.com",
		"kebhana.com",
		"ibk.co.kr",
		"nonghyup.com",
		"accounts.google.com",
		"myaccount.google.com",
		"pay.google.com",
		"payments.google.com",
		"wallet.google.com",
		"appleid.apple.com",
		"idmsa.apple.com",
		"login.microsoftonline.com",
		"login.live.com",
		"account.live.com",
		"accounts.kakao.com",
		"kauth.kakao.com",
		"nid.naver.com",
		"niceid.co.kr",
		"checkplus.co.kr",
		"siren24.com",
		"ok-name.co.kr",
		"kcb4u.com",
		"passauth.co.kr",
		"mobilians.co.kr",
		"danal.co.kr",
		"hcaptcha.com",
		"challenges.cloudflare.com",
		"turnstile.cloudflare.com",
		"recaptcha.net",
		"arkoselabs.com",
		"funcaptcha.com"
	};

	private static readonly string[] AllowedSpecialPopupHostPrefixes =
	{
		"pay.",
		"payment.",
		"payments.",
		"checkout.",
		"billing.",
		"pg.",
		"acs.",
		"v3d.",
		"mpi.",
		"3ds.",
		"auth.",
		"oauth.",
		"sso.",
		"login.",
		"signin.",
		"cert.",
		"verify.",
		"pass.",
		"idcheck."
	};

	[CompilerGenerated]
	private Action<string, bool> _003CopenInTab_003EP;

	[CompilerGenerated]
	private Action<string, bool, WindowOpenDisposition, string>? _003CobservePopupAttempt_003EP;

	[CompilerGenerated]
	private Action<int>? _003CbrowserClosed_003EP;

	internal const string ModuleId = "3f.browser.popup-routing";

	internal const string ApiVersion = "1.0.0";

	internal const string ManagedBackgroundTargetPrefix = "__3f_background_tab_";

	private readonly WebAppSpec? _appSpec;

	private readonly Action<string>? _appBlocked;

	public BrowserPopupHandler(Action<string, bool> openInTab, Action<string, bool, WindowOpenDisposition, string>? observePopupAttempt = null, Action<int>? browserClosed = null, WebAppSpec? appSpec = null, Action<string>? appBlocked = null)
	{
		_003CopenInTab_003EP = openInTab;
		_003CobservePopupAttempt_003EP = observePopupAttempt;
		_003CbrowserClosed_003EP = browserClosed;
		_appSpec = appSpec;
		_appBlocked = appBlocked;
		DedicatedPopupHostRegistry.AttachOwnerFromCurrentThread();
	}

	protected override void OnAfterCreated(IWebBrowser chromiumWebBrowser, IBrowser browser)
	{
		base.OnAfterCreated(chromiumWebBrowser, browser);
		if (browser.IsPopup)
		{
			Program.QaLog($"CEF browser OnAfterCreated id={browser.Identifier} popup=True");
			if (PendingScopes.TryDequeue(out PopupSessionScope? scope))
			{
				ActiveScopes[browser.Identifier] = scope;
				if (scope.HostForm != null)
				{
					DedicatedPopupHostRegistry.BindBrowser(browser.Identifier, browser, scope.HostForm, scope.InitialTargetHost != null ? "https://" + scope.InitialTargetHost : null, scope.Width, scope.Height);
				}
			}
			UnmanagedChromiumWindowGuard.RegisterAuthorizedPopupBrowser(browser);
		}
	}

	protected override bool DoClose(IWebBrowser chromiumWebBrowser, IBrowser browser)
	{
		if (browser.IsPopup)
		{
			Program.QaLog($"CEF popup DoClose id={browser.Identifier} allowCefClose=False");
			return false;
		}
		bool flag = base.DoClose(chromiumWebBrowser, browser);
		Program.QaLog($"CEF browser DoClose id={browser.Identifier} popup=False allowCefClose={flag}");
		return flag;
	}

	protected override void OnBeforeClose(IWebBrowser chromiumWebBrowser, IBrowser browser)
	{
		int identifier = browser.Identifier;
		Program.QaLog($"CEF browser OnBeforeClose id={identifier} popup={browser.IsPopup}");
		if (browser.IsPopup)
		{
			ActiveScopes.TryRemove(identifier, out _);
			DedicatedPopupHostRegistry.CloseForBrowser(identifier);
		}
		UnmanagedChromiumWindowGuard.UnregisterAuthorizedPopupBrowser(identifier);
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
		if (!userGesture || string.IsNullOrWhiteSpace(targetUrl) || !Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? result) || (result.Scheme != Uri.UriSchemeHttp && result.Scheme != Uri.UriSchemeHttps) || string.IsNullOrWhiteSpace(result.Host) || !string.IsNullOrEmpty(result.UserInfo))
		{
			return false;
		}
		url = result.AbsoluteUri;
		return true;
	}

	internal static bool IsHongikMediaPopupUrl(string? targetUrl)
	{
		if (string.IsNullOrWhiteSpace(targetUrl) || !Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? uri))
		{
			return false;
		}
		if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(uri.UserInfo))
		{
			return false;
		}
		string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
		if (host != "cn2.hongik.ac.kr" && !host.EndsWith(".hongik.ac.kr", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return uri.AbsolutePath.StartsWith("/mod/vod/", StringComparison.OrdinalIgnoreCase);
	}

	private static bool TryOpenHongikMediaPopup(IBrowser browser, string targetUrl, int width, int height)
	{
		if (!DedicatedPopupHostRegistry.TryAcquireOrCreateMediaForm(out DedicatedPopupForm? form) || form == null)
		{
			return false;
		}
		ICookieManager? cm = null;
		try
		{
			cm = browser.GetHost()?.RequestContext?.GetCookieManager(null)
				?? Cef.GetGlobalRequestContext()?.GetCookieManager(null);
		}
		catch
		{
			cm = Cef.GetGlobalRequestContext()?.GetCookieManager(null);
		}
		form.ShowMediaPendingAsync(targetUrl, width, height);
		_ = Task.Run(async delegate
		{
			string cookiesJson = "[]";
			try
			{
				if (cm != null)
				{
					var collected = new List<Cookie>();
					var seen = new HashSet<string>(StringComparer.Ordinal);
					string[] probeUrls = { targetUrl, "https://cn2.hongik.ac.kr/", "https://hongik.ac.kr/" };
					foreach (string probeUrl in probeUrls)
					{
						try
						{
							List<Cookie> list = await cm.VisitUrlCookiesAsync(probeUrl, includeHttpOnly: true).WaitAsync(TimeSpan.FromSeconds(5.0)).ConfigureAwait(continueOnCapturedContext: false);
							foreach (Cookie c in list)
							{
								string domain = string.IsNullOrWhiteSpace(c.Domain) ? "cn2.hongik.ac.kr" : c.Domain;
								string trimmedHost = domain.TrimStart('.').ToLowerInvariant();
								if (trimmedHost != "hongik.ac.kr" && !trimmedHost.EndsWith(".hongik.ac.kr", StringComparison.OrdinalIgnoreCase))
								{
									continue;
								}
								string path = string.IsNullOrEmpty(c.Path) ? "/" : c.Path;
								string key = $"{c.Name}\n{domain}\n{path}";
								if (seen.Add(key))
								{
									collected.Add(new Cookie
									{
										Name = c.Name,
										Value = c.Value,
										Domain = domain,
										Path = path,
										Secure = c.Secure,
										HttpOnly = c.HttpOnly,
										SameSite = c.SameSite,
										Expires = c.Expires
									});
								}
							}
						}
						catch
						{
						}
					}
					var payload = new List<object>(collected.Count);
					foreach (Cookie c in collected)
					{
						string sameSite = c.SameSite switch
						{
							CefSharp.Enums.CookieSameSite.NoRestriction => c.Secure ? "none" : "lax",
							CefSharp.Enums.CookieSameSite.StrictMode => "strict",
							_ => "lax"
						};
						double? expires = c.Expires.HasValue
							? (double)new DateTimeOffset(c.Expires.Value.ToUniversalTime()).ToUnixTimeSeconds()
							: (double?)null;
						payload.Add(new
						{
							name = c.Name,
							value = c.Value,
							domain = c.Domain,
							path = c.Path,
							secure = c.Secure,
							httpOnly = c.HttpOnly,
							sameSite,
							expires
						});
					}
					cookiesJson = JsonSerializer.Serialize(payload);
					Program.QaLog($"3F Rust media WebView2 prepared hongik cookies count={payload.Count}");
				}
			}
			catch (Exception ex)
			{
				Program.QaLog($"3F Rust media cookie read failed type={ex.GetType().Name}");
			}
			form.AttachMediaWebViewAsync(targetUrl, cookiesJson);
		});
		return true;
	}

	private static bool IsTransientBlankTarget(string? targetUrl)
	{
		if (string.IsNullOrWhiteSpace(targetUrl))
		{
			return true;
		}
		if (Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? result) && result.Scheme.Equals("about", StringComparison.OrdinalIgnoreCase) && result.Host.Length == 0)
		{
			return result.AbsolutePath.Equals("blank", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private static bool IsSafeWebPopupUrl(string? targetUrl)
	{
		if (string.IsNullOrWhiteSpace(targetUrl) || !Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? result))
		{
			return false;
		}
		return (result.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) || result.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)) && !string.IsNullOrWhiteSpace(result.Host) && string.IsNullOrEmpty(result.UserInfo);
	}

	private static bool MatchesHostOrSubdomain(string host, string suffix)
	{
		return host.Equals(suffix, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsGoogleDomain(string host)
	{
		return Regex.IsMatch(host, @"^(?:.*\.)?google\.(?:com|[a-z]{2}|co\.[a-z]{2}|com\.[a-z]{2})$", RegexOptions.CultureInvariant)
			|| host.Equals("goo.gl", StringComparison.OrdinalIgnoreCase)
			|| host.EndsWith(".goo.gl", StringComparison.OrdinalIgnoreCase)
			|| host.Equals("g.co", StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsYandexDomain(string host)
	{
		return Regex.IsMatch(host, @"^(?:.*\.)?yandex\.(?:com|ru|[a-z]{2}|com\.[a-z]{2})$", RegexOptions.CultureInvariant);
	}

	/// <summary>
	/// Blocks ALL Google Search / Google general portals, other search engines, video/streaming,
	/// webtoons, and SNS from opening or navigating inside popups, while permitting verified
	/// Google auth/pay endpoints (accounts.google.com, pay.google.com, etc.).
	/// </summary>
	internal static bool IsFocusFenseSensitivePopupTarget(string? targetUrl)
	{
		if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? result) || (!result.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) && !result.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)) || !string.IsNullOrEmpty(result.UserInfo))
		{
			return false;
		}
		string host = result.IdnHost.TrimEnd('.').ToLowerInvariant();
		if (GoogleAllowedAuthOrPayHosts.Contains(host))
		{
			return false;
		}
		if (IsGoogleDomain(host) || IsYandexDomain(host))
		{
			return true;
		}
		foreach (string blocked in DisallowedPopupHosts)
		{
			if (MatchesHostOrSubdomain(host, blocked))
			{
				return true;
			}
		}
		string path = Uri.UnescapeDataString(result.AbsolutePath).ToLowerInvariant();
		if (path.Equals("/search", StringComparison.OrdinalIgnoreCase) && (host.Contains("search.") || host.EndsWith("naver.com") || host.EndsWith("daum.net") || host.EndsWith("yahoo.com")))
		{
			return true;
		}
		return false;
	}

	private static string GetRegistrableDomain(string host)
	{
		string h = host.TrimEnd('.').ToLowerInvariant();
		string[] parts = h.Split('.', StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length <= 2)
		{
			return h;
		}
		string sld = parts[^2];
		if ((sld == "co" || sld == "or" || sld == "go" || sld == "ac" || sld == "ne" || sld == "pe" || sld == "re") && parts.Length >= 3)
		{
			return $"{parts[^3]}.{parts[^2]}.{parts[^1]}";
		}
		return $"{parts[^2]}.{parts[^1]}";
	}

	private static bool AreRelatedDomains(string hostA, string hostB)
	{
		if (string.IsNullOrWhiteSpace(hostA) || string.IsNullOrWhiteSpace(hostB))
		{
			return false;
		}
		string regA = GetRegistrableDomain(hostA);
		string regB = GetRegistrableDomain(hostB);
		if (string.Equals(regA, regB, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		bool aSteam = regA is "steamgames.com" or "steampowered.com" or "steamcommunity.com" or "valvesoftware.com";
		bool bSteam = regB is "steamgames.com" or "steampowered.com" or "steamcommunity.com" or "valvesoftware.com";
		return aSteam && bSteam;
	}

	internal static bool IsPaymentOrSpecialAuthUri(Uri uri)
	{
		string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
		if (GoogleAllowedAuthOrPayHosts.Contains(host))
		{
			return true;
		}
		foreach (string suffix in AllowedPaymentAndAuthSuffixes)
		{
			if (MatchesHostOrSubdomain(host, suffix))
			{
				return true;
			}
		}
		foreach (string prefix in AllowedSpecialPopupHostPrefixes)
		{
			if (host.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		string path = Uri.UnescapeDataString(uri.AbsolutePath).ToLowerInvariant();
		if (MatchesHostOrSubdomain(host, "github.com") && (path.StartsWith("/login") || path.StartsWith("/sessions")))
		{
			return true;
		}
		if (MatchesHostOrSubdomain(host, "discord.com") && (path.StartsWith("/oauth2") || path.StartsWith("/login")))
		{
			return true;
		}
		return false;
	}

	/// <summary>
	/// Enforces strict 3F dedicated payment / special-case popup confinement:
	/// inside a popup, only same-scope opener/initial hosts and verified payment/auth flows may navigate.
	/// Google Search and all unrelated sites are strictly blocked.
	/// </summary>
	internal static bool IsAllowedSpecialPopupDestination(int browserId, string? targetUrl, bool isRedirect, out string reason)
	{
		reason = string.Empty;
		if (string.IsNullOrWhiteSpace(targetUrl))
		{
			return true;
		}
		if (Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? uri))
		{
			if (uri.Scheme.Equals("about", StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals("blob", StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
			if (IsFocusFenseSensitivePopupTarget(targetUrl))
			{
				reason = "구글 검색·외부 검색·영상/포털 차단";
				return false;
			}
			if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) && !uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
			{
				reason = "허용되지 않은 스킴 차단";
				return false;
			}
			if (IsPaymentOrSpecialAuthUri(uri))
			{
				return true;
			}
			string targetHost = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
			if (ActiveScopes.TryGetValue(browserId, out PopupSessionScope? scope))
			{
				if (string.IsNullOrWhiteSpace(scope.InitialTargetHost))
				{
					scope.InitialTargetHost = targetHost;
					return true;
				}
				if (AreRelatedDomains(targetHost, scope.InitialTargetHost) || AreRelatedDomains(targetHost, scope.OpenerHost))
				{
					return true;
				}
				if (isRedirect)
				{
					scope.InitialTargetHost = targetHost;
					return true;
				}
				reason = $"결제·인증 범위({scope.InitialTargetHost}) 외 이탈 차단";
				return false;
			}
			reason = "결제·인증 전용 팝업 외 이동 차단";
			return false;
		}
		return false;
	}

	internal static bool EvaluateSpecialPopupTargetForTest(string openerUrl, string initialPopupUrl, string nextUrl)
	{
		if (IsFocusFenseSensitivePopupTarget(nextUrl))
		{
			return false;
		}
		if (!Uri.TryCreate(nextUrl, UriKind.Absolute, out Uri? nextUri))
		{
			return false;
		}
		if (IsPaymentOrSpecialAuthUri(nextUri))
		{
			return true;
		}
		string openerHost = Uri.TryCreate(openerUrl, UriKind.Absolute, out Uri? oUri) ? oUri.IdnHost : string.Empty;
		string initHost = Uri.TryCreate(initialPopupUrl, UriKind.Absolute, out Uri? iUri) ? iUri.IdnHost : string.Empty;
		return AreRelatedDomains(nextUri.IdnHost, initHost) || AreRelatedDomains(nextUri.IdnHost, openerHost);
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

	private static string TryGetSafeFrameUrl(IFrame? frame)
	{
		try
		{
			if (frame != null && frame.IsValid)
			{
				return frame.Url ?? string.Empty;
			}
		}
		catch
		{
		}
		return string.Empty;
	}

	protected override bool OnBeforePopup(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, string targetUrl, string targetFrameName, WindowOpenDisposition targetDisposition, bool userGesture, IPopupFeatures popupFeatures, IWindowInfo windowInfo, IBrowserSettings browserSettings, ref bool noJavascriptAccess, out IWebBrowser newBrowser)
	{
		newBrowser = null!;
		try
		{
			try
			{
				_003CobservePopupAttempt_003EP?.Invoke(targetUrl, userGesture, targetDisposition, targetFrameName);
			}
			catch
			{
			}
			if (_appSpec != null)
			{
				if (!string.IsNullOrWhiteSpace(targetUrl) && _appSpec.IsTopLevelNavigationAllowed(targetUrl))
				{
					chromiumWebBrowser.LoadUrl(targetUrl);
				}
				else
				{
					Program.QaLog($"3F App lockdown blocked popup app={_appSpec.Id} url={targetUrl}");
					_appBlocked?.Invoke($"3F App 잠금: '{_appSpec.Name}'에서는 새 창이나 외부 팝업을 열 수 없습니다.");
				}
				return true;
			}
			if (ExternalProtocolLauncher.TryLaunchExternalProtocol(targetUrl))
			{
				Program.QaLog($"CEF popup routed to external OS protocol: {targetUrl}");
				return true;
			}
			if (browser.IsPopup)
			{
				if (!IsAllowedSpecialPopupDestination(browser.Identifier, targetUrl, isRedirect: false, out string denyReason))
				{
					Program.QaLog($"CEF nested popup blocked inside special popup id={browser.Identifier} url={targetUrl} reason={denyReason}");
					DedicatedPopupHostRegistry.NotifyBlocked(browser.Identifier, denyReason);
					_appBlocked?.Invoke($"🔒 3F 전용 팝업 잠금: {denyReason}");
					return true;
				}
			}
			bool flag = targetFrameName.StartsWith("__3f_background_tab_", StringComparison.Ordinal);
			bool value = IsTabDisposition(targetDisposition);
			if (!flag && !browser.IsPopup && IsHongikMediaPopupUrl(targetUrl))
			{
				int pw = (popupFeatures?.Width is int fw && fw > 0) ? fw : 1005;
				int ph = (popupFeatures?.Height is int fh && fh > 0) ? fh : 755;
				if (TryOpenHongikMediaPopup(browser, targetUrl, pw, ph))
				{
					Program.QaLog($"CEF popup routed to Rust WebView2 media host url={targetUrl}");
					return true;
				}
			}
			if (!flag && !browser.IsPopup && (IsTransientBlankTarget(targetUrl) || (!value && !IsFocusFenseSensitivePopupTarget(targetUrl) && IsSafeWebPopupUrl(targetUrl))))
			{
				string openerUrl = TryGetSafeFrameUrl(frame);
				string openerHost = Uri.TryCreate(openerUrl, UriKind.Absolute, out Uri? fUri) ? fUri.IdnHost.TrimEnd('.').ToLowerInvariant() : string.Empty;
				string? initialTargetHost = Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? tUri) && (tUri.Scheme == Uri.UriSchemeHttp || tUri.Scheme == Uri.UriSchemeHttps)
					? tUri.IdnHost.TrimEnd('.').ToLowerInvariant()
					: null;
				BrowserCrashReporter.RecordBreadcrumb("Popup", $"DedicatedPopup opener={openerHost} target={initialTargetHost ?? "about:blank"}");
				int pw = (popupFeatures?.Width is int fw && fw > 0) ? fw : 540;
				int ph = (popupFeatures?.Height is int fh && fh > 0) ? fh : 640;
				DedicatedPopupForm? hostForm = null;
				if (DedicatedPopupHostRegistry.TryAcquireStandby(out DedicatedPopupForm? acquired, out nint viewportHandle) && viewportHandle != 0)
				{
					windowInfo.SetAsChild(viewportHandle, 0, 0, Math.Clamp(pw, 420, 1180), Math.Clamp(ph, 420, 900));
					hostForm = acquired;
					Program.QaLog($"CEF popup hosted inside 3F DedicatedPopupForm viewport=0x{viewportHandle:X} opener={openerHost} target={initialTargetHost ?? "about:blank"}");
				}
				PendingScopes.Enqueue(new PopupSessionScope(openerHost, initialTargetHost, hostForm, pw, ph));
				UnmanagedChromiumWindowGuard.NotifyAuthorizedPopupOpening();
				Program.QaLog($"CEF popup allowed dedicated special window disposition={targetDisposition} userGesture={userGesture} url={targetUrl}");
				return false;
			}
			if (!browser.IsPopup && IsFocusFenseSensitivePopupTarget(targetUrl))
			{
				if (TryResolveTabTarget(targetUrl, targetDisposition, userGesture, out string routedUrl) || TryResolveUserPopup(targetUrl, userGesture, out routedUrl))
				{
					_003CopenInTab_003EP(routedUrl, flag || targetDisposition == WindowOpenDisposition.NewBackgroundTab);
				}
				_appBlocked?.Invoke("🔒 구글 검색·유튜브·웹툰 등 외부 탐색은 팝업이 아닌 3F 메인 탭(FocusFence 규칙 적용)으로만 이동합니다.");
				Program.QaLog($"CEF sensitive popup cancelled and tab-routed url={targetUrl}");
				return true;
			}
			if (browser.IsPopup)
			{
				DedicatedPopupHostRegistry.NotifyBlocked(browser.Identifier, "팝업 내 새 창·탭 열기 차단");
				_appBlocked?.Invoke("🔒 3F 전용 팝업에서는 새 창이나 외부 탭을 열 수 없습니다.");
				return true;
			}
			string url;
			bool flag2 = TryResolveTabTarget(targetUrl, targetDisposition, userGesture, out url);
			if (flag2)
			{
				_003CopenInTab_003EP(url, flag || targetDisposition == WindowOpenDisposition.NewBackgroundTab);
			}
			Program.QaLog($"CEF popup disposition={targetDisposition} tabDisposition={value} managedBackgroundTab={flag} userGesture={userGesture} routed={flag2}");
			return true;
		}
		catch (Exception ex)
		{
			BrowserCrashReporter.RecordHandledFault("CEF.OnBeforePopup", ex, BrowserCrashReporter.SanitizeUrlForLog(targetUrl));
			return true;
		}
	}
}