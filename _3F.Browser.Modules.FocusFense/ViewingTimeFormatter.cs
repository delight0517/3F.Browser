using System;

namespace _3F.Browser.Modules.FocusFense;

internal static class ViewingTimeFormatter
{
	internal static string FormatUsage(long milliseconds)
	{
		long num = Math.Max(0L, milliseconds) / 1000;
		long num2 = num / 60;
		if (num2 != 0L)
		{
			long num3 = num2 / 60;
			if (num3 <= 0)
			{
				return $"{num2}분";
			}
			return $"{num3}시간 {num2 % 60}분";
		}
		return $"{num}초";
	}

	internal static string FormatLimit(long milliseconds)
	{
		long num = Math.Max(0L, milliseconds) / 60000;
		return $"{num / 60}시간 {num % 60}분";
	}
}
