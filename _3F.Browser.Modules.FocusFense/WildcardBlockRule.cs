using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace _3F.Browser.Modules.FocusFense;

internal sealed record WildcardBlockRule(string Pattern, bool MatchTitle, bool MatchUrl, string RawKeyword)
{
	private const string PrefixBoth = "wc:both:";
	private const string PrefixTitle = "wc:title:";
	private const string PrefixUrl = "wc:url:";

	private static readonly ConcurrentDictionary<string, Regex> GlobRegexCache = new ConcurrentDictionary<string, Regex>(StringComparer.Ordinal);

	internal string ScopeLabel => (MatchTitle, MatchUrl) switch
	{
		(true, true) => "Title + URL",
		(true, false) => "Title 숨김",
		(false, true) => "URL 차단",
		_ => ""
	};

	internal string ToKeywordValue() => ToKeywordValue(Pattern, MatchTitle, MatchUrl);

	internal static bool TryCreate(string? rawInput, bool matchTitle, bool matchUrl, out WildcardBlockRule? rule, out string? error)
	{
		rule = null;
		error = null;
		if (!matchTitle && !matchUrl)
		{
			error = "옵션을 1개 이상 선택해 주세요.";
			return false;
		}
		if (string.IsNullOrWhiteSpace(rawInput))
		{
			error = "차단할 URL 일부 또는 키워드를 입력해 주세요.";
			return false;
		}
		string normalized = rawInput.Normalize(NormalizationForm.FormKC).Trim();
		if (normalized.Any(char.IsControl))
		{
			error = "유효하지 않은 제어 문자가 포함되어 있습니다.";
			return false;
		}
		normalized = NormalizePattern(normalized);
		int literalLength = normalized.Replace("*", string.Empty, StringComparison.Ordinal).Length;
		if (normalized.Length < 2 || literalLength < 2 || normalized.Length > 190)
		{
			error = "2자 이상 190자 이하의 URL 일부 또는 키워드를 입력해 주세요.";
			return false;
		}
		string rawKeyword = ToKeywordValue(normalized, matchTitle, matchUrl);
		rule = new WildcardBlockRule(normalized, matchTitle, matchUrl, rawKeyword);
		return true;
	}

	internal static bool TryCreateMany(string? rawInput, bool matchTitle, bool matchUrl, out IReadOnlyList<WildcardBlockRule> rules, out string? error)
	{
		rules = Array.Empty<WildcardBlockRule>();
		error = null;
		if (!matchTitle && !matchUrl)
		{
			error = "옵션을 1개 이상 선택해 주세요.";
			return false;
		}
		if (string.IsNullOrWhiteSpace(rawInput))
		{
			error = "차단할 URL 일부 또는 키워드를 입력해 주세요.";
			return false;
		}
		string[] tokens = rawInput.Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (tokens.Length == 0)
		{
			error = "차단할 URL 일부 또는 키워드를 입력해 주세요.";
			return false;
		}
		List<WildcardBlockRule> list = new List<WildcardBlockRule>();
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string token in tokens)
		{
			if (string.IsNullOrWhiteSpace(token))
			{
				continue;
			}
			if (!TryCreate(token, matchTitle, matchUrl, out WildcardBlockRule? parsed, out string? itemError) || parsed == null)
			{
				error = $"{token}: {itemError}";
				return false;
			}
			if (seen.Add(parsed.RawKeyword))
			{
				list.Add(parsed);
			}
		}
		if (list.Count == 0)
		{
			error = "차단할 URL 일부 또는 키워드를 입력해 주세요.";
			return false;
		}
		rules = list;
		return true;
	}

	internal static bool IsWildcardKeyword(string? keyword)
	{
		if (string.IsNullOrWhiteSpace(keyword))
		{
			return false;
		}
		string trimmed = keyword.Trim();
		return trimmed.StartsWith(PrefixBoth, StringComparison.OrdinalIgnoreCase)
			|| trimmed.StartsWith(PrefixTitle, StringComparison.OrdinalIgnoreCase)
			|| trimmed.StartsWith(PrefixUrl, StringComparison.OrdinalIgnoreCase);
	}

	internal static bool TryParseKeyword(string? keyword, out WildcardBlockRule? rule)
	{
		rule = null;
		if (string.IsNullOrWhiteSpace(keyword))
		{
			return false;
		}
		string trimmed = keyword.Trim();
		bool matchTitle;
		bool matchUrl;
		string suffix;
		if (trimmed.StartsWith(PrefixBoth, StringComparison.OrdinalIgnoreCase))
		{
			matchTitle = true;
			matchUrl = true;
			suffix = trimmed.Substring(PrefixBoth.Length);
		}
		else if (trimmed.StartsWith(PrefixTitle, StringComparison.OrdinalIgnoreCase))
		{
			matchTitle = true;
			matchUrl = false;
			suffix = trimmed.Substring(PrefixTitle.Length);
		}
		else if (trimmed.StartsWith(PrefixUrl, StringComparison.OrdinalIgnoreCase))
		{
			matchTitle = false;
			matchUrl = true;
			suffix = trimmed.Substring(PrefixUrl.Length);
		}
		else
		{
			return false;
		}
		string normalized = NormalizePattern(suffix.Normalize(NormalizationForm.FormKC));
		if (normalized.Any(char.IsControl))
		{
			return false;
		}
		int literalLength = normalized.Replace("*", string.Empty, StringComparison.Ordinal).Length;
		if (normalized.Length < 2 || literalLength < 2 || normalized.Length > 200)
		{
			return false;
		}
		rule = new WildcardBlockRule(normalized, matchTitle, matchUrl, ToKeywordValue(normalized, matchTitle, matchUrl));
		return true;
	}

	internal bool MatchesText(string? value)
	{
		if (string.IsNullOrWhiteSpace(value) || Pattern.Length < 2)
		{
			return false;
		}
		string normalized = value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
		if (Pattern.Contains('*', StringComparison.Ordinal))
		{
			return GetOrCompileGlobRegex(Pattern).IsMatch(normalized);
		}
		return normalized.Contains(Pattern, StringComparison.OrdinalIgnoreCase);
	}

	internal bool MatchesTitle(string? title) => MatchTitle && MatchesText(title);

	internal bool MatchesUrl(string? rawUrl)
	{
		if (!MatchUrl || string.IsNullOrWhiteSpace(rawUrl))
		{
			return false;
		}
		if (MatchesText(rawUrl))
		{
			return true;
		}
		try
		{
			string unescaped = Uri.UnescapeDataString(rawUrl);
			if (!string.Equals(unescaped, rawUrl, StringComparison.Ordinal) && MatchesText(unescaped))
			{
				return true;
			}
		}
		catch (UriFormatException)
		{
		}
		catch (ArgumentException)
		{
		}
		return false;
	}

	internal bool MatchesUrl(Uri? uri) => uri != null && MatchesUrl(uri.AbsoluteUri);

	internal static string SuggestPatternFromUrl(string? currentUrl)
	{
		if (string.IsNullOrWhiteSpace(currentUrl)
			|| !Uri.TryCreate(currentUrl, UriKind.Absolute, out Uri? uri)
			|| (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
		{
			return string.Empty;
		}
		string host = uri.IdnHost.Trim().TrimEnd('.').ToLowerInvariant();
		if (host.Length == 0 || IPAddress.TryParse(host, out IPAddress? _))
		{
			return string.Empty;
		}
		if (host.StartsWith("www.", StringComparison.Ordinal))
		{
			host = host.Substring(4);
		}
		else if (host.StartsWith("m.", StringComparison.Ordinal))
		{
			host = host.Substring(2);
		}
		string[] labels = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
		if (labels.Length == 0)
		{
			return string.Empty;
		}
		string candidate;
		if (labels.Length == 1)
		{
			candidate = labels[0];
		}
		else if (labels.Length >= 3 && labels[labels.Length - 1].Length == 2 && IsSecondLevelPublicSuffix(labels[labels.Length - 2]))
		{
			candidate = labels[labels.Length - 3];
		}
		else
		{
			candidate = labels[labels.Length - 2];
		}
		return candidate.Length >= 2 ? candidate : string.Empty;
	}

	private static bool IsSecondLevelPublicSuffix(string label)
	{
		return label is "co" or "com" or "or" or "org" or "ne" or "net" or "go" or "gov" or "ac" or "edu" or "re" or "pe" or "me";
	}

	private static string NormalizePattern(string value)
	{
		string normalized = value.Trim().Trim('*').Trim().ToLowerInvariant();
		if (normalized.StartsWith("https://", StringComparison.Ordinal))
		{
			normalized = normalized.Substring(8);
		}
		else if (normalized.StartsWith("http://", StringComparison.Ordinal))
		{
			normalized = normalized.Substring(7);
		}
		while (normalized.Contains("**", StringComparison.Ordinal))
		{
			normalized = normalized.Replace("**", "*", StringComparison.Ordinal);
		}
		return normalized;
	}

	private static string ToKeywordValue(string pattern, bool matchTitle, bool matchUrl)
	{
		string prefix = (matchTitle, matchUrl) switch
		{
			(true, true) => PrefixBoth,
			(true, false) => PrefixTitle,
			_ => PrefixUrl
		};
		return prefix + pattern;
	}

	private static Regex GetOrCompileGlobRegex(string pattern)
	{
		return GlobRegexCache.GetOrAdd(pattern, static key =>
		{
			string escaped = Regex.Escape(key).Replace("\\*", ".*", StringComparison.Ordinal);
			return new Regex(escaped, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
		});
	}
}
