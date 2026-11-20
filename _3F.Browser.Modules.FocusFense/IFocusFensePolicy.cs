using System;

namespace _3F.Browser.Modules.FocusFense;

internal interface IFocusFensePolicy
{
	bool IsBlocked(Uri uri);

	bool TryApplySearchPolicy(Uri uri, out Uri? replacement);

	bool IsSuppressedResultsPage(Uri uri);
}
