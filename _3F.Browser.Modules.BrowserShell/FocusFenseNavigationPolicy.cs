using System;
using _3F.Browser.Modules.FocusFense;

namespace _3F.Browser.Modules.BrowserShell;

internal static class FocusFenseNavigationPolicy
{
	public static NavigationPolicyDecision DecideNavigation(string? rawUrl, IFocusFensePolicy rules)
	{
		if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri result))
		{
			return new NavigationPolicyDecision(NavigationPolicyAction.Allow);
		}
		if (result.Scheme == "https" && result.Host == "3f.local" && result.AbsolutePath == "/appearance")
		{
			return new NavigationPolicyDecision(NavigationPolicyAction.OpenAppearance);
		}
		if (WebtoonUsageTracker.IsTemporaryAccessBlockTarget(result))
		{
			return new NavigationPolicyDecision(NavigationPolicyAction.Block, "webtoon access is temporarily blocked in 3F until shared synchronization is verified");
		}
		if (rules.TryApplySearchPolicy(result, out Uri replacement))
		{
			return new NavigationPolicyDecision(NavigationPolicyAction.Block, "search results hidden by FocusFense");
		}
		if ((object)replacement != null)
		{
			return new NavigationPolicyDecision(NavigationPolicyAction.Rewrite, null, replacement);
		}
		if (rules.IsSuppressedResultsPage(result))
		{
			return new NavigationPolicyDecision(NavigationPolicyAction.Block, "YouTube results/feed hidden by FocusFense");
		}
		string scheme = result.Scheme;
		bool flag = ((scheme == "http" || scheme == "https") ? true : false);
		if (!flag || !rules.IsBlocked(result))
		{
			return new NavigationPolicyDecision(NavigationPolicyAction.Allow);
		}
		return new NavigationPolicyDecision(NavigationPolicyAction.Block, result.IdnHost);
	}

	public static ResourcePolicyAction DecideResource(string? rawUrl, IFocusFensePolicy rules)
	{
		Uri result;
		bool flag = !Uri.TryCreate(rawUrl, UriKind.Absolute, out result);
		if (!flag)
		{
			bool flag2;
			switch (result.Scheme)
			{
			case "http":
			case "https":
			case "ws":
			case "wss":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = !flag2;
		}
		if (flag)
		{
			return ResourcePolicyAction.Continue;
		}
		if (WebtoonUsageTracker.IsTemporaryAccessBlockTarget(result) || rules.IsBlocked(result))
		{
			return ResourcePolicyAction.Cancel;
		}
		return ResourcePolicyAction.Continue;
	}
}
