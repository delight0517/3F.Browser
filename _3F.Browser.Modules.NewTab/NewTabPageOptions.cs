namespace _3F.Browser.Modules.NewTab;

internal sealed record NewTabPageOptions(string DisplayName, string AccentHex, string FontFamily, string? BackgroundDataUri, bool ShowShortcuts, bool ShowWidgets, string SearchProvider = "google");
