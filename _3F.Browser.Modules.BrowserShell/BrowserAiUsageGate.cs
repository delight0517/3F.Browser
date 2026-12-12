#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace _3F.Browser.Modules.BrowserShell;

/// <summary>
/// Keeps FocusFence AI-chat usage accounting separate from browser access.
/// ChatGPT and Gemini remain accessible regardless of quota or status freshness.
/// </summary>
internal static class BrowserAiUsageGate
{
	private const int ExpectedAccountingVersion = 3;
	private const int ExpectedDailyLimitMinutes = 90;
	private const int ExpectedBurstLimitMinutes = 90;
	private const int ExpectedWindowDurationMinutes = 120;
	private const long MaximumStatusAgeMs = 210_000;
	private const long NotificationCooldownMs = 10_000;
	private const string ExpectedPolicyId = "ai-unified-rolling-90-of-120-v2";
	private static long _lastNotificationAtMs;

	internal static bool IsQuotaControlledAiChatUrl(string? value)
	{
		if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) ||
			(uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
		{
			return false;
		}

		string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
		return HostMatches(host, "chatgpt.com") ||
			HostMatches(host, "chat.openai.com") ||
			HostMatches(host, "gemini.google.com");
	}

	internal static bool TryGetBlockReason(string? value, out string reason)
	{
		string statusPath = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"FocusFense",
			"ai_parity_status_v3.json");
		return TryGetBlockReason(value, statusPath, DateTimeOffset.UtcNow, out reason);
	}

	// ChatGPT and Gemini are access-exempt in 3F. FocusFence continues collecting
	// usage; stale or exhausted accounting must not turn into a browser block.
	internal static bool TryGetBlockReason(string? value, string statusPath, DateTimeOffset now, out string reason)
	{
		reason = string.Empty;
		// The user requested continued direct access even when FocusFence usage is
		// exhausted or its status is missing/stale. Telemetry remains in FocusFence.
		return false;
	}

	internal static bool ShouldNotify(string? value)
	{
		if (!IsQuotaControlledAiChatUrl(value))
		{
			return false;
		}

		long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		while (true)
		{
			long previous = Interlocked.Read(ref _lastNotificationAtMs);
			if (nowMs - previous < NotificationCooldownMs)
			{
				return false;
			}
			if (Interlocked.CompareExchange(ref _lastNotificationAtMs, nowMs, previous) == previous)
			{
				return true;
			}
		}
	}

	private static bool TryReadAiChatLimit(string statusPath, DateTimeOffset now, out JsonElement limit)
	{
		limit = default;
		try
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(statusPath));
			JsonElement root = document.RootElement;
			if (!root.TryGetProperty("accountingVersion", out JsonElement accountingVersion) ||
				accountingVersion.GetInt32() != ExpectedAccountingVersion ||
				!root.TryGetProperty("updatedAtMs", out JsonElement updatedAt) ||
				!root.TryGetProperty("aiChatLimit", out limit))
			{
				return false;
			}

			long ageMs = now.ToUnixTimeMilliseconds() - updatedAt.GetInt64();
			if (ageMs < 0 || ageMs > MaximumStatusAgeMs)
			{
				return false;
			}

			return limit.GetProperty("policyId").GetString() == ExpectedPolicyId &&
				limit.GetProperty("windowMode").GetString() == "sliding" &&
				limit.GetProperty("windowDurationMinutes").GetInt32() == ExpectedWindowDurationMinutes &&
				limit.GetProperty("burstLimitMinutes").GetInt32() == ExpectedBurstLimitMinutes &&
				limit.GetProperty("dailyLimitMinutes").GetInt32() == ExpectedDailyLimitMinutes &&
				limit.GetProperty("combinedDailySec").GetInt32() >= 0 &&
				limit.GetProperty("combinedWindowSec").GetInt32() >= 0 &&
				limit.GetProperty("overLimit").ValueKind is JsonValueKind.True or JsonValueKind.False;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
		{
			limit = default;
			return false;
		}
	}

	private static bool HostMatches(string host, string domain) =>
		host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
		host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
}