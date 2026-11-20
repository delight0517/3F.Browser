namespace _3F.Browser.Modules.BrowserShell;

internal static class AddressBarClickBehavior
{
	internal static bool ShouldSelectAll(bool leftButton, string? text)
	{
		if (leftButton)
		{
			return !string.IsNullOrEmpty(text);
		}
		return false;
	}

	internal static bool ShouldSelectAllAfterMouseUp(bool leftButton, bool pendingSelection, int selectionLength, int textLength)
	{
		if (leftButton && pendingSelection)
		{
			return textLength > 0;
		}
		return false;
	}
}
