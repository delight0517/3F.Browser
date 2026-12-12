using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CefSharp;
using CefSharp.DevTools;
using CefSharp.DevTools.WebAuthn;
using CefSharp.WinForms;
using _3F.Browser.Modules.FocusFense;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed partial class MainForm
{
	private readonly Dictionary<string, string> _publishNoteTabMap = new Dictionary<string, string>(StringComparer.Ordinal);

	private readonly Dictionary<string, CancellationTokenSource> _pendingPublishWatchers = new Dictionary<string, CancellationTokenSource>(StringComparer.Ordinal);

	private void BringBrowserToFront()
	{
		try
		{
			if (WindowState == FormWindowState.Minimized)
			{
				WindowState = FormWindowState.Normal;
			}
			ShowWindow(Handle, SW_RESTORE);
			BringToFront();
			Activate();
			SetForegroundWindow(Handle);
		}
		catch
		{
		}
	}

	internal async Task<BrowserControlSnapshot> OpenUserTabAsync(string url, string? tabId = null, bool bringToFront = true)
	{
		NavigationPolicyDecision decision = FocusFenseNavigationPolicy.DecideNavigation(url, _rules);
		if (decision.Action == NavigationPolicyAction.Block)
		{
			string msg = decision.Message ?? "blocked by FocusFense";
			SetRuleStatus("FocusFense blocked navigation · " + msg);
			throw new InvalidOperationException("Blocked by FocusFense: " + msg);
		}
		if (decision.Action == NavigationPolicyAction.Rewrite && (object)decision.Replacement != null)
		{
			url = decision.Replacement.AbsoluteUri;
		}

		if (bringToFront)
		{
			BringBrowserToFront();
		}

		BrowserTab? existing = null;
		if (!string.IsNullOrWhiteSpace(tabId))
		{
			existing = _browserTabs.FirstOrDefault(t =>
				!t.AgentOwned &&
				!t.FocusFensePolicyControl &&
				string.Equals(t.Id, tabId, StringComparison.Ordinal) &&
				t.Browser != null &&
				!t.Browser.IsDisposed);
		}

		if (existing == null && Uri.TryCreate(url, UriKind.Absolute, out Uri? targetUri))
		{
			existing = _browserTabs.FirstOrDefault(t =>
			{
				if (t.AgentOwned || t.FocusFensePolicyControl || t.Browser == null || t.Browser.IsDisposed)
				{
					return false;
				}
				string? addr = t.Browser.IsBrowserInitialized ? (t.Browser.GetBrowser()?.MainFrame?.Url ?? t.Browser.Address) : t.Browser.Address;
				if (!Uri.TryCreate(addr, UriKind.Absolute, out Uri? curUri))
				{
					return false;
				}
				return Uri.Compare(curUri, targetUri, UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
			});
		}

		if (existing?.Browser != null)
		{
			ActivateTab(existing);
			string currentAddr = existing.Browser.IsBrowserInitialized
				? (existing.Browser.GetBrowser()?.MainFrame?.Url ?? existing.Browser.Address ?? string.Empty)
				: (existing.Browser.Address ?? string.Empty);
			bool sameUrl = Uri.TryCreate(currentAddr, UriKind.Absolute, out Uri? a) &&
				Uri.TryCreate(url, UriKind.Absolute, out Uri? b) &&
				Uri.Compare(a, b, UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
			if (!sameUrl && !string.Equals(url, currentAddr, StringComparison.OrdinalIgnoreCase))
			{
				NavigateTab(existing, url);
			}
			return ToControlSnapshot(existing, url);
		}

		AddTab(url, activate: true, agentOwned: false);
		BrowserTab? created = _active;
		if (created?.Browser == null)
		{
			throw new InvalidOperationException("3F could not open tab.");
		}
		created.Surface.CreateControl();
		created.Browser.CreateControl();
		if (!created.Browser.IsBrowserInitialized)
		{
			await WaitForBrowserInitializedAsync(created.Browser).ConfigureAwait(continueOnCapturedContext: true);
		}
		return ToControlSnapshot(created, url);
	}

	internal async Task<object> InjectPublishDraftAsync(
		string platform,
		string? url,
		string? tabId,
		string title,
		string subtitle,
		string body,
		ThreeFAuthVault vault,
		bool overwrite = true,
		bool autoLogin = true,
		string? noteId = null)
	{
		string normPlatform = string.IsNullOrWhiteSpace(platform) ? "brunch" : platform.Trim().ToLowerInvariant();
		string targetUrl = ResolveDefaultPublishUrl(normPlatform, url);

		try
		{
			string clipText = string.IsNullOrWhiteSpace(title) ? body : $"{title}\n\n{body}";
			if (!string.IsNullOrEmpty(clipText))
			{
				Clipboard.SetText(clipText);
			}
		}
		catch
		{
		}

		BringBrowserToFront();

		BrowserTab? tab = ResolvePublishTabForReuse(normPlatform, targetUrl, tabId, noteId);
		bool reusedTab = false;
		if (tab?.Browser != null)
		{
			reusedTab = true;
			ActivateTab(tab);
			string currentUrl = tab.Browser.IsBrowserInitialized
				? (tab.Browser.GetBrowser()?.MainFrame?.Url ?? tab.Browser.Address ?? string.Empty)
				: (tab.Browser.Address ?? string.Empty);

			bool shouldNavigate = false;
			if (!string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? explicitUri))
			{
				if (!Uri.TryCreate(currentUrl, UriKind.Absolute, out Uri? curUri) ||
					Uri.Compare(curUri, explicitUri, UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
				{
					// Keep current editor page if user is already on a specific draft/edit URL and target is generic write root
					if (!IsGenericWriteUrl(url.Trim(), normPlatform) || !IsPlatformEditorUrl(currentUrl, normPlatform))
					{
						shouldNavigate = true;
					}
				}
			}

			if (shouldNavigate)
			{
				NavigateTab(tab, targetUrl);
				await WaitForControlPageReadyAsync(tab.Browser).ConfigureAwait(continueOnCapturedContext: true);
				await Task.Delay(700).ConfigureAwait(continueOnCapturedContext: true);
			}
		}
		else
		{
			AddTab(targetUrl, activate: true, agentOwned: false);
			tab = _active;
			if (tab?.Browser == null)
			{
				throw new InvalidOperationException("3F could not open publish tab.");
			}
			tab.Surface.CreateControl();
			tab.Browser.CreateControl();
			if (!tab.Browser.IsBrowserInitialized)
			{
				await WaitForBrowserInitializedAsync(tab.Browser).ConfigureAwait(continueOnCapturedContext: true);
			}
			await WaitForControlPageReadyAsync(tab.Browser).ConfigureAwait(continueOnCapturedContext: true);
			await Task.Delay(700).ConfigureAwait(continueOnCapturedContext: true);
		}

		if (!string.IsNullOrWhiteSpace(noteId))
		{
			_publishNoteTabMap[$"{noteId.Trim()}:{normPlatform}"] = tab.Id;
		}

		CancelPendingPublishWatcher(tab.Id);

		bool autoLoginAttempted = false;
		string tabUrl = tab.Browser.GetBrowser()?.MainFrame?.Url ?? tab.Browser.Address ?? targetUrl;
		if (autoLogin && IsLoginLikeUrl(tabUrl))
		{
			autoLoginAttempted = await TryAutoLoginPublishTabAsync(tab, vault).ConfigureAwait(continueOnCapturedContext: true);
			if (autoLoginAttempted)
			{
				await Task.Delay(1600).ConfigureAwait(continueOnCapturedContext: true);
				try
				{
					await WaitForControlPageReadyAsync(tab.Browser).ConfigureAwait(continueOnCapturedContext: true);
				}
				catch
				{
				}
				await Task.Delay(700).ConfigureAwait(continueOnCapturedContext: true);
				tabUrl = tab.Browser.GetBrowser()?.MainFrame?.Url ?? tab.Browser.Address ?? tabUrl;
			}
		}
		else if (autoLogin)
		{
			try
			{
				(_, string host) = ThreeFAuthVault.NormalizeOriginAndHost(tabUrl);
				await EnablePasskeyDirectOnTabAsync(tab, vault, host).ConfigureAwait(continueOnCapturedContext: true);
			}
			catch
			{
			}
		}

		(bool injected, bool needsLogin, string finalUrl, bool titleFound, bool bodyFound, int imageCount) =
			await EvaluatePublishInjectionAsync(tab, normPlatform, title, subtitle, body, overwrite).ConfigureAwait(continueOnCapturedContext: true);

		if (needsLogin)
		{
			if (autoLogin && !autoLoginAttempted)
			{
				autoLoginAttempted = await TryAutoLoginPublishTabAsync(tab, vault).ConfigureAwait(continueOnCapturedContext: true);
				if (autoLoginAttempted)
				{
					await Task.Delay(1800).ConfigureAwait(continueOnCapturedContext: true);
					(injected, needsLogin, finalUrl, titleFound, bodyFound, imageCount) =
						await EvaluatePublishInjectionAsync(tab, normPlatform, title, subtitle, body, overwrite).ConfigureAwait(continueOnCapturedContext: true);
				}
			}

			if (needsLogin)
			{
				StartPostLoginPublishWatcher(tab, normPlatform, targetUrl, title, subtitle, body, overwrite);
				SetRuleStatus("3F 브라우저 로그인 대기 중 · 로그인 완료 시 원고를 자동 입력합니다");
				return new
				{
					injected = false,
					needsLogin = true,
					waitingForLogin = true,
					autoLoginAttempted,
					reusedTab,
					tabId = tab.Id,
					url = finalUrl,
					titleFound = false,
					bodyFound = false,
					imageCount = 0
				};
			}
		}

		if (injected)
		{
			SetRuleStatus($"원고 자동 입력 완료 ({normPlatform}) · 확인 후 발행하세요");
		}

		return new
		{
			injected,
			needsLogin = false,
			waitingForLogin = false,
			autoLoginAttempted,
			reusedTab,
			tabId = tab.Id,
			url = finalUrl,
			titleFound,
			bodyFound,
			imageCount
		};
	}

	private static string ResolveDefaultPublishUrl(string platform, string? url)
	{
		if (!string.IsNullOrWhiteSpace(url))
		{
			return url.Trim();
		}
		return platform switch
		{
			"naver" => "https://blog.naver.com/GoBlogWrite.naver",
			"velog" => "https://velog.io/write",
			"medium" => "https://medium.com/new-story",
			"tistory" => "https://www.tistory.com/",
			_ => "https://brunch.co.kr/write"
		};
	}

	private static bool IsGenericWriteUrl(string url, string platform)
	{
		string lower = url.Trim().TrimEnd('/').ToLowerInvariant();
		return platform switch
		{
			"brunch" => lower == "https://brunch.co.kr/write",
			"naver" => lower == "https://blog.naver.com/goblogwrite.naver",
			"velog" => lower == "https://velog.io/write",
			"medium" => lower == "https://medium.com/new-story",
			_ => false
		};
	}

	private static bool IsPlatformEditorUrl(string url, string platform)
	{
		string lower = (url ?? string.Empty).ToLowerInvariant();
		return platform switch
		{
			"brunch" => lower.Contains("brunch.co.kr/write"),
			"naver" => lower.Contains("blog.naver.com") && (lower.Contains("write") || lower.Contains("postwrite") || lower.Contains("update")),
			"velog" => lower.Contains("velog.io/write"),
			"medium" => lower.Contains("medium.com/p/") || lower.Contains("medium.com/new-story"),
			"tistory" => lower.Contains("tistory.com/manage/newpost"),
			_ => false
		};
	}

	private static bool IsLoginLikeUrl(string? url)
	{
		if (string.IsNullOrWhiteSpace(url))
		{
			return false;
		}
		string lower = url.ToLowerInvariant();
		return lower.Contains("accounts.kakao.com") ||
			lower.Contains("kauth.kakao.com") ||
			lower.Contains("nid.naver.com") ||
			lower.Contains("logins.daum.net") ||
			lower.Contains("/auth") ||
			lower.Contains("/login") ||
			lower.Contains("/signin") ||
			lower.Contains("brunch.co.kr/signin");
	}

	private static bool HostsCompatibleForReuse(string? currentUrl, string targetUrl, string platform)
	{
		if (string.IsNullOrWhiteSpace(currentUrl) || !Uri.TryCreate(currentUrl, UriKind.Absolute, out Uri? cur))
		{
			return false;
		}
		string host = cur.Host.ToLowerInvariant();
		return platform switch
		{
			"brunch" => host.Contains("brunch.co.kr") || host.Contains("kakao.com") || host.Contains("daum.net"),
			"naver" => host.Contains("naver.com"),
			"velog" => host.Contains("velog.io") || host.Contains("github.com") || host.Contains("google.com"),
			"medium" => host.Contains("medium.com"),
			"tistory" => host.Contains("tistory.com") || host.Contains("kakao.com"),
			_ => Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? tgt) && string.Equals(cur.Host, tgt.Host, StringComparison.OrdinalIgnoreCase)
		};
	}

	private BrowserTab? ResolvePublishTabForReuse(string platform, string targetUrl, string? tabId, string? noteId)
	{
		BrowserTab? candidate = null;
		if (!string.IsNullOrWhiteSpace(tabId))
		{
			candidate = _browserTabs.FirstOrDefault(t =>
				!t.AgentOwned &&
				!t.FocusFensePolicyControl &&
				string.Equals(t.Id, tabId, StringComparison.Ordinal) &&
				t.Browser != null &&
				!t.Browser.IsDisposed);
		}

		if (candidate == null && !string.IsNullOrWhiteSpace(noteId) &&
			_publishNoteTabMap.TryGetValue($"{noteId.Trim()}:{platform}", out string? mappedTabId))
		{
			candidate = _browserTabs.FirstOrDefault(t =>
				!t.AgentOwned &&
				!t.FocusFensePolicyControl &&
				string.Equals(t.Id, mappedTabId, StringComparison.Ordinal) &&
				t.Browser != null &&
				!t.Browser.IsDisposed);
		}

		if (candidate?.Browser == null)
		{
			return null;
		}

		string curUrl = candidate.Browser.IsBrowserInitialized
			? (candidate.Browser.GetBrowser()?.MainFrame?.Url ?? candidate.Browser.Address ?? string.Empty)
			: (candidate.Browser.Address ?? string.Empty);

		return HostsCompatibleForReuse(curUrl, targetUrl, platform) ? candidate : null;
	}

	private async Task EnablePasskeyDirectOnTabAsync(BrowserTab tab, ThreeFAuthVault vault, string? rpIdFilter)
	{
		ChromiumWebBrowser browser = tab.Browser!;
		WebAuthnClient webAuthn = browser.GetDevToolsClient().WebAuthn;
		DevToolsMethodResponse enableResp = await webAuthn.EnableAsync(enableUI: false).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
		if (!enableResp.Success)
		{
			return;
		}

		if (!_tabVirtualAuthenticators.TryGetValue(tab.Id, out string? authId) || string.IsNullOrEmpty(authId))
		{
			VirtualAuthenticatorOptions opts = new VirtualAuthenticatorOptions
			{
				Protocol = AuthenticatorProtocol.Ctap2,
				Ctap2Version = Ctap2Version.Ctap21,
				Transport = AuthenticatorTransport.Internal,
				HasResidentKey = true,
				HasUserVerification = true,
				IsUserVerified = true,
				AutomaticPresenceSimulation = true,
				DefaultBackupEligibility = true,
				DefaultBackupState = true
			};
			AddVirtualAuthenticatorResponse addAuthResp = await webAuthn.AddVirtualAuthenticatorAsync(opts).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
			if (addAuthResp == null || string.IsNullOrEmpty(addAuthResp.AuthenticatorId))
			{
				return;
			}
			authId = addAuthResp.AuthenticatorId;
			_tabVirtualAuthenticators[tab.Id] = authId;
		}
		else
		{
			await webAuthn.ClearCredentialsAsync(authId).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
		}

		IReadOnlyList<ThreeFAuthVault.StoredPasskeyRecord> saved = vault.GetPasskeysForAuthenticator(rpIdFilter);
		foreach (ThreeFAuthVault.StoredPasskeyRecord item in saved)
		{
			try
			{
				Dictionary<string, object> credObj = new Dictionary<string, object>
				{
					["credentialId"] = item.CredentialId,
					["isResidentCredential"] = item.IsResidentKey,
					["rpId"] = item.RpId,
					["privateKey"] = item.PrivateKey,
					["signCount"] = Math.Max(0, (int)Math.Round(item.SignCount))
				};
				if (!string.IsNullOrEmpty(item.UserHandle))
				{
					credObj["userHandle"] = item.UserHandle;
				}
				if (!string.IsNullOrEmpty(item.UserName))
				{
					credObj["userName"] = item.UserName;
				}
				if (!string.IsNullOrEmpty(item.UserDisplayName))
				{
					credObj["userDisplayName"] = item.UserDisplayName;
				}
				if (item.BackupEligibility.HasValue)
				{
					credObj["backupEligibility"] = item.BackupEligibility.Value;
				}
				if (item.BackupState.HasValue)
				{
					credObj["backupState"] = item.BackupState.Value;
				}
				await ExecuteCdpJsonAsync(browser, "WebAuthn.addCredential", new Dictionary<string, object>
				{
					["authenticatorId"] = authId,
					["credential"] = credObj
				}).ConfigureAwait(continueOnCapturedContext: true);
			}
			catch
			{
			}
		}
	}

	private async Task<bool> TryAutoLoginPublishTabAsync(BrowserTab tab, ThreeFAuthVault vault)
	{
		if (tab.Browser == null || tab.Browser.IsDisposed)
		{
			return false;
		}
		ChromiumWebBrowser browser = tab.Browser;
		string currentUrl = browser.GetBrowser()?.MainFrame?.Url ?? browser.Address ?? string.Empty;
		if (!IsHttpPage(currentUrl))
		{
			return false;
		}

		(_, string host) = ThreeFAuthVault.NormalizeOriginAndHost(currentUrl);
		bool passkeyReady = false;
		try
		{
			await EnablePasskeyDirectOnTabAsync(tab, vault, host).ConfigureAwait(continueOnCapturedContext: true);
			passkeyReady = true;
		}
		catch
		{
		}

		ThreeFAuthVault.StoredCredentialRecord? cred = vault.FindBestCredentialForUrl(currentUrl, null);
		bool hasStoredPasskey = vault.GetPasskeysForAuthenticator(host).Count > 0;
		string totpCode = (!string.IsNullOrWhiteSpace(cred?.TotpSecret))
			? ThreeFAuthVault.GenerateTotp(cred.TotpSecret).Code
			: string.Empty;

		string loginScript = $@"(() => {{
			const uVal = {JsonSerializer.Serialize(cred?.Username ?? string.Empty)};
			const pVal = {JsonSerializer.Serialize(cred?.Password ?? string.Empty)};
			const tVal = {JsonSerializer.Serialize(totpCode)};
			const hasPasskey = {(hasStoredPasskey ? "true" : "false")};
			const isVisible = (el) => {{
				if (!el || el.disabled || el.readOnly) return false;
				const st = getComputedStyle(el);
				if (st.display === 'none' || st.visibility === 'hidden' || st.opacity === '0') return false;
				const r = el.getBoundingClientRect();
				return r.width > 0 && r.height > 0;
			}};
			const setVal = (el, val) => {{
				if (!el || !val) return false;
				el.focus();
				const s = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value')?.set;
				s ? s.call(el, val) : (el.value = val);
				el.dispatchEvent(new Event('input', {{ bubbles: true }}));
				el.dispatchEvent(new Event('change', {{ bubbles: true }}));
				return true;
			}};
			const captchaSel = 'iframe[src*=""recaptcha""],iframe[src*=""hcaptcha""],iframe[src*=""turnstile""],.cf-turnstile,.g-recaptcha,.h-captcha,[data-sitekey]';
			const hasCaptcha = [...document.querySelectorAll(captchaSel)].some(el => {{
				const r = el.getBoundingClientRect();
				return r.width > 0 && r.height > 0;
			}});
			const inputs = [...document.querySelectorAll('input')].filter(isVisible);
			const passInput = inputs.find(i => i.type === 'password') || null;
			let userInput = inputs.find(i => i.type === 'email' || (i.autocomplete || '').includes('username') || /user|email|login|account|id/i.test((i.name || '') + ' ' + (i.id || '') + ' ' + (i.placeholder || '')));
			if (!userInput && passInput) {{
				const idx = inputs.indexOf(passInput);
				for (let k = idx - 1; k >= 0; k--) {{
					if (['text', 'email', 'tel'].includes(inputs[k].type || 'text')) {{
						userInput = inputs[k];
						break;
					}}
				}}
			}}
			let totpInput = inputs.find(i => (i.autocomplete || '') === 'one-time-code' || /otp|totp|2fa|mfa|token|verify.?code/i.test((i.name || '') + ' ' + (i.id || '') + ' ' + (i.placeholder || '')));
			const usernameFilled = setVal(userInput, uVal);
			const passwordFilled = setVal(passInput, pVal);
			const totpFilled = setVal(totpInput, tVal);
			let passkeyBtnRect = null;
			if (hasPasskey) {{
				const pkBtn = [...document.querySelectorAll('button,a,[role=""button""]')].find(b => isVisible(b) && /패스키|passkey/i.test((b.innerText || b.getAttribute('aria-label') || '')));
				if (pkBtn) {{
					pkBtn.scrollIntoView({{ block: 'center', inline: 'center' }});
					const r = pkBtn.getBoundingClientRect();
					passkeyBtnRect = {{ x: r.left + r.width / 2, y: r.top + r.height / 2 }};
				}}
			}}
			const form = (passInput || userInput || totpInput)?.closest('form');
			const submitCand = (form ? form.querySelector('button[type=""submit""],input[type=""submit""],button:not([type=""button""])') : null)
				|| [...document.querySelectorAll('button[type=""submit""],input[type=""submit""],button')].find(b => isVisible(b) && /sign.?in|log.?in|submit|verify|continue|다음|로그인|확인/i.test((b.innerText || b.value || b.getAttribute('aria-label') || '')));
			let submitRect = null;
			if (submitCand && isVisible(submitCand)) {{
				submitCand.scrollIntoView({{ block: 'center', inline: 'center' }});
				const r = submitCand.getBoundingClientRect();
				submitRect = {{ x: r.left + r.width / 2, y: r.top + r.height / 2 }};
			}}
			return JSON.stringify({{
				hasCaptcha,
				filled: Boolean(usernameFilled || passwordFilled || totpFilled),
				submitRect,
				passkeyBtnRect
			}});
		}})()";

		try
		{
			JavascriptResponse resp = await browser.EvaluateScriptAsync(loginScript).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
			if (!resp.Success || resp.Result is not string jsonResult)
			{
				return false;
			}
			using JsonDocument doc = JsonDocument.Parse(jsonResult);
			JsonElement root = doc.RootElement;
			bool hasCaptcha = root.TryGetProperty("hasCaptcha", out JsonElement capEl) && capEl.GetBoolean();
			if (hasCaptcha)
			{
				return false;
			}
			bool filled = root.TryGetProperty("filled", out JsonElement fillEl) && fillEl.GetBoolean();
			if (passkeyReady && root.TryGetProperty("passkeyBtnRect", out JsonElement pkEl) && pkEl.ValueKind == JsonValueKind.Object)
			{
				await DispatchCdpMouseClickAsync(browser, pkEl.GetProperty("x").GetDouble(), pkEl.GetProperty("y").GetDouble()).ConfigureAwait(continueOnCapturedContext: true);
				return true;
			}
			if (filled)
			{
				if (root.TryGetProperty("submitRect", out JsonElement subEl) && subEl.ValueKind == JsonValueKind.Object)
				{
					await DispatchCdpMouseClickAsync(browser, subEl.GetProperty("x").GetDouble(), subEl.GetProperty("y").GetDouble()).ConfigureAwait(continueOnCapturedContext: true);
				}
				else
				{
					await DispatchCdpKeyPressAsync(browser, "Enter").ConfigureAwait(continueOnCapturedContext: true);
				}
				return true;
			}
		}
		catch
		{
		}

		return false;
	}

	private async Task<(bool Injected, bool NeedsLogin, string Url, bool TitleFound, bool BodyFound, int ImageCount)> EvaluatePublishInjectionAsync(
		BrowserTab tab,
		string platform,
		string title,
		string subtitle,
		string body,
		bool overwrite)
	{
		if (tab.Browser == null || tab.Browser.IsDisposed)
		{
			return (false, false, string.Empty, false, false, 0);
		}
		string script = BuildPublishInjectionScript(platform, title, subtitle, body, overwrite);
		try
		{
			JavascriptResponse resp = await tab.Browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(15.0)).ConfigureAwait(continueOnCapturedContext: true);
			if (resp.Success && resp.Result is string rawJson && !string.IsNullOrWhiteSpace(rawJson))
			{
				using JsonDocument doc = JsonDocument.Parse(rawJson);
				JsonElement r = doc.RootElement;
				bool injected = r.TryGetProperty("injected", out JsonElement iEl) && iEl.GetBoolean();
				bool needsLogin = r.TryGetProperty("needsLogin", out JsonElement lEl) && lEl.GetBoolean();
				string url = r.TryGetProperty("url", out JsonElement uEl) ? (uEl.GetString() ?? string.Empty) : string.Empty;
				bool titleFound = r.TryGetProperty("titleFound", out JsonElement tEl) && tEl.GetBoolean();
				bool bodyFound = r.TryGetProperty("bodyFound", out JsonElement bEl) && bEl.GetBoolean();
				int imageCount = r.TryGetProperty("imageCount", out JsonElement imgEl) ? imgEl.GetInt32() : 0;
				return (injected, needsLogin, url, titleFound, bodyFound, imageCount);
			}
		}
		catch
		{
		}
		string fallbackUrl = tab.Browser.GetBrowser()?.MainFrame?.Url ?? tab.Browser.Address ?? string.Empty;
		return (false, IsLoginLikeUrl(fallbackUrl), fallbackUrl, false, false, 0);
	}

	private void CancelPendingPublishWatcher(string tabId)
	{
		if (_pendingPublishWatchers.TryGetValue(tabId, out CancellationTokenSource? existing))
		{
			_pendingPublishWatchers.Remove(tabId);
			try
			{
				existing.Cancel();
				existing.Dispose();
			}
			catch
			{
			}
		}
	}

	private void StartPostLoginPublishWatcher(
		BrowserTab tab,
		string platform,
		string targetUrl,
		string title,
		string subtitle,
		string body,
		bool overwrite)
	{
		CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
		_pendingPublishWatchers[tab.Id] = cts;
		CancellationToken ct = cts.Token;

		_ = WatchAndInjectAfterLoginAsync(tab, platform, targetUrl, title, subtitle, body, overwrite, cts, ct);
	}

	private async Task WatchAndInjectAfterLoginAsync(
		BrowserTab tab,
		string platform,
		string targetUrl,
		string title,
		string subtitle,
		string body,
		bool overwrite,
		CancellationTokenSource cts,
		CancellationToken ct)
	{
		bool navigatedToEditorOnce = false;
		try
		{
			while (!ct.IsCancellationRequested)
			{
				await Task.Delay(1500, ct).ConfigureAwait(continueOnCapturedContext: true);
				if (IsDisposed || !_browserTabs.Contains(tab) || tab.Browser == null || tab.Browser.IsDisposed)
				{
					break;
				}
				string curUrl = tab.Browser.GetBrowser()?.MainFrame?.Url ?? tab.Browser.Address ?? string.Empty;
				if (!IsHttpPage(curUrl) || IsLoginLikeUrl(curUrl))
				{
					continue;
				}

				if (!IsPlatformEditorUrl(curUrl, platform) && !navigatedToEditorOnce)
				{
					navigatedToEditorOnce = true;
					NavigateTab(tab, targetUrl);
					try
					{
						await WaitForControlPageReadyAsync(tab.Browser).ConfigureAwait(continueOnCapturedContext: true);
					}
					catch
					{
					}
					await Task.Delay(900, ct).ConfigureAwait(continueOnCapturedContext: true);
				}

				for (int attempt = 0; attempt < 6 && !ct.IsCancellationRequested; attempt++)
				{
					if (tab.Browser == null || tab.Browser.IsDisposed)
					{
						return;
					}
					(bool injected, bool needsLogin, _, _, _, _) =
						await EvaluatePublishInjectionAsync(tab, platform, title, subtitle, body, overwrite).ConfigureAwait(continueOnCapturedContext: true);
					if (injected)
					{
						SetRuleStatus($"로그인 완료 · '{title}' 원고 자동 입력됨 (확인 후 발행하세요)");
						return;
					}
					if (needsLogin)
					{
						break;
					}
					await Task.Delay(1200, ct).ConfigureAwait(continueOnCapturedContext: true);
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch
		{
		}
		finally
		{
			if (_pendingPublishWatchers.TryGetValue(tab.Id, out CancellationTokenSource? current) && ReferenceEquals(current, cts))
			{
				_pendingPublishWatchers.Remove(tab.Id);
			}
			cts.Dispose();
		}
	}

	private static string BuildPublishInjectionScript(string platform, string title, string subtitle, string body, bool overwrite)
	{
		string payloadJson = JsonSerializer.Serialize(new
		{
			platform,
			title,
			subtitle,
			body,
			overwrite
		});

		return $@"(() => {{
			const payload = {payloadJson};
			const url = window.location.href || '';
			const lowerUrl = url.toLowerCase();
			if (
				lowerUrl.includes('accounts.kakao.com') ||
				lowerUrl.includes('kauth.kakao.com') ||
				lowerUrl.includes('nid.naver.com') ||
				lowerUrl.includes('logins.daum.net') ||
				lowerUrl.includes('/auth') ||
				lowerUrl.includes('/login') ||
				lowerUrl.includes('/signin')
			) {{
				return JSON.stringify({{ injected: false, needsLogin: true, url, titleFound: false, bodyFound: false, imageCount: 0 }});
			}}

			const escapeHtml = (s) => String(s || '')
				.replace(/&/g, '&amp;')
				.replace(/</g, '&lt;')
				.replace(/>/g, '&gt;')
				.replace(/""/g, '&quot;');

			let imageCount = 0;
			const formatInline = (s) => {{
				let out = escapeHtml(s);
				out = out.replace(/!\[([^\]]*)\]\(([^)\s]+)\)/g, (_, alt, src) => {{
					imageCount++;
					return '<img src=""' + escapeHtml(src) + '"" alt=""' + escapeHtml(alt) + '"" style=""max-width:100%;height:auto;"" />';
				}});
				out = out.replace(/\[([^\]]+)\]\((https?:\/\/[^)\s]+)\)/g, '<a href=""$2"" target=""_blank"">$1</a>');
				out = out.replace(/`([^`]+)`/g, '<code>$1</code>');
				out = out.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
				out = out.replace(/~~([^~]+)~~/g, '<del>$1</del>');
				out = out.replace(/\*([^*]+)\*/g, '<em>$1</em>');
				return out;
			}};

			const markdownToHtml = (md) => {{
				const lines = String(md || '').replace(/\r\n/g, '\n').split('\n');
				const out = [];
				let inList = null;
				let inCode = false;
				let codeLines = [];
				const closeList = () => {{
					if (inList) {{
						out.push(inList === 'ol' ? '</ol>' : '</ul>');
						inList = null;
					}}
				}};
				for (const rawLine of lines) {{
					const trimmed = rawLine.trim();
					if (trimmed.startsWith('```')) {{
						closeList();
						if (!inCode) {{
							inCode = true;
							codeLines = [];
						}} else {{
							out.push('<pre><code>' + escapeHtml(codeLines.join('\n')) + '</code></pre>');
							inCode = false;
						}}
						continue;
					}}
					if (inCode) {{
						codeLines.push(rawLine);
						continue;
					}}
					if (!trimmed) {{
						closeList();
						out.push('<p><br></p>');
						continue;
					}}
					const imgMatch = trimmed.match(/^!\[([^\]]*)\]\(([^)\s]+)\)$/);
					if (imgMatch) {{
						closeList();
						imageCount++;
						out.push('<figure><img src=""' + escapeHtml(imgMatch[2]) + '"" alt=""' + escapeHtml(imgMatch[1]) + '"" style=""max-width:100%;height:auto;display:block;margin:12px auto;"" /></figure>');
						continue;
					}}
					if (/^(-{{3,}}|\*{{3,}})$/.test(trimmed)) {{
						closeList();
						out.push('<hr />');
						continue;
					}}
					const hMatch = trimmed.match(/^(#{{1,4}})\s+(.+)$/);
					if (hMatch) {{
						closeList();
						const lvl = Math.min(4, hMatch[1].length);
						const tag = lvl === 1 ? 'h2' : (lvl === 2 ? 'h3' : 'h4');
						out.push('<' + tag + '>' + formatInline(hMatch[2]) + '</' + tag + '>');
						continue;
					}}
					if (trimmed.startsWith('> ')) {{
						closeList();
						out.push('<blockquote>' + formatInline(trimmed.slice(2)) + '</blockquote>');
						continue;
					}}
					const ulMatch = trimmed.match(/^[-*+]\s+(.+)$/);
					if (ulMatch) {{
						if (inList !== 'ul') {{
							closeList();
							inList = 'ul';
							out.push('<ul>');
						}}
						out.push('<li>' + formatInline(ulMatch[1]) + '</li>');
						continue;
					}}
					const olMatch = trimmed.match(/^\d+\.\s+(.+)$/);
					if (olMatch) {{
						if (inList !== 'ol') {{
							closeList();
							inList = 'ol';
							out.push('<ol>');
						}}
						out.push('<li>' + formatInline(olMatch[1]) + '</li>');
						continue;
					}}
					closeList();
					out.push('<p>' + formatInline(rawLine) + '</p>');
				}}
				closeList();
				if (inCode && codeLines.length) {{
					out.push('<pre><code>' + escapeHtml(codeLines.join('\n')) + '</code></pre>');
				}}
				return out.join('');
			}};

			const applyRichToElement = (doc, el, text, htmlVal, isPlainText) => {{
				if (!el) return false;
				el.focus();
				if ('value' in el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA')) {{
					const proto = Object.getPrototypeOf(el);
					const setter = Object.getOwnPropertyDescriptor(proto, 'value')?.set;
					setter ? setter.call(el, text) : (el.value = text);
					el.dispatchEvent(new Event('input', {{ bubbles: true }}));
					el.dispatchEvent(new Event('change', {{ bubbles: true }}));
					return true;
				}}
				if (isPlainText) {{
					el.textContent = text;
					el.dispatchEvent(new Event('input', {{ bubbles: true }}));
					el.dispatchEvent(new Event('keyup', {{ bubbles: true }}));
					el.dispatchEvent(new Event('change', {{ bubbles: true }}));
					return true;
				}}
				try {{
					if (payload.overwrite) {{
						const sel = doc.getSelection ? doc.getSelection() : window.getSelection();
						const range = doc.createRange();
						range.selectNodeContents(el);
						sel?.removeAllRanges();
						sel?.addRange(range);
						doc.execCommand('delete', false, null);
					}}
					const pasted = (() => {{
						try {{
							const dt = new DataTransfer();
							dt.setData('text/html', htmlVal);
							dt.setData('text/plain', text);
							const ev = new ClipboardEvent('paste', {{ bubbles: true, cancelable: true, clipboardData: dt }});
							el.dispatchEvent(ev);
							return ev.defaultPrevented;
						}} catch {{
							return false;
						}}
					}})();
					if (!pasted && (!el.innerText || !el.innerText.trim())) {{
						const inserted = doc.execCommand ? doc.execCommand('insertHTML', false, htmlVal) : false;
						if (!inserted || (!el.innerText?.trim() && !el.querySelector('img'))) {{
							el.innerHTML = htmlVal;
						}}
					}}
				}} catch {{
					el.innerHTML = htmlVal;
				}}
				if (!el.innerText?.trim() && !el.querySelector('img')) {{
					el.innerHTML = htmlVal;
				}}
				el.dispatchEvent(new Event('input', {{ bubbles: true }}));
				el.dispatchEvent(new Event('keyup', {{ bubbles: true }}));
				el.dispatchEvent(new Event('change', {{ bubbles: true }}));
				return true;
			}};

			let targetDoc = document;
			let titleEl = null;
			let subEl = null;
			let bodyEl = null;

			if (payload.platform === 'naver') {{
				const frame = document.querySelector('iframe#mainFrame');
				if (frame && frame.contentDocument) {{
					targetDoc = frame.contentDocument;
				}}
				titleEl = targetDoc.querySelector('.se-title-text [contenteditable=""true""], .se-documentTitle [contenteditable=""true""], .se-title-text p, input[placeholder*=""제목""]');
				bodyEl = targetDoc.querySelector('.se-component.se-text [contenteditable=""true""], .se-main-container [contenteditable=""true""], [contenteditable=""true""].se-ff-nanumgothic');
			}} else if (payload.platform === 'brunch') {{
				titleEl = document.querySelector('.cover_title .tit_subject, .wrap_project_title .project_title, .project_title, [data-ph*=""제목""], .tit_subject[contenteditable=""true""]');
				subEl = document.querySelector('.wrap_sub_title .sub_title, .sub_title, [data-ph*=""소제목""]');
				bodyEl = document.querySelector('.wrap_body .body[contenteditable=""true""], .wrap_body [contenteditable=""true""], .editor_area [contenteditable=""true""], [contenteditable=""true""].body');
				if (!titleEl && !bodyEl) {{
					const loginHint = document.querySelector('a[href*=""accounts.kakao.com""], button.btn_login, .wrap_login, #kakao-login-btn');
					if (loginHint) {{
						return JSON.stringify({{ injected: false, needsLogin: true, url, titleFound: false, bodyFound: false, imageCount: 0 }});
					}}
				}}
			}} else {{
				titleEl = document.querySelector('input[placeholder*=""제목"" i], textarea[placeholder*=""제목"" i], input[placeholder*=""title"" i], textarea[placeholder*=""title"" i], h1[contenteditable=""true""], [data-ph*=""제목""]');
				bodyEl = document.querySelector('.ProseMirror, .ql-editor, .toastui-editor-contents [contenteditable=""true""], [contenteditable=""true""]:not(h1), textarea:not([placeholder*=""제목"" i]):not([placeholder*=""title"" i])');
			}}

			const bodyHtml = markdownToHtml(payload.body || '');
			const titleFound = applyRichToElement(targetDoc, titleEl, payload.title || '', escapeHtml(payload.title || ''), true);
			if (subEl && payload.subtitle) {{
				applyRichToElement(targetDoc, subEl, payload.subtitle, escapeHtml(payload.subtitle), true);
			}}
			const bodyFound = applyRichToElement(targetDoc, bodyEl, payload.body || '', bodyHtml, false);
			return JSON.stringify({{
				injected: Boolean(titleFound || bodyFound),
				needsLogin: false,
				url,
				titleFound,
				bodyFound,
				imageCount
			}});
		}})()";
	}
}
