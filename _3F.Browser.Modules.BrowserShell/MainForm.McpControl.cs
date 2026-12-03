using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CefSharp;
using CefSharp.DevTools;
using CefSharp.DevTools.WebAuthn;
using CefSharp.WinForms;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed partial class MainForm
{
	private readonly Dictionary<string, string> _tabVirtualAuthenticators = new Dictionary<string, string>(StringComparer.Ordinal);

	private void CleanupControlTabResources(BrowserTab tab)
	{
		_tabVirtualAuthenticators.Remove(tab.Id);
	}

	internal async Task<BrowserControlSnapshot> NewControlTabAsync(string? url = null, bool activate = false, bool agentOwned = true)
	{
		if (!string.IsNullOrWhiteSpace(url))
		{
			NavigationPolicyDecision navigationPolicyDecision = FocusFenseNavigationPolicy.DecideNavigation(url, _rules);
			if (navigationPolicyDecision.Action == NavigationPolicyAction.Block)
			{
				string text = navigationPolicyDecision.Message ?? "blocked by FocusFense";
				SetRuleStatus("FocusFense blocked AI navigation · " + text);
				throw new InvalidOperationException("Blocked by FocusFense: " + text);
			}
			if (navigationPolicyDecision.Action == NavigationPolicyAction.Rewrite && (object)navigationPolicyDecision.Replacement != null)
			{
				url = navigationPolicyDecision.Replacement.AbsoluteUri;
			}
		}

		AddTab(url, activate: activate, agentOwned: agentOwned);
		BrowserTab? tab = _browserTabs.LastOrDefault(t => !t.FocusFensePolicyControl);
		if (tab?.Browser == null)
		{
			throw new InvalidOperationException("3F could not create a browser tab.");
		}
		tab.Surface.CreateControl();
		tab.Browser.CreateControl();
		if (!tab.Browser.IsBrowserInitialized)
		{
			await WaitForBrowserInitializedAsync(tab.Browser).ConfigureAwait(continueOnCapturedContext: true);
		}
		if (!string.IsNullOrWhiteSpace(url))
		{
			if (!tab.Browser.IsDisposed)
			{
				NavigateTab(tab, url);
			}
			await WaitForControlPageReadyAsync(tab.Browser).ConfigureAwait(continueOnCapturedContext: true);
		}
		return ToControlSnapshot(tab, url);
	}

	internal Task<BrowserControlSnapshot> SwitchControlTabAsync(string tabId)
	{
		BrowserTab tab = ResolveControlTab(tabId);
		if (tab.AgentOwned)
		{
			_controlTab = tab;
		}
		else
		{
			ActivateTab(tab);
		}
		return Task.FromResult(ToControlSnapshot(tab));
	}

	internal async Task<BrowserControlSnapshot> NavigateHistoryControlTabAsync(string op, string? tabId = null)
	{
		BrowserTab tab = ResolveControlTab(tabId);
		ChromiumWebBrowser browser = tab.Browser!;
		IBrowser? cefBrowser = browser.GetBrowser();
		if (cefBrowser == null)
		{
			throw new InvalidOperationException("3F browser instance is not ready.");
		}
		switch (op)
		{
			case "back":
				if (cefBrowser.CanGoBack)
				{
					cefBrowser.GoBack();
				}
				break;
			case "forward":
				if (cefBrowser.CanGoForward)
				{
					cefBrowser.GoForward();
				}
				break;
			case "reload":
				cefBrowser.Reload(ignoreCache: false);
				break;
			default:
				throw new ArgumentException("Unsupported history operation: " + op);
		}
		await Task.Delay(250).ConfigureAwait(continueOnCapturedContext: true);
		try
		{
			await WaitForControlPageReadyAsync(browser).ConfigureAwait(continueOnCapturedContext: true);
		}
		catch (TimeoutException)
		{
		}
		return ToControlSnapshot(tab);
	}

	internal async Task<object> WaitControlPageAsync(string? tabId, string? selector, string? text, string? urlContains, int timeoutMs = 15000)
	{
		BrowserTab tab = ResolveControlTab(tabId);
		ChromiumWebBrowser browser = tab.Browser!;
		int clampedMs = Math.Clamp(timeoutMs, 100, 45000);
		DateTime deadline = DateTime.UtcNow.AddMilliseconds(clampedMs);
		bool hasSpecificCondition = !string.IsNullOrWhiteSpace(selector) || !string.IsNullOrWhiteSpace(text) || !string.IsNullOrWhiteSpace(urlContains);

		while (DateTime.UtcNow < deadline)
		{
			if (browser.IsDisposed)
			{
				throw new InvalidOperationException("3F controlled browser tab was closed.");
			}
			string currentUrl = browser.GetBrowser()?.MainFrame?.Url ?? string.Empty;
			bool urlOk = string.IsNullOrWhiteSpace(urlContains) || currentUrl.Contains(urlContains, StringComparison.OrdinalIgnoreCase);

			if (!hasSpecificCondition)
			{
				if (!browser.IsLoading && IsHttpPage(currentUrl))
				{
					return new { matched = true, url = currentUrl, title = tab.Title };
				}
			}
			else if (urlOk)
			{
				if (string.IsNullOrWhiteSpace(selector) && string.IsNullOrWhiteSpace(text))
				{
					return new { matched = true, url = currentUrl, title = tab.Title };
				}
				if (browser.CanExecuteJavascriptInMainFrame)
				{
					string checkJs = $@"(() => {{
						const sel = {JsonSerializer.Serialize(selector ?? string.Empty)};
						const txt = {JsonSerializer.Serialize(text ?? string.Empty)};
						const selOk = !sel || Boolean(document.querySelector(sel));
						const txtOk = !txt || ((document.body && document.body.innerText) ? document.body.innerText : '').includes(txt);
						return selOk && txtOk;
					}})()";
					try
					{
						JavascriptResponse resp = await browser.EvaluateScriptAsync(checkJs).WaitAsync(TimeSpan.FromSeconds(5.0)).ConfigureAwait(continueOnCapturedContext: true);
						if (resp.Success && resp.Result is bool matched && matched)
						{
							return new { matched = true, url = currentUrl, title = tab.Title };
						}
					}
					catch
					{
					}
				}
			}
			await Task.Delay(150).ConfigureAwait(continueOnCapturedContext: true);
		}
		throw new TimeoutException($"Timed out after {clampedMs}ms waiting for page condition.");
	}

	internal async Task<object> CaptureControlScreenshotAsync(string? tabId = null, string format = "png", bool fullPage = false, int quality = 85)
	{
		BrowserTab tab = ResolveControlTab(tabId);
		ChromiumWebBrowser browser = tab.Browser!;
		string fmt = string.Equals(format, "jpeg", StringComparison.OrdinalIgnoreCase) || string.Equals(format, "jpg", StringComparison.OrdinalIgnoreCase)
			? "jpeg"
			: "png";

		Dictionary<string, object> cdpParams = new Dictionary<string, object>
		{
			["format"] = fmt,
			["fromSurface"] = true
		};
		if (fmt == "jpeg")
		{
			cdpParams["quality"] = Math.Clamp(quality, 10, 100);
		}
		if (fullPage)
		{
			JsonElement metrics = await ExecuteCdpJsonAsync(browser, "Page.getLayoutMetrics").ConfigureAwait(continueOnCapturedContext: true);
			if (metrics.TryGetProperty("cssContentSize", out JsonElement sizeEl))
			{
				double width = sizeEl.TryGetProperty("width", out JsonElement wEl) ? wEl.GetDouble() : 1280.0;
				double height = sizeEl.TryGetProperty("height", out JsonElement hEl) ? hEl.GetDouble() : 800.0;
				cdpParams["captureBeyondViewport"] = true;
				cdpParams["clip"] = new Dictionary<string, object>
				{
					["x"] = 0,
					["y"] = 0,
					["width"] = Math.Clamp(width, 1.0, 4096.0),
					["height"] = Math.Clamp(height, 1.0, 16384.0),
					["scale"] = 1
				};
			}
		}

		JsonElement shot = await ExecuteCdpJsonAsync(browser, "Page.captureScreenshot", cdpParams).ConfigureAwait(continueOnCapturedContext: true);
		string base64 = shot.TryGetProperty("data", out JsonElement dataEl) ? (dataEl.GetString() ?? string.Empty) : string.Empty;
		if (string.IsNullOrEmpty(base64))
		{
			throw new InvalidOperationException("CDP Page.captureScreenshot returned empty image data.");
		}
		return new
		{
			mimeType = fmt == "jpeg" ? "image/jpeg" : "image/png",
			base64,
			url = browser.GetBrowser()?.MainFrame?.Url ?? browser.Address ?? string.Empty,
			title = tab.Title
		};
	}

	internal async Task<object> EvaluateControlScriptAsync(string? tabId, string expression, bool awaitPromise = true)
	{
		ChromiumWebBrowser browser = ResolveControlTab(tabId).Browser!;
		Dictionary<string, object> cdpParams = new Dictionary<string, object>
		{
			["expression"] = expression,
			["awaitPromise"] = awaitPromise,
			["returnByValue"] = true,
			["userGesture"] = true
		};
		return await ExecuteCdpJsonAsync(browser, "Runtime.evaluate", cdpParams).ConfigureAwait(continueOnCapturedContext: true);
	}

	internal async Task<object> ExecuteControlCdpAsync(string? tabId, string method, JsonElement? paramsElement)
	{
		ChromiumWebBrowser browser = ResolveControlTab(tabId).Browser!;
		Dictionary<string, object>? dict = JsonElementToCdpDict(paramsElement);
		return await ExecuteCdpJsonAsync(browser, method, dict).ConfigureAwait(continueOnCapturedContext: true);
	}

	internal async Task<object> ManageControlCookiesAsync(string op, string? tabId, JsonElement? paramsElement)
	{
		ChromiumWebBrowser browser = ResolveControlTab(tabId).Browser!;
		string currentUrl = browser.GetBrowser()?.MainFrame?.Url ?? browser.Address ?? string.Empty;
		if (op == "cookies_get")
		{
			Dictionary<string, object> cdpParams = new Dictionary<string, object>();
			bool all = paramsElement is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty("all", out JsonElement allEl) && allEl.ValueKind == JsonValueKind.True;
			if (!all)
			{
				string? targetUrl = null;
				if (paramsElement is { ValueKind: JsonValueKind.Object } obj2 && obj2.TryGetProperty("url", out JsonElement urlEl) && urlEl.ValueKind == JsonValueKind.String)
				{
					targetUrl = urlEl.GetString();
				}
				if (string.IsNullOrWhiteSpace(targetUrl))
				{
					targetUrl = currentUrl;
				}
				if (IsHttpPage(targetUrl))
				{
					cdpParams["urls"] = new[] { targetUrl };
				}
			}
			return await ExecuteCdpJsonAsync(browser, "Network.getCookies", cdpParams).ConfigureAwait(continueOnCapturedContext: true);
		}
		if (op == "cookies_set")
		{
			Dictionary<string, object> cdpParams = JsonElementToCdpDict(paramsElement) ?? new Dictionary<string, object>();
			if (!cdpParams.ContainsKey("url") && !cdpParams.ContainsKey("domain") && IsHttpPage(currentUrl))
			{
				cdpParams["url"] = currentUrl;
			}
			return await ExecuteCdpJsonAsync(browser, "Network.setCookie", cdpParams).ConfigureAwait(continueOnCapturedContext: true);
		}
		if (op == "cookies_clear")
		{
			Dictionary<string, object> dict = JsonElementToCdpDict(paramsElement) ?? new Dictionary<string, object>();
			bool all = dict.TryGetValue("all", out object? allObj) && allObj is bool b && b;
			if (all)
			{
				return await ExecuteCdpJsonAsync(browser, "Network.clearBrowserCookies").ConfigureAwait(continueOnCapturedContext: true);
			}
			if (dict.TryGetValue("name", out object? nameObj) && nameObj is string cookieName && !string.IsNullOrWhiteSpace(cookieName))
			{
				if (!dict.ContainsKey("url") && !dict.ContainsKey("domain") && IsHttpPage(currentUrl))
				{
					dict["url"] = currentUrl;
				}
				return await ExecuteCdpJsonAsync(browser, "Network.deleteCookies", dict).ConfigureAwait(continueOnCapturedContext: true);
			}
			if (!IsHttpPage(currentUrl))
			{
				throw new InvalidOperationException("Current tab does not have an HTTP/HTTPS URL.");
			}
			JsonElement existing = await ExecuteCdpJsonAsync(browser, "Network.getCookies", new Dictionary<string, object> { ["urls"] = new[] { currentUrl } }).ConfigureAwait(continueOnCapturedContext: true);
			int deleted = 0;
			if (existing.TryGetProperty("cookies", out JsonElement cookiesEl) && cookiesEl.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement cookie in cookiesEl.EnumerateArray())
				{
					string? cname = cookie.TryGetProperty("name", out JsonElement nEl) ? nEl.GetString() : null;
					string? cdomain = cookie.TryGetProperty("domain", out JsonElement dEl) ? dEl.GetString() : null;
					string? cpath = cookie.TryGetProperty("path", out JsonElement pEl) ? pEl.GetString() : "/";
					if (!string.IsNullOrEmpty(cname))
					{
						Dictionary<string, object> delParams = new Dictionary<string, object>
						{
							["name"] = cname,
							["url"] = currentUrl
						};
						if (!string.IsNullOrEmpty(cdomain))
						{
							delParams["domain"] = cdomain;
						}
						if (!string.IsNullOrEmpty(cpath))
						{
							delParams["path"] = cpath;
						}
						await ExecuteCdpJsonAsync(browser, "Network.deleteCookies", delParams).ConfigureAwait(continueOnCapturedContext: true);
						deleted++;
					}
				}
			}
			return new { cleared = deleted, url = currentUrl };
		}
		throw new ArgumentException("Unknown cookie operation: " + op);
	}

	internal async Task<string> GetControlAriaV2Async(string? tabId = null)
	{
		ChromiumWebBrowser browser = ResolveControlTab(tabId).Browser!;
		if (!IsHttpPage(await ReadControlUrlAsync(browser)))
		{
			return "3F page is still loading. Retry shortly.";
		}
		string script = @"(() => {
			let n = 0;
			const selector = 'a[href],button,input,textarea,select,[contenteditable=""true""],[role=button],[role=link],[role=textbox],[role=combobox],[role=tab],[role=checkbox],[role=menuitem]';
			const items = [...document.querySelectorAll(selector)].slice(0, 140).map(e => {
				const id = '3f-agent-' + (++n);
				e.dataset.threeFAgentId = id;
				const tag = e.tagName.toLowerCase();
				const role = e.getAttribute('role') || tag;
				const hints = [];
				if (tag === 'input' && e.type) hints.push('type=' + e.type);
				const ac = e.getAttribute('autocomplete');
				if (ac) hints.push('autocomplete=' + ac);
				const nm = e.getAttribute('name');
				if (nm) hints.push('name=' + nm);
				const labelText = (e.type === 'password')
					? (e.getAttribute('aria-label') || e.placeholder || '')
					: (e.getAttribute('aria-label') || e.innerText || e.value || e.placeholder || e.title || '');
				const cleanLabel = String(labelText).trim().replace(/\s+/g, ' ').slice(0, 160);
				const hintStr = hints.length ? ' (' + hints.join(', ') + ')' : '';
				return '[' + id + '] ' + role + hintStr + ' ' + cleanLabel;
			});
			return items.join('\n') + '\n' + (document.body?.innerText || '').slice(0, 6000);
		})()";
		JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
		return (javascriptResponse.Success && javascriptResponse.Result is string text) ? text : string.Empty;
	}

	internal async Task<string> ActControlPageV2Async(string action, string? tabId = null)
	{
		BrowserTab targetTab = ResolveControlTab(tabId);
		ChromiumWebBrowser browser = targetTab.Browser!;
		if (!IsHttpPage(await ReadControlUrlAsync(browser)))
		{
			return "3F page is still loading. Retry shortly.";
		}
		string trimmedAction = (action ?? string.Empty).Trim();

		Match scrollMatch = Regex.Match(trimmedAction, "^scroll\\s+(down|up|top|bottom)$", RegexOptions.IgnoreCase);
		if (scrollMatch.Success)
		{
			string dir = scrollMatch.Groups[1].Value.ToLowerInvariant();
			string scrollJs = dir switch
			{
				"top" => "window.scrollTo(0, 0); 'Scrolled top';",
				"bottom" => "window.scrollTo(0, document.body.scrollHeight); 'Scrolled bottom';",
				"up" => "window.scrollBy(0, -600); 'Scrolled up';",
				_ => "window.scrollBy(0, 600); 'Scrolled down';"
			};
			JavascriptResponse scrollResp = await browser.EvaluateScriptAsync(scrollJs).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
			return (!scrollResp.Success) ? "Scroll failed" : (scrollResp.Result?.ToString() ?? "Scrolled");
		}

		Match clickXyMatch = Regex.Match(trimmedAction, "^click_xy\\s+(-?\\d+(?:\\.\\d+)?)\\s+(-?\\d+(?:\\.\\d+)?)$", RegexOptions.IgnoreCase);
		if (clickXyMatch.Success)
		{
			double x = double.Parse(clickXyMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
			double y = double.Parse(clickXyMatch.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
			await DispatchCdpMouseClickAsync(browser, x, y).ConfigureAwait(continueOnCapturedContext: true);
			return $"Clicked ({x:0.##}, {y:0.##}) via CDP";
		}

		Match pressMatch = Regex.Match(trimmedAction, "^press\\s+([A-Za-z0-9_]+)$", RegexOptions.IgnoreCase);
		if (pressMatch.Success)
		{
			string rawKey = pressMatch.Groups[1].Value;
			await DispatchCdpKeyPressAsync(browser, rawKey).ConfigureAwait(continueOnCapturedContext: true);
			return "Pressed " + rawKey;
		}

		Match match = Regex.Match(trimmedAction, "^(click_cdp|click|type|fill|upload|select|hover|focus|clear)\\s+\\[?(3f-agent-\\d+)\\]?\\s*(.*)$", RegexOptions.IgnoreCase);
		if (!match.Success)
		{
			throw new ArgumentException("Supported actions: click [3f-agent-N], click_cdp [3f-agent-N], click_xy X Y, hover [3f-agent-N], focus [3f-agent-N], clear [3f-agent-N], type [3f-agent-N] text, fill [3f-agent-N] text, select [3f-agent-N] value, upload [3f-agent-N] filePath, scroll down|up|top|bottom, press Enter|Tab|Escape|Backspace|Space|ArrowDown|ArrowUp.");
		}

		string verb = match.Groups[1].Value.ToLowerInvariant();
		string agentId = match.Groups[2].Value;
		string argText = match.Groups[3].Value.Trim().Trim('"');

		if (verb == "click_cdp" || verb == "hover")
		{
			(double x, double y, bool found) = await GetElementCenterAsync(browser, agentId).ConfigureAwait(continueOnCapturedContext: true);
			if (!found)
			{
				return "Target not found";
			}
			if (verb == "hover")
			{
				await ExecuteCdpJsonAsync(browser, "Input.dispatchMouseEvent", new Dictionary<string, object>
				{
					["type"] = "mouseMoved",
					["x"] = x,
					["y"] = y
				}).ConfigureAwait(continueOnCapturedContext: true);
				return "Hovered";
			}
			await DispatchCdpMouseClickAsync(browser, x, y).ConfigureAwait(continueOnCapturedContext: true);
			return "Clicked via CDP";
		}

		if (verb == "focus")
		{
			string focusJs = $"(() => {{const e=document.querySelector('[data-three-f-agent-id=\"{agentId}\"]');if(!e)return 'Target not found';e.scrollIntoView({{block:'center',inline:'center'}});e.focus();return 'Focused';}})()";
			JavascriptResponse focusResp = await browser.EvaluateScriptAsync(focusJs).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
			return (!focusResp.Success) ? "Focus failed" : (focusResp.Result?.ToString() ?? "Focused");
		}

		if (verb == "clear")
		{
			string clearJs = $"(() => {{const e=document.querySelector('[data-three-f-agent-id=\"{agentId}\"]');if(!e)return 'Target not found';e.focus();if('value' in e){{const s=Object.getOwnPropertyDescriptor(Object.getPrototypeOf(e),'value')?.set;s?s.call(e,''):(e.value='');}}else if(e.isContentEditable){{e.textContent='';}}else{{return 'Target is not editable';}}e.dispatchEvent(new Event('input',{{bubbles:true}}));e.dispatchEvent(new Event('change',{{bubbles:true}}));return 'Cleared';}})()";
			JavascriptResponse clearResp = await browser.EvaluateScriptAsync(clearJs).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
			return (!clearResp.Success) ? "Clear failed" : (clearResp.Result?.ToString() ?? "Cleared");
		}

		if (verb == "upload")
		{
			if (string.IsNullOrWhiteSpace(argText) || !File.Exists(argText))
			{
				throw new ArgumentException("Upload file not found: " + argText);
			}
			targetTab.PendingAgentUploadFile = Path.GetFullPath(argText);
			string uploadClickScript = $"(() => {{const e=document.querySelector('[data-three-f-agent-id=\"{agentId}\"]');if(!e)return 'Target not found';e.click();return 'Clicked';}})()";
			JavascriptResponse uploadResp = await browser.EvaluateScriptAsync(uploadClickScript).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
			return (!uploadResp.Success) ? "File upload trigger failed" : (uploadResp.Result?.ToString() ?? "Clicked");
		}

		if (verb == "select")
		{
			string optJson = JsonSerializer.Serialize(argText);
			string selectScript = $"(() => {{const e=document.querySelector('[data-three-f-agent-id=\"{agentId}\"]');if(!e||!e.options)return 'Target not selectable';const q={optJson}.toLowerCase();const opt=[...e.options].find(o=>o.value.toLowerCase()===q||o.textContent.trim().toLowerCase()===q||o.textContent.trim().toLowerCase().includes(q));if(!opt)return 'Option not found';e.value=opt.value;e.dispatchEvent(new Event('input',{{bubbles:true}}));e.dispatchEvent(new Event('change',{{bubbles:true}}));return 'Typed';}})()";
			JavascriptResponse selectResp = await browser.EvaluateScriptAsync(selectScript).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
			return (!selectResp.Success) ? "Select failed" : (selectResp.Result?.ToString() ?? "Typed");
		}

		string textJson = JsonSerializer.Serialize(match.Groups[3].Value);
		string script = $"(() => {{const e=document.querySelector('[data-three-f-agent-id=\"{agentId}\"]');if(!e)return 'Target not found';if({JsonSerializer.Serialize(verb)}==='click'){{e.click();return 'Clicked';}}e.focus();if('value' in e){{const s=Object.getOwnPropertyDescriptor(Object.getPrototypeOf(e),'value')?.set;s?s.call(e,{textJson}):(e.value={textJson});}}else if(e.isContentEditable){{e.textContent={textJson};}}else{{return 'Target is not editable';}}e.dispatchEvent(new Event('input',{{bubbles:true}}));e.dispatchEvent(new Event('change',{{bubbles:true}}));return 'Typed';}})()";
		JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
		return (!javascriptResponse.Success) ? "Page action failed" : (javascriptResponse.Result?.ToString() ?? string.Empty);
	}

	internal async Task<object> EnableControlPasskeyAsync(string? tabId, ThreeFAuthVault vault, string? rpIdFilter = null)
	{
		BrowserTab tab = ResolveControlTab(tabId);
		ChromiumWebBrowser browser = tab.Browser!;
		DevToolsClient devTools = browser.GetDevToolsClient();
		WebAuthnClient webAuthn = devTools.WebAuthn;

		DevToolsMethodResponse enableResp = await webAuthn.EnableAsync(enableUI: false).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
		if (!enableResp.Success)
		{
			throw new InvalidOperationException("CDP WebAuthn.enable failed: " + enableResp.ResponseAsJsonString);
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
				throw new InvalidOperationException("CDP WebAuthn.addVirtualAuthenticator returned no authenticatorId.");
			}
			authId = addAuthResp.AuthenticatorId;
			_tabVirtualAuthenticators[tab.Id] = authId;
		}
		else
		{
			await webAuthn.ClearCredentialsAsync(authId).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
		}

		IReadOnlyList<ThreeFAuthVault.StoredPasskeyRecord> saved = vault.GetPasskeysForAuthenticator(rpIdFilter);
		int loadedCount = 0;
		List<string> rpIds = new List<string>();
		List<string> loadErrors = new List<string>();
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
				loadedCount++;
				if (!rpIds.Contains(item.RpId, StringComparer.OrdinalIgnoreCase))
				{
					rpIds.Add(item.RpId);
				}
			}
			catch (Exception ex)
			{
				loadErrors.Add(ex.Message);
			}
		}

		return new
		{
			authenticatorId = authId,
			loadedCount,
			rpIds,
			loadErrors,
			tabId = tab.Id
		};
	}

	internal async Task<object> SyncControlPasskeyAsync(string? tabId, ThreeFAuthVault vault)
	{
		BrowserTab tab = ResolveControlTab(tabId);
		if (!_tabVirtualAuthenticators.TryGetValue(tab.Id, out string? authId) || string.IsNullOrEmpty(authId))
		{
			throw new InvalidOperationException("No virtual passkey authenticator is active on this tab. Call passkey_enable first.");
		}
		ChromiumWebBrowser browser = tab.Browser!;
		WebAuthnClient webAuthn = browser.GetDevToolsClient().WebAuthn;
		GetCredentialsResponse credsResp = await webAuthn.GetCredentialsAsync(authId).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
		if (credsResp == null)
		{
			throw new InvalidOperationException("CDP WebAuthn.getCredentials returned null.");
		}
		List<ThreeFAuthVault.StoredPasskeyRecord> records = new List<ThreeFAuthVault.StoredPasskeyRecord>();
		if (credsResp.Credentials != null)
		{
			foreach (Credential c in credsResp.Credentials)
			{
				if (c.CredentialId == null || c.PrivateKey == null || string.IsNullOrWhiteSpace(c.RpId))
				{
					continue;
				}
				records.Add(new ThreeFAuthVault.StoredPasskeyRecord
				{
					CredentialId = Convert.ToBase64String(c.CredentialId),
					RpId = c.RpId,
					PrivateKey = Convert.ToBase64String(c.PrivateKey),
					UserHandle = (c.UserHandle != null && c.UserHandle.Length > 0) ? Convert.ToBase64String(c.UserHandle) : null,
					UserName = c.UserName ?? string.Empty,
					UserDisplayName = c.UserDisplayName ?? string.Empty,
					SignCount = c.SignCount,
					IsResidentKey = c.IsResidentCredential,
					BackupEligibility = c.BackupEligibility,
					BackupState = c.BackupState
				});
			}
		}
		int syncedCount = vault.UpsertPasskeys(records);
		return new
		{
			authenticatorId = authId,
			syncedCount,
			passkeys = vault.ListPasskeys()
		};
	}

	internal async Task<object> DeleteControlPasskeyAsync(string? tabId, ThreeFAuthVault vault, string credentialId)
	{
		bool deletedFromVault = vault.DeletePasskey(credentialId);
		bool removedFromTab = false;
		try
		{
			BrowserTab tab = ResolveControlTab(tabId);
			if (_tabVirtualAuthenticators.TryGetValue(tab.Id, out string? authId) && !string.IsNullOrEmpty(authId) && tab.Browser != null)
			{
				byte[] rawId = Convert.FromBase64String(credentialId.Trim());
				DevToolsMethodResponse resp = await tab.Browser.GetDevToolsClient().WebAuthn.RemoveCredentialAsync(authId, rawId).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
				removedFromTab = resp.Success;
			}
		}
		catch
		{
		}
		return new
		{
			deleted = deletedFromVault,
			removedFromTab
		};
	}

	internal async Task<object> AutoLoginControlTabAsync(string? tabId, ThreeFAuthVault vault, string? idOrLabel, bool submit, bool enablePasskey)
	{
		BrowserTab tab = ResolveControlTab(tabId);
		ChromiumWebBrowser browser = tab.Browser!;
		string currentUrl = await ReadControlUrlAsync(browser).ConfigureAwait(continueOnCapturedContext: true) ?? string.Empty;
		if (!IsHttpPage(currentUrl))
		{
			throw new InvalidOperationException("Current tab does not have an HTTP/HTTPS page loaded.");
		}
		(string origin, string host) = ThreeFAuthVault.NormalizeOriginAndHost(currentUrl);

		bool passkeyAttached = false;
		if (enablePasskey)
		{
			try
			{
				await EnableControlPasskeyAsync(tab.Id, vault, host).ConfigureAwait(continueOnCapturedContext: true);
				passkeyAttached = true;
			}
			catch
			{
			}
		}

		ThreeFAuthVault.StoredCredentialRecord? cred = vault.FindBestCredentialForUrl(currentUrl, idOrLabel);
		if (cred == null)
		{
			return new
			{
				ok = false,
				origin,
				matchedLabel = (string?)null,
				usernameFilled = false,
				passwordFilled = false,
				totpFilled = false,
				passkeyAttached,
				submitted = false,
				needsManualVerification = false,
				reason = "No matching credential found in DPAPI vault for " + origin,
				currentUrl
			};
		}

		string totpCode = string.Empty;
		if (!string.IsNullOrWhiteSpace(cred.TotpSecret))
		{
			totpCode = ThreeFAuthVault.GenerateTotp(cred.TotpSecret).Code;
		}

		string fillScript = $@"(() => {{
			const uVal = {JsonSerializer.Serialize(cred.Username ?? string.Empty)};
			const pVal = {JsonSerializer.Serialize(cred.Password ?? string.Empty)};
			const tVal = {JsonSerializer.Serialize(totpCode)};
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
			if (!totpInput && !passInput && tVal) {{
				totpInput = inputs.find(i => i !== userInput && ['text', 'tel', 'number'].includes(i.type || 'text'));
			}}
			const usernameFilled = setVal(userInput, uVal);
			const passwordFilled = setVal(passInput, pVal);
			const totpFilled = setVal(totpInput, tVal);
			let submitTarget = null;
			const form = (passInput || userInput || totpInput)?.closest('form');
			const submitCand = (form ? form.querySelector('button[type=""submit""],input[type=""submit""],button:not([type=""button""])') : null)
				|| [...document.querySelectorAll('button[type=""submit""],input[type=""submit""],button')].find(b => isVisible(b) && /sign.?in|log.?in|submit|verify|continue|다음|로그인|확인/i.test((b.innerText || b.value || b.getAttribute('aria-label') || '')));
			let submitRect = null;
			if (submitCand && isVisible(submitCand)) {{
				submitCand.scrollIntoView({{ block: 'center', inline: 'center' }});
				const r = submitCand.getBoundingClientRect();
				submitRect = {{ x: r.left + r.width / 2, y: r.top + r.height / 2 }};
				submitTarget = true;
			}}
			return JSON.stringify({{
				hasCaptcha,
				usernameFilled,
				passwordFilled,
				totpFilled,
				submitTarget: Boolean(submitTarget),
				submitRect
			}});
		}})()";

		JavascriptResponse fillResp = await browser.EvaluateScriptAsync(fillScript).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
		if (!fillResp.Success || fillResp.Result is not string jsonResult)
		{
			throw new InvalidOperationException("Auto-login script evaluation failed.");
		}

		using JsonDocument doc = JsonDocument.Parse(jsonResult);
		JsonElement root = doc.RootElement;
		bool hasCaptcha = root.TryGetProperty("hasCaptcha", out JsonElement capEl) && capEl.GetBoolean();
		bool usernameFilled = root.TryGetProperty("usernameFilled", out JsonElement uEl) && uEl.GetBoolean();
		bool passwordFilled = root.TryGetProperty("passwordFilled", out JsonElement pEl) && pEl.GetBoolean();
		bool totpFilled = root.TryGetProperty("totpFilled", out JsonElement tEl) && tEl.GetBoolean();
		bool hasSubmit = root.TryGetProperty("submitTarget", out JsonElement sEl) && sEl.GetBoolean();

		bool submitted = false;
		if (submit && !hasCaptcha && (usernameFilled || passwordFilled || totpFilled))
		{
			if (hasSubmit && root.TryGetProperty("submitRect", out JsonElement rectEl) && rectEl.ValueKind == JsonValueKind.Object)
			{
				double sx = rectEl.GetProperty("x").GetDouble();
				double sy = rectEl.GetProperty("y").GetDouble();
				await DispatchCdpMouseClickAsync(browser, sx, sy).ConfigureAwait(continueOnCapturedContext: true);
				submitted = true;
			}
			else
			{
				await DispatchCdpKeyPressAsync(browser, "Enter").ConfigureAwait(continueOnCapturedContext: true);
				submitted = true;
			}
			await Task.Delay(500).ConfigureAwait(continueOnCapturedContext: true);
		}

		if (passkeyAttached)
		{
			try
			{
				await SyncControlPasskeyAsync(tab.Id, vault).ConfigureAwait(continueOnCapturedContext: true);
			}
			catch
			{
			}
		}

		string afterUrl = browser.GetBrowser()?.MainFrame?.Url ?? currentUrl;
		return new
		{
			ok = (usernameFilled || passwordFilled || totpFilled) && !hasCaptcha,
			origin,
			matchedLabel = cred.Label,
			usernameFilled,
			passwordFilled,
			totpFilled,
			passkeyAttached,
			submitted,
			needsManualVerification = hasCaptcha,
			currentUrl = afterUrl
		};
	}

	private async Task<JsonElement> ExecuteCdpJsonAsync(ChromiumWebBrowser browser, string method, IDictionary<string, object>? parameters = null)
	{
		DevToolsClient devTools = browser.GetDevToolsClient();
		DevToolsMethodResponse resp = await devTools
			.ExecuteDevToolsMethodAsync(method, parameters ?? new Dictionary<string, object>())
			.WaitAsync(TimeSpan.FromSeconds(20.0))
			.ConfigureAwait(continueOnCapturedContext: true);
		if (!resp.Success)
		{
			throw new InvalidOperationException($"CDP {method} failed: {resp.ResponseAsJsonString}");
		}
		if (string.IsNullOrWhiteSpace(resp.ResponseAsJsonString))
		{
			using JsonDocument emptyDoc = JsonDocument.Parse("{}");
			return emptyDoc.RootElement.Clone();
		}
		using JsonDocument doc = JsonDocument.Parse(resp.ResponseAsJsonString);
		return doc.RootElement.Clone();
	}

	private static Dictionary<string, object>? JsonElementToCdpDict(JsonElement? element)
	{
		if (element is not { ValueKind: JsonValueKind.Object } obj)
		{
			return null;
		}
		Dictionary<string, object> dict = new Dictionary<string, object>(StringComparer.Ordinal);
		foreach (JsonProperty prop in obj.EnumerateObject())
		{
			object? converted = JsonElementToNetObject(prop.Value);
			if (converted != null)
			{
				dict[prop.Name] = converted;
			}
		}
		return dict;
	}

	private static object? JsonElementToNetObject(JsonElement el)
	{
		switch (el.ValueKind)
		{
			case JsonValueKind.Object:
			{
				Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
				foreach (JsonProperty p in el.EnumerateObject())
				{
					object? v = JsonElementToNetObject(p.Value);
					if (v != null)
					{
						d[p.Name] = v;
					}
				}
				return d;
			}
			case JsonValueKind.Array:
				return el.EnumerateArray().Select(JsonElementToNetObject).ToArray();
			case JsonValueKind.String:
				return el.GetString();
			case JsonValueKind.Number:
				if (el.TryGetInt64(out long l))
				{
					return l;
				}
				return el.GetDouble();
			case JsonValueKind.True:
				return true;
			case JsonValueKind.False:
				return false;
			default:
				return null;
		}
	}

	private static async Task<(double X, double Y, bool Found)> GetElementCenterAsync(ChromiumWebBrowser browser, string agentId)
	{
		string js = $@"(() => {{
			const e = document.querySelector('[data-three-f-agent-id=""{agentId}""]');
			if (!e) return JSON.stringify({{ found: false }});
			e.scrollIntoView({{ block: 'center', inline: 'center' }});
			const r = e.getBoundingClientRect();
			return JSON.stringify({{ found: true, x: r.left + r.width / 2, y: r.top + r.height / 2 }});
		}})()";
		JavascriptResponse resp = await browser.EvaluateScriptAsync(js).WaitAsync(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: true);
		if (!resp.Success || resp.Result is not string raw)
		{
			return (0, 0, false);
		}
		using JsonDocument doc = JsonDocument.Parse(raw);
		if (!doc.RootElement.TryGetProperty("found", out JsonElement fEl) || !fEl.GetBoolean())
		{
			return (0, 0, false);
		}
		return (doc.RootElement.GetProperty("x").GetDouble(), doc.RootElement.GetProperty("y").GetDouble(), true);
	}

	private async Task DispatchCdpMouseClickAsync(ChromiumWebBrowser browser, double x, double y)
	{
		await ExecuteCdpJsonAsync(browser, "Input.dispatchMouseEvent", new Dictionary<string, object>
		{
			["type"] = "mouseMoved",
			["x"] = x,
			["y"] = y
		}).ConfigureAwait(continueOnCapturedContext: true);
		await ExecuteCdpJsonAsync(browser, "Input.dispatchMouseEvent", new Dictionary<string, object>
		{
			["type"] = "mousePressed",
			["x"] = x,
			["y"] = y,
			["button"] = "left",
			["clickCount"] = 1
		}).ConfigureAwait(continueOnCapturedContext: true);
		await ExecuteCdpJsonAsync(browser, "Input.dispatchMouseEvent", new Dictionary<string, object>
		{
			["type"] = "mouseReleased",
			["x"] = x,
			["y"] = y,
			["button"] = "left",
			["clickCount"] = 1
		}).ConfigureAwait(continueOnCapturedContext: true);
	}

	private async Task DispatchCdpKeyPressAsync(ChromiumWebBrowser browser, string keyName)
	{
		string normalized = keyName.Trim().ToLowerInvariant();
		(string key, string code, int vk, string? text) = normalized switch
		{
			"enter" => ("Enter", "Enter", 13, "\r"),
			"tab" => ("Tab", "Tab", 9, null),
			"escape" or "esc" => ("Escape", "Escape", 27, null),
			"backspace" => ("Backspace", "Backspace", 8, null),
			"space" => (" ", "Space", 32, " "),
			"arrowdown" or "down" => ("ArrowDown", "ArrowDown", 40, null),
			"arrowup" or "up" => ("ArrowUp", "ArrowUp", 38, null),
			"arrowleft" or "left" => ("ArrowLeft", "ArrowLeft", 37, null),
			"arrowright" or "right" => ("ArrowRight", "ArrowRight", 39, null),
			_ => throw new ArgumentException("Unsupported key: " + keyName)
		};
		Dictionary<string, object> downParams = new Dictionary<string, object>
		{
			["type"] = "rawKeyDown",
			["key"] = key,
			["code"] = code,
			["windowsVirtualKeyCode"] = vk,
			["nativeVirtualKeyCode"] = vk
		};
		await ExecuteCdpJsonAsync(browser, "Input.dispatchKeyEvent", downParams).ConfigureAwait(continueOnCapturedContext: true);
		if (text != null)
		{
			await ExecuteCdpJsonAsync(browser, "Input.dispatchKeyEvent", new Dictionary<string, object>
			{
				["type"] = "char",
				["text"] = text
			}).ConfigureAwait(continueOnCapturedContext: true);
		}
		await ExecuteCdpJsonAsync(browser, "Input.dispatchKeyEvent", new Dictionary<string, object>
		{
			["type"] = "keyUp",
			["key"] = key,
			["code"] = code,
			["windowsVirtualKeyCode"] = vk,
			["nativeVirtualKeyCode"] = vk
		}).ConfigureAwait(continueOnCapturedContext: true);
	}
}
