using System.Runtime.CompilerServices;

namespace _3F.Browser.Modules.Appearance;

internal sealed record BrowserAppearance(string AccentHex, string FontFamily, float FontSize, string? BackgroundImagePath, bool ShowShortcuts, bool ShowWidgets, string SearchProvider = "google", bool EnablePageContentScanning = false, bool EnableSearchResultScanning = true, bool EnableYoutubeFeedScanning = false, bool HideYoutubeResultsWhenBudgetExceeded = false, bool NightMode = false)
{
	public static BrowserAppearance Default { get; } = new BrowserAppearance("#4F8EF7", "Segoe UI", 9.5f, null, ShowShortcuts: true, ShowWidgets: true);


	[CompilerGenerated]
	private BrowserAppearance(BrowserAppearance original)
	{
		AccentHex = original.AccentHex;
		FontFamily = original.FontFamily;
		FontSize = original.FontSize;
		BackgroundImagePath = original.BackgroundImagePath;
		ShowShortcuts = original.ShowShortcuts;
		ShowWidgets = original.ShowWidgets;
		SearchProvider = original.SearchProvider;
		EnablePageContentScanning = original.EnablePageContentScanning;
		EnableSearchResultScanning = original.EnableSearchResultScanning;
		EnableYoutubeFeedScanning = original.EnableYoutubeFeedScanning;
		HideYoutubeResultsWhenBudgetExceeded = original.HideYoutubeResultsWhenBudgetExceeded;
		NightMode = original.NightMode;
	}
}
