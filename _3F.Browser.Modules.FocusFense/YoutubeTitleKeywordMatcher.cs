using System;
using System.Globalization;
using System.Text;

namespace _3F.Browser.Modules.FocusFense;

internal static class YoutubeTitleKeywordMatcher
{
	internal const string JavaScriptSource = """
(() => {
  if (window.__3fYoutubeTitleKeywordMatcher?.version === 1) return;
  const normalize = value => String(value ?? '').normalize('NFKC')
    .replace(/\p{White_Space}+/gu, ' ')
    .trim()
    .toLowerCase()
    .normalize('NFKC');
  const isWordCharacter = value => !!value && /[\p{L}\p{M}\p{N}\p{Pc}\p{Cf}]/u.test(value);
  const matches = (rawTitle, rawKeyword) => {
    const title = normalize(rawTitle);
    const keyword = normalize(rawKeyword);
    if (!title || !keyword) return false;
    let offset = 0;
    while ((offset = title.indexOf(keyword, offset)) >= 0) {
      const end = offset + keyword.length;
      const before = offset > 0
        ? String.fromCodePoint(title.codePointAt(offset - (title.charCodeAt(offset - 1) >= 0xDC00 && title.charCodeAt(offset - 1) <= 0xDFFF ? 2 : 1)))
        : '';
      const after = end < title.length ? String.fromCodePoint(title.codePointAt(end)) : '';
      if (!isWordCharacter(before) && !isWordCharacter(after)) return true;
      offset += Math.max(1, keyword.length);
    }
    return false;
  };
  window.__3fYoutubeTitleKeywordMatcher = Object.freeze({
    version: 1,
    normalize,
    matches,
    any: (title, keywords) => Array.isArray(keywords) && keywords.some(keyword => matches(title, keyword))
  });
})();
""";

	internal static string Normalize(string? value)
	{
		string normalized = (value ?? string.Empty).Normalize(NormalizationForm.FormKC)
			.ToLowerInvariant().Normalize(NormalizationForm.FormKC);
		StringBuilder result = new StringBuilder(normalized.Length);
		bool pendingSpace = false;
		foreach (Rune rune in normalized.EnumerateRunes())
		{
			if (Rune.IsWhiteSpace(rune))
			{
				pendingSpace = result.Length > 0;
				continue;
			}
			if (pendingSpace)
			{
				result.Append(' ');
				pendingSpace = false;
			}
			result.Append(rune.ToString());
		}
		return result.ToString();
	}

	internal static bool Matches(string? rawTitle, string? rawKeyword)
	{
		string title = Normalize(rawTitle);
		string keyword = Normalize(rawKeyword);
		if (title.Length == 0 || keyword.Length == 0) return false;
		int offset = 0;
		while ((offset = title.IndexOf(keyword, offset, StringComparison.Ordinal)) >= 0)
		{
			int end = offset + keyword.Length;
			bool leftBoundary = offset == 0 || !IsWordRune(PreviousRune(title, offset));
			bool rightBoundary = end == title.Length || !IsWordRune(NextRune(title, end));
			if (leftBoundary && rightBoundary) return true;
			offset += Math.Max(1, keyword.Length);
		}
		return false;
	}

	private static Rune PreviousRune(string value, int index)
	{
		ReadOnlySpan<char> span = value.AsSpan(0, index);
		Rune.DecodeLastFromUtf16(span, out Rune rune, out _);
		return rune;
	}

	private static Rune NextRune(string value, int index)
	{
		Rune.DecodeFromUtf16(value.AsSpan(index), out Rune rune, out _);
		return rune;
	}

	private static bool IsWordRune(Rune rune)
	{
		UnicodeCategory category = Rune.GetUnicodeCategory(rune);
		return category is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
			or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
			or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
			or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber
			or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.Format;
	}
}
