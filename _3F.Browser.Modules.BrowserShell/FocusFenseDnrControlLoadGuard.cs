using _3F.Browser.Modules.FocusFense;

namespace _3F.Browser.Modules.BrowserShell;

internal static class FocusFenseDnrControlLoadGuard
{
	internal static bool IsStaleCompletion(string eventUrl, string? currentMainFrameUrl, bool registered)
	{
		if (registered && !FocusFenseDnrController.IsControlUrl(eventUrl))
		{
			return FocusFenseDnrController.IsControlUrl(currentMainFrameUrl ?? string.Empty);
		}
		return false;
	}
}
