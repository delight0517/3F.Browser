using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace _3F.Browser.Modules.FocusFense;

internal sealed class YoutubeDailyUsageFloor
{
	internal sealed record State(string AccountId, long DayStartMs, long DayEndMs, long AsOfMs, long UsedMs, long Revision);

	private State? _state;

	internal State? Capture()
	{
		return _state;
	}

	internal void Restore(JsonElement value)
	{
		try
		{
			State state = value.Deserialize<State>();
			if ((object)state != null && Valid(state))
			{
				_state = state;
			}
		}
		catch (JsonException)
		{
		}
	}

	internal long UsedMs(IEnumerable<(long Start, long End)> intervals, long dayStartMs, long nowMs)
	{
		State state = _state;
		if ((object)state == null || state.DayStartMs != dayStartMs || nowMs < dayStartMs || nowMs >= state.DayEndMs)
		{
			return 0L;
		}
		return Math.Min(86400000L, state.UsedMs + Count(intervals, state.AsOfMs, nowMs));
	}

	internal bool Observe(JsonElement root, IEnumerable<(long Start, long End)> intervals, long dayStartMs, long nowMs)
	{
		if (!root.TryGetProperty("dailyUsageFloor", out var value) || value.ValueKind == JsonValueKind.Null)
		{
			return true;
		}
		long number;
		string text;
		string text2;
		string text3 = default(string);
		long number2 = default(long);
		long number3 = default(long);
		long number4 = default(long);
		long number5 = default(long);
		long number6 = default(long);
		bool flag = value.ValueKind != JsonValueKind.Object || !Number(value, "schemaVersion", out number) || number != 1 || !Text(value, "source", out text) || text != "youtubeUsage.daily_writers" || !Text(value, "aggregation", out text2) || text2 != "largest_writer_lower_bound" || !Text(value, "accountId", out text3) || !Number(value, "dayStartMs", out number2) || !Number(value, "dayEndMs", out number3) || !Number(value, "asOfMs", out number4) || !Number(value, "usedSeconds", out number5) || !Number(value, "revision", out number6);
		if (!flag)
		{
			bool flag2 = ((number5 < 0 || number5 > 86400) ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			return false;
		}
		State state = new State(text3.ToLowerInvariant(), number2, number3, number4, number5 * 1000, number6);
		if (!Valid(state) || number2 != dayStartMs || nowMs < number2 || nowMs >= number3 || number4 > nowMs + 60000)
		{
			return false;
		}
		long num = Math.Min(number4, nowMs);
		State state2 = _state;
		bool flag3 = (object)state2 != null && state2.AccountId == state.AccountId && state2.DayStartMs == number2;
		if (flag3 && (number4 < state2.AsOfMs || number6 < state2.Revision))
		{
			return true;
		}
		long num2 = Count(intervals, number2, num);
		if (flag3)
		{
			num2 = Math.Max(num2, UsedMs(intervals, number2, num));
		}
		_state = state with
		{
			AsOfMs = num,
			UsedMs = Math.Max(state.UsedMs, num2)
		};
		return true;
	}

	private static bool Valid(State state)
	{
		if (!string.IsNullOrEmpty(state.AccountId) && state.AccountId.Length == 64 && state.AccountId.All(char.IsAsciiHexDigit) && state.DayStartMs >= 0 && state.DayEndMs - state.DayStartMs == 86400000 && state.DayEndMs <= 253402300799999L && state.AsOfMs >= state.DayStartMs && state.AsOfMs < state.DayEndMs)
		{
			long usedMs = state.UsedMs;
			if (usedMs >= 0 && usedMs <= 86400000)
			{
				return state.Revision >= 0;
			}
		}
		return false;
	}

	private static bool Number(JsonElement value, string key, out long number)
	{
		number = 0L;
		if (value.TryGetProperty(key, out var value2) && value2.ValueKind == JsonValueKind.Number)
		{
			return value2.TryGetInt64(out number);
		}
		return false;
	}

	private static bool Text(JsonElement value, string key, out string text)
	{
		text = "";
		if (!value.TryGetProperty(key, out var value2) || value2.ValueKind != JsonValueKind.String)
		{
			return false;
		}
		text = value2.GetString() ?? "";
		return true;
	}

	private static long Count(IEnumerable<(long Start, long End)> intervals, long start, long end)
	{
		long num = 0L;
		long val = start;
		foreach (var item in intervals.OrderBy(((long Start, long End) x) => x.Start))
		{
			long num2 = Math.Max(val, Math.Max(start, item.Start));
			long num3 = Math.Min(end, item.End);
			if (num3 > num2)
			{
				num += num3 - num2;
				val = num3;
			}
		}
		return num;
	}
}
