using System;
using System.Collections.Generic;
using System.Linq;

namespace _3F.Browser.Modules.Search;

internal static class SearchProviderCatalog
{
	public const string GoogleId = "google";

	public static IReadOnlyList<SearchProviderOption> Options { get; } = Array.AsReadOnly(new SearchProviderOption[3]
	{
		new SearchProviderOption("google", "Google", "https://www.google.com/search?q=", "https://www.google.com/search"),
		new SearchProviderOption("bing", "Bing", "https://www.bing.com/search?q=", "https://www.bing.com/search"),
		new SearchProviderOption("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q=", "https://duckduckgo.com/")
	});


	public static bool IsKnown(string? id)
	{
		string id2 = id;
		return Options.Any((SearchProviderOption option) => string.Equals(option.Id, id2, StringComparison.OrdinalIgnoreCase));
	}

	public static SearchProviderOption Resolve(string? id)
	{
		string id2 = id;
		return Options.FirstOrDefault((SearchProviderOption option) => string.Equals(option.Id, id2, StringComparison.OrdinalIgnoreCase)) ?? Options[0];
	}
}
