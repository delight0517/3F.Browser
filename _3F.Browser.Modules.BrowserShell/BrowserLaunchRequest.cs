using System;
using System.Collections.Generic;
using System.Linq;

namespace _3F.Browser.Modules.BrowserShell;

internal static class BrowserLaunchRequest
{
	public static string? Resolve(IEnumerable<string> arguments)
	{
		foreach (string argument in arguments)
		{
			string text = argument.Trim();
			if (text.Length != 0 && !text.StartsWith("-", StringComparison.Ordinal) && (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) && !text.Any(char.IsControl) && Uri.TryCreate(text, UriKind.Absolute, out Uri result) && (!(result.Scheme != Uri.UriSchemeHttp) || !(result.Scheme != Uri.UriSchemeHttps)) && !string.IsNullOrWhiteSpace(result.Host) && string.IsNullOrEmpty(result.UserInfo))
			{
				return result.AbsoluteUri;
			}
		}
		return null;
	}
}
