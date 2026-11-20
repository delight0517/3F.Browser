using System;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace _3F.Browser.Modules.BrowserShell;

internal static class ExternalProtocolLauncher
{
	private static readonly Regex SchemeRegex = new Regex(@"^[a-zA-Z][a-zA-Z0-9+.-]*(?=:)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

	public static bool IsExternalProtocol(string? rawUrl, out string scheme)
	{
		scheme = string.Empty;
		if (string.IsNullOrWhiteSpace(rawUrl))
		{
			return false;
		}

		string trimmed = rawUrl.Trim();

		if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
		{
			scheme = uri.Scheme.ToLowerInvariant();
		}
		else
		{
			Match match = SchemeRegex.Match(trimmed);
			if (match.Success)
			{
				scheme = match.Value.ToLowerInvariant();
			}
		}

		if (string.IsNullOrEmpty(scheme))
		{
			return false;
		}

		switch (scheme)
		{
			case "http":
			case "https":
			case "file":
			case "about":
			case "data":
			case "blob":
			case "javascript":
			case "chrome":
			case "chrome-extension":
			case "devtools":
			case "ws":
			case "wss":
				return false;
			default:
				return true;
		}
	}

	public static bool TryLaunchExternalProtocol(string? rawUrl)
	{
		if (string.IsNullOrWhiteSpace(rawUrl))
		{
			return false;
		}

		if (!IsExternalProtocol(rawUrl, out string scheme))
		{
			return false;
		}

		try
		{
			ProcessStartInfo psi = new ProcessStartInfo
			{
				FileName = rawUrl.Trim(),
				UseShellExecute = true
			};
			Process? proc = Process.Start(psi);
			Program.QaLog($"External protocol successfully launched via shell: scheme={scheme} url={rawUrl} procId={proc?.Id}");
			return true;
		}
		catch (Exception ex)
		{
			Program.QaLog($"External protocol launch failed: scheme={scheme} url={rawUrl} error={ex.Message}");
			return false;
		}
	}
}
