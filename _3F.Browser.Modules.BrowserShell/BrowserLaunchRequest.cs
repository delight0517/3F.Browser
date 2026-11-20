using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace _3F.Browser.Modules.BrowserShell;

internal static class BrowserLaunchRequest
{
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

			if (text.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || text.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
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
