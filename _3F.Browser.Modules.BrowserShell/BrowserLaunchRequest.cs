using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed record WebAppLaunchOptions(
	bool IsAppMode,
	string? AppUrl,
	string? AppId,
	string? AppName,
	string? InstallAppUrl);

internal static class BrowserLaunchRequest
{
	public static WebAppLaunchOptions ResolveAppOptions(IEnumerable<string> arguments)
	{
		string? appUrl = null;
		string? appId = null;
		string? appName = null;
		string? installAppUrl = null;

		if (arguments != null)
		{
			foreach (string raw in arguments)
			{
				string text = raw.Trim();
				if (text.StartsWith("--app=", StringComparison.OrdinalIgnoreCase))
				{
					appUrl = TrimQuotes(text.Substring(6));
				}
				else if (text.StartsWith("--app-id=", StringComparison.OrdinalIgnoreCase))
				{
					appId = TrimQuotes(text.Substring(9));
				}
				else if (text.StartsWith("--app-name=", StringComparison.OrdinalIgnoreCase))
				{
					appName = TrimQuotes(text.Substring(11));
				}
				else if (text.StartsWith("--install-app=", StringComparison.OrdinalIgnoreCase))
				{
					installAppUrl = TrimQuotes(text.Substring(14));
				}
			}
		}

		bool isAppMode = !string.IsNullOrWhiteSpace(appUrl) || !string.IsNullOrWhiteSpace(appId);
		return new WebAppLaunchOptions(isAppMode, appUrl, appId, appName, installAppUrl);
	}

	private static string TrimQuotes(string value)
	{
		string text = value.Trim();
		if (text.Length >= 2 && ((text.StartsWith("\"") && text.EndsWith("\"")) || (text.StartsWith("'") && text.EndsWith("'"))))
		{
			return text.Substring(1, text.Length - 2).Trim();
		}
		return text;
	}

	public static string? Resolve(IEnumerable<string> arguments)
	{
		if (arguments == null)
		{
			return null;
		}

		foreach (string argument in arguments)
		{
			string text = argument.Trim();
			if (text.Length == 0)
			{
				continue;
			}

			if (text.Length >= 2 && ((text.StartsWith("\"") && text.EndsWith("\"")) || (text.StartsWith("'") && text.EndsWith("'"))))
			{
				text = text.Substring(1, text.Length - 2).Trim();
			}

			if (text.StartsWith("--url=", StringComparison.OrdinalIgnoreCase))
			{
				text = text.Substring(6).Trim();
			}
			else if (text.StartsWith("-url=", StringComparison.OrdinalIgnoreCase))
			{
				text = text.Substring(5).Trim();
			}
			else if (text.StartsWith("/url:", StringComparison.OrdinalIgnoreCase))
			{
				text = text.Substring(5).Trim();
			}

			if (text.Length >= 2 && ((text.StartsWith("\"") && text.EndsWith("\"")) || (text.StartsWith("'") && text.EndsWith("'"))))
			{
				text = text.Substring(1, text.Length - 2).Trim();
			}

			if (text.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
			{
				try
				{
					if (File.Exists(text))
					{
						string[] lines = File.ReadAllLines(text);
						foreach (string line in lines)
						{
							string trimmed = line.Trim();
							if (trimmed.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
							{
								string target = trimmed.Substring(4).Trim();
								string? resolved = Resolve(new[] { target });
								if (resolved != null)
								{
									return resolved;
								}
							}
						}
					}
				}
				catch
				{
				}
			}

			if (text.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || text.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) || text.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
			{
				try
				{
					if (File.Exists(text))
					{
						return new Uri(Path.GetFullPath(text)).AbsoluteUri;
					}
				}
				catch
				{
				}
			}

			if (!text.StartsWith("-", StringComparison.Ordinal) && !text.StartsWith("/", StringComparison.Ordinal) && !text.Any(char.IsControl))
			{
				if (Uri.TryCreate(text, UriKind.Absolute, out Uri? result) && result != null)
				{
					if ((result.Scheme == Uri.UriSchemeHttp || result.Scheme == Uri.UriSchemeHttps) && !string.IsNullOrWhiteSpace(result.Host) && string.IsNullOrEmpty(result.UserInfo))
					{
						return result.AbsoluteUri;
					}
					if (result.Scheme == Uri.UriSchemeFile && !string.IsNullOrWhiteSpace(result.LocalPath))
					{
						return result.AbsoluteUri;
					}
				}
			}
		}
		return null;
	}
}
