using System;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CefSharp;
using CefSharp.DevTools.Page;
using _3F.Browser.Modules.FocusFense;

namespace _3F.Browser.Modules.BrowserShell;

internal static class GoogleSearchEarlyInstaller
{
	private sealed class Registration
	{
		internal readonly SemaphoreSlim Gate = new SemaphoreSlim(1);

		internal string? Fingerprint;

		internal string? Identifier;

		internal string? PendingRemoval;
	}

	private static readonly ConditionalWeakTable<IWebBrowser, Registration> Registrations = new ConditionalWeakTable<IWebBrowser, Registration>();

	internal static async Task PrepareAsync(IWebBrowser browser, GoogleSearchEarlyPolicy policy)
	{
		Registration registration = Registrations.GetValue(browser, (IWebBrowser _) => new Registration());
		await registration.Gate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			PageClient page = browser.GetDevToolsClient().Page;
			string pendingRemoval = registration.PendingRemoval;
			if (pendingRemoval != null)
			{
				await page.RemoveScriptToEvaluateOnNewDocumentAsync(pendingRemoval).ConfigureAwait(continueOnCapturedContext: false);
				registration.PendingRemoval = null;
			}
			string script = policy.CreateDocumentScript();
			string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script)));
			if (!(registration.Fingerprint == fingerprint))
			{
				await page.EnableAsync().ConfigureAwait(continueOnCapturedContext: false);
				AddScriptToEvaluateOnNewDocumentResponse addScriptToEvaluateOnNewDocumentResponse = await page.AddScriptToEvaluateOnNewDocumentAsync(script).ConfigureAwait(continueOnCapturedContext: false);
				if (string.IsNullOrWhiteSpace(addScriptToEvaluateOnNewDocumentResponse.Identifier))
				{
					throw new InvalidOperationException("Google early policy script was not registered.");
				}
				string identifier = registration.Identifier;
				registration.Identifier = addScriptToEvaluateOnNewDocumentResponse.Identifier;
				registration.Fingerprint = fingerprint;
				if (identifier != null)
				{
					registration.PendingRemoval = identifier;
					await page.RemoveScriptToEvaluateOnNewDocumentAsync(identifier).ConfigureAwait(continueOnCapturedContext: false);
					registration.PendingRemoval = null;
				}
			}
		}
		finally
		{
			registration.Gate.Release();
		}
	}
}
