using System;
using System.Text.RegularExpressions;
using System.Web;

namespace _3F.Browser.Modules.FocusFense;

internal static class GoogleSerpPrepaintGuard
{
	internal const string InstallScript = "(() => {\r\n  let url;\r\n  try { url = new URL(location.href); } catch (_) { return; }\r\n  const host = url.hostname.toLowerCase().replace(/^www\\./, '').replace(/\\.$/, '');\r\n  const google = host === 'google.com' || /^google\\.(?:[a-z]{2}|co\\.[a-z]{2}|com\\.[a-z]{2})$/.test(host);\r\n  if (!google || url.pathname.toLowerCase() !== '/search' || !url.searchParams.has('q')) return;\r\n  if (window.__3fGoogleSerpPrepaintGuard) return;\r\n  const state = window.__3fGoogleSerpPrepaintGuard = { gated: false, released: false, blockedQuery: false, installedAt: performance.now(), releasedAt: 0, filterScanCount: 0, hiddenCount: 0 };\r\n  const style = document.createElement('style');\r\n  style.setAttribute('data-3f-google-serp-prepaint', '1');\r\n  style.textContent = '#main,#search,#rso,#islmp,#islrg{visibility:hidden!important}';\r\n  let observer = null;\r\n  const install = () => {\r\n    if (!document.documentElement) return false;\r\n    document.documentElement.appendChild(style);\r\n    document.documentElement.setAttribute('data-3f-google-serp-pending', '1');\r\n    state.gated = true;\r\n    if (observer) { observer.disconnect(); observer = null; }\r\n    return true;\r\n  };\r\n  if (!install()) {\r\n    observer = new MutationObserver(() => install());\r\n    observer.observe(document, { childList: true, subtree: true });\r\n  }\r\n  window.__3fGoogleSerpPrepaintRelease = (requireFilter) => {\r\n    if (!state.gated || state.released) return true;\r\n    const filter = window.__3fFocusFenseResultFilter;\r\n    if (requireFilter && (!filter || !['search','google-images'].includes(filter.page) || filter.scanCount < 1)) return false;\r\n    if (requireFilter && filter?.page === 'google-images' && filter.queryBlocked === true) {\r\n      state.blockedQuery = true;\r\n      state.filterScanCount = filter.scanCount;\r\n      state.hiddenCount = filter.hidden || 0;\r\n      return false;\r\n    }\r\n    state.blockedQuery = false;\r\n    state.filterScanCount = filter?.scanCount || 0;\r\n    state.hiddenCount = filter?.hidden || 0;\r\n    state.releasedAt = performance.now();\r\n    state.released = true;\r\n    if (observer) observer.disconnect();\r\n    style.remove();\r\n    document.documentElement?.removeAttribute('data-3f-google-serp-pending');\r\n    return true;\r\n  };\r\n  install();\r\n})();";

	internal const string ReadStateScript = "JSON.stringify(window.__3fGoogleSerpPrepaintGuard || null)";

	internal static string ReleaseScript(bool requireFilter)
	{
		return $"(() => {{ const gate=window.__3fGoogleSerpPrepaintGuard; const filter=window.__3fFocusFenseResultFilter; const canRelease=!gate || !gate.gated || gate.released || {(!requireFilter).ToString().ToLowerInvariant()} || (!!filter && ['search','google-images'].includes(filter.page) && filter.scanCount>0); if(!canRelease || !gate || !gate.gated || gate.released) return; if({requireFilter.ToString().ToLowerInvariant()} && filter?.page==='google-images' && filter.queryBlocked===true) {{ gate.blockedQuery=true; gate.filterScanCount=filter.scanCount; gate.hiddenCount=filter.hidden||0; return; }} gate.blockedQuery=false; gate.filterScanCount=filter ? filter.scanCount : 0; gate.hiddenCount=filter ? filter.hidden : 0; gate.releasedAt=performance.now(); gate.released=true; const style=document.querySelector('style[data-3f-google-serp-prepaint]'); if(style) style.remove(); if(document.documentElement) document.documentElement.removeAttribute('data-3f-google-serp-pending'); }})();";
	}

	internal static bool IsGoogleSearchResults(Uri uri)
	{
		string text = uri.IdnHost.TrimEnd('.');
		if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
		{
			string text2 = text;
			text = text2.Substring(4, text2.Length - 4);
		}
		bool flag = text.Equals("google.com", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(text, "^google\\.(?:[a-z]{2}|co\\.[a-z]{2}|com\\.[a-z]{2})$", RegexOptions.IgnoreCase);
		if (uri.Scheme == Uri.UriSchemeHttps && flag && uri.AbsolutePath.Equals("/search", StringComparison.OrdinalIgnoreCase))
		{
			string text2 = HttpUtility.ParseQueryString(uri.Query)["q"];
			if (text2 != null)
			{
				return text2.Length > 0;
			}
			return false;
		}
		return false;
	}
}
