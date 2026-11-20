using System;

namespace _3F.Browser.Modules.FocusFense;

internal sealed class WebtoonUsageTracker
{
	private long? _lastActiveSample;

	internal static bool IsTemporaryAccessBlockTarget(Uri uri)
	{
		bool flag;
		switch (uri.Scheme)
		{
		case "http":
		case "https":
		case "ws":
		case "wss":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag)
		{
			return false;
		}
		return IsSupported((uri.Scheme == Uri.UriSchemeHttps) ? uri : new UriBuilder(uri)
		{
			Scheme = Uri.UriSchemeHttps,
			Port = -1
		}.Uri);
	}

	internal static bool IsSupported(Uri uri)
	{
		if (uri.Scheme != Uri.UriSchemeHttps)
		{
			return false;
		}
		string text = uri.IdnHost.ToLowerInvariant();
		string absolutePath = uri.AbsolutePath;
		bool flag = ((text == "comic.naver.com" || text == "m.comic.naver.com") ? true : false);
		bool flag2 = flag || ((text == "series.naver.com" || text.EndsWith(".series.naver.com", StringComparison.Ordinal)) && absolutePath.StartsWith("/comic/", StringComparison.OrdinalIgnoreCase)) || text == "webtoon.kakao.com" || text == "bomtoon.com" || text.EndsWith(".bomtoon.com", StringComparison.Ordinal) || text == "toptoon.com" || text.EndsWith(".toptoon.com", StringComparison.Ordinal) || ((text == "lezhin.com" || text.EndsWith(".lezhin.com", StringComparison.Ordinal)) && (absolutePath.StartsWith("/ko/comic/", StringComparison.OrdinalIgnoreCase) || absolutePath.StartsWith("/ko/bookshome", StringComparison.OrdinalIgnoreCase))) || text == "toomics.kr";
		if (!flag2)
		{
			bool flag3 = ((text == "toomics.com" || text == "global.toomics.com") ? true : false);
			flag2 = flag3 && absolutePath.StartsWith("/kr/webtoon/", StringComparison.OrdinalIgnoreCase);
		}
		if (!flag2)
		{
			if (text == "ridibooks.com" || text.EndsWith(".ridibooks.com", StringComparison.Ordinal))
			{
				return absolutePath.StartsWith("/webtoon/", StringComparison.OrdinalIgnoreCase);
			}
			return false;
		}
		return true;
	}

	internal (long Start, long End)? Observe(bool active, long timestampMs)
	{
		if (!active)
		{
			_lastActiveSample = null;
			return null;
		}
		long? lastActiveSample = _lastActiveSample;
		if (!lastActiveSample.HasValue)
		{
			_lastActiveSample = timestampMs;
			return null;
		}
		long num = timestampMs - lastActiveSample.Value;
		if ((num <= 0 || num > 15000) ? true : false)
		{
			_lastActiveSample = null;
			return null;
		}
		_lastActiveSample = timestampMs;
		return (lastActiveSample.Value, timestampMs);
	}
}
