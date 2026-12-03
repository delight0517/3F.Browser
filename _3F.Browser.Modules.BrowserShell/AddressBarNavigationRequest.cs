using System;
using System.Linq;
using System.Text;
using _3F.Browser.Modules.Search;

namespace _3F.Browser.Modules.BrowserShell;

internal static class AddressBarNavigationRequest
{
	public static string? Resolve(string? input, string? searchProvider)
	{
		if (string.IsNullOrWhiteSpace(input))
		{
			return null;
		}
		string text = input.Trim();
		if (text.Any(char.IsControl))
		{
			return null;
		}
		Uri result;
		bool flag = Uri.TryCreate(text, UriKind.Absolute, out result);
		if (flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = flag2;
		}
		if (flag && !string.IsNullOrWhiteSpace(result.Host) && string.IsNullOrEmpty(result.UserInfo))
		{
			return result.AbsoluteUri;
		}
		if (!text.Contains("://", StringComparison.Ordinal) && !text.Contains('@') && !text.Any(char.IsWhiteSpace) && text.Contains('.') && Uri.TryCreate("https://" + text, UriKind.Absolute, out Uri result2) && result2.Scheme == Uri.UriSchemeHttps && !string.IsNullOrWhiteSpace(result2.Host) && string.IsNullOrEmpty(result2.UserInfo))
		{
			return result2.AbsoluteUri;
		}
		return SearchProviderCatalog.Resolve(searchProvider).CreateSearchUri(text.Normalize(NormalizationForm.FormKC));
	}
}
