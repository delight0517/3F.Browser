using System;

namespace _3F.Browser.Modules.Search;

internal sealed record SearchProviderOption(string Id, string Name, string SearchPrefix, string FormAction)
{
	public string CreateSearchUri(string query)
	{
		return SearchPrefix + Uri.EscapeDataString(query);
	}
}
