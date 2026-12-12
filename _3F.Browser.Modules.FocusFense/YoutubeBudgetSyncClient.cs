using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace _3F.Browser.Modules.FocusFense;

internal sealed class YoutubeBudgetSyncClient : IDisposable
{
	private sealed record LeaseSpan(string GrantId, long StartMs, long EndMs);

	private sealed record BudgetPolicy(bool HourlyEnabled, double HourlyMinutes, bool DailyEnabled, double DailyMinutes, int OffsetMinutes, string[] StatisticsExemptTitleKeywords, bool HasStatisticsExemptTitleKeywords, bool RewardDelayGateActive);

	internal sealed record BudgetSnapshot(long TodayUsedMs, long HourUsedMs, double DailyLimitMinutes, double HourlyLimitMinutes, bool DailyEnabled, bool HourlyEnabled, bool Exceeded, string PolicySource, string SyncStatus, bool RewardDelayGateActive = false);

	private readonly object _gate = new object();

	private readonly string _outboxPath;

	private readonly string _statePath;

	private readonly HttpClient _http;

	private readonly bool _ownsClient;

	private List<(long Start, long End)> _pending = new List<(long, long)>();

	private List<(long Start, long End)> _shared = new List<(long, long)>();

	private readonly YoutubeDailyUsageFloor _dailyFloor = new YoutubeDailyUsageFloor();

	private readonly SemaphoreSlim _leaseGate = new SemaphoreSlim(1, 1);

	private string _deviceId = Guid.NewGuid().ToString("N");

	private string? _pendingLeaseRequestId;

	private string? _activeLeaseId;

	private long _activeLeaseEndMs;

	private long _leaseRetryAfterMs;

	private long _leaseSummaryServerNowMs;

	private long _leaseProtectedDailyMs;

	private long _leaseProtectedRollingMs;

	private int _leaseSummaryOffsetMinutes = 540;

	private List<LeaseSpan> _leaseHistory = new List<LeaseSpan>();

	private BudgetPolicy? _policy;

	private readonly HashSet<string> _suppressedStatisticsExemptTitleKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private DateTimeOffset _lastAttempt = DateTimeOffset.MinValue;

	private int _syncing;

	private readonly SemaphoreSlim _foregroundSiteIngestGate = new SemaphoreSlim(1, 1);

	private string? _lastForegroundSiteHost;

	private DateTimeOffset _lastForegroundSiteSampleAt = DateTimeOffset.MinValue;

	private string _lastSyncStatus = "not-synced";

	private string _policySource = "firefox-local-default";

	internal int PendingCount
	{
		get
		{
			lock (_gate)
			{
				return _pending.Count;
			}
		}
	}

	internal string LastSyncStatus
	{
		get
		{
			lock (_gate)
			{
				return _lastSyncStatus;
			}
		}
	}

	internal string PolicySource
	{
		get
		{
			lock (_gate)
			{
				return _policySource;
			}
		}
	}

	internal string[] StatisticsExemptTitleKeywords
	{
		get
		{
			lock (_gate)
			{
				return GetMergedKeywords(_policy?.StatisticsExemptTitleKeywords)
					.Where(keyword => !_suppressedStatisticsExemptTitleKeywords.Contains(NormalizeTitleKeyword(keyword)))
					.ToArray();
			}
		}
	}

	internal bool CanRemoveStatisticsExemptTitleKeyword(string keyword, string title)
	{
		string normalizedKeyword = NormalizeTitleKeyword(keyword);
		string normalizedTitle = NormalizeTitleKeyword(title);
		if (normalizedKeyword.Length < 2 || normalizedKeyword.Length > 120 || normalizedTitle.Length == 0)
		{
			return false;
		}
		lock (_gate)
		{
			return !_suppressedStatisticsExemptTitleKeywords.Contains(normalizedKeyword)
				&& GetMergedKeywords(_policy?.StatisticsExemptTitleKeywords)
					.Any(value => string.Equals(NormalizeTitleKeyword(value), normalizedKeyword, StringComparison.OrdinalIgnoreCase))
				&& TitleContainsKeyword(normalizedTitle, normalizedKeyword);
		}
	}

	internal bool RemoveStatisticsExemptTitleKeyword(string keyword, string title)
	{
		string normalizedKeyword = NormalizeTitleKeyword(keyword);
		string normalizedTitle = NormalizeTitleKeyword(title);
		if (normalizedKeyword.Length < 2 || normalizedKeyword.Length > 120 || normalizedTitle.Length == 0)
		{
			return false;
		}
		lock (_gate)
		{
			if (_suppressedStatisticsExemptTitleKeywords.Contains(normalizedKeyword)
				|| !GetMergedKeywords(_policy?.StatisticsExemptTitleKeywords)
					.Any(value => string.Equals(NormalizeTitleKeyword(value), normalizedKeyword, StringComparison.OrdinalIgnoreCase))
				|| !TitleContainsKeyword(normalizedTitle, normalizedKeyword))
			{
				return false;
			}
			_suppressedStatisticsExemptTitleKeywords.Add(normalizedKeyword);
			if (!PersistStateLocked())
			{
				_suppressedStatisticsExemptTitleKeywords.Remove(normalizedKeyword);
				return false;
			}
			_lastSyncStatus = "profile-title-keyword-removed";
			return true;
		}
	}

	internal YoutubeBudgetSyncClient(string dataRoot, HttpMessageHandler? handler = null)
	{
		string text = Path.Combine(dataRoot, "FocusFense");
		Directory.CreateDirectory(text);
		_outboxPath = Path.Combine(text, "youtube-budget-outbox-v1.json");
		_statePath = Path.Combine(text, "youtube-budget-state-v1.json");
		_policy = new BudgetPolicy(HourlyEnabled: true, 10.0, DailyEnabled: true, 180.0, (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes, Array.Empty<string>(), HasStatisticsExemptTitleKeywords: false, RewardDelayGateActive: true);
		LoadState();
		if (File.Exists(_outboxPath))
		{
			try
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(_outboxPath));
				if (jsonDocument.RootElement.TryGetProperty("intervals", out var value) && value.ValueKind == JsonValueKind.Array)
				{
					foreach (JsonElement item in value.EnumerateArray())
					{
						if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() == 2 && item[0].TryGetInt64(out var value2) && item[1].TryGetInt64(out var value3) && IsValid(value2, value3))
						{
							_pending.Add((value2, value3));
						}
					}
				}
				_pending = Merge(_pending);
			}
			catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? 1 : 0) != 0)
			{
			}
		}
		SocketsHttpHandler socketsHttpHandler = ((handler == null) ? new SocketsHttpHandler
		{
			UseProxy = false,
			ConnectTimeout = TimeSpan.FromSeconds(2.0)
		} : null);
		_http = new HttpClient(handler ?? socketsHttpHandler, disposeHandler: true)
		{
			Timeout = TimeSpan.FromSeconds(225.0)
		};
		_ownsClient = true;
	}

	internal async Task<bool> EnsurePlaybackLeaseAsync(int port, DateTimeOffset now, CancellationToken cancellationToken = default(CancellationToken))
	{
		if ((port < 17361 || port > 17372) ? true : false)
		{
			SetSyncStatus("lease-endpoint-unavailable");
			return false;
		}
		long nowMs = now.ToUnixTimeMilliseconds();
		lock (_gate)
		{
			if (_activeLeaseId != null && _activeLeaseEndMs > nowMs)
			{
				return true;
			}
			if (_leaseRetryAfterMs > nowMs)
			{
				return false;
			}
		}
		await _leaseGate.WaitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			lock (_gate)
			{
				if (_activeLeaseId != null && _activeLeaseEndMs > nowMs)
				{
					return true;
				}
				if (_leaseRetryAfterMs > nowMs)
				{
					return false;
				}
			}
			if (_pendingLeaseRequestId == null)
			{
				_pendingLeaseRequestId = Guid.NewGuid().ToString("N");
			}
			using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/youtube/budget/lease?browser=3f");
			request.Headers.TryAddWithoutValidation("X-3F-Client", "3f-budget-sync-v1");
			request.Content = JsonContent.Create(new
			{
				deviceId = _deviceId,
				requestId = _pendingLeaseRequestId,
				qualificationMs = 5000
			});
			using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeout.CancelAfter(TimeSpan.FromSeconds(5.0));
			using HttpResponseMessage response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			if (!response.IsSuccessStatusCode)
			{
				lock (_gate)
				{
					_leaseRetryAfterMs = nowMs + 5000;
				}
				SetSyncStatus($"lease-http-{response.StatusCode}");
				return false;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: false));
			JsonElement rootElement = jsonDocument.RootElement;
			if (!rootElement.TryGetProperty("ok", out var value) || value.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("schemaVersion", out var value2) || !value2.TryGetInt32(out var value3) || value3 != 3 || !rootElement.TryGetProperty("billingMode", out var value4) || value4.GetString() != "minimum_5s_qualified_30s_account_lease_v1" || !rootElement.TryGetProperty("qualificationMs", out var value5) || !value5.TryGetInt32(out var value6) || value6 != 5000 || !rootElement.TryGetProperty("quantumMs", out var value7) || !value7.TryGetInt64(out var value8) || value8 != 30000 || !rootElement.TryGetProperty("allowed", out var value9) || value9.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("grantId", out var value10) || value10.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value10.GetString()) || !rootElement.TryGetProperty("startMs", out var value11) || !value11.TryGetInt64(out var value12) || !rootElement.TryGetProperty("endMs", out var value13) || !value13.TryGetInt64(out var value14) || value14 != value12 + 30000 || value14 <= nowMs || !TryLeaseUsageSummary(rootElement, out var serverNowMs, out var protectedDailyMs, out var protectedRollingMs, out var offsetMinutes))
			{
				lock (_gate)
				{
					_leaseRetryAfterMs = nowMs + 5000;
				}
				SetSyncStatus("lease-invalid-response");
				return false;
			}
			lock (_gate)
			{
				_activeLeaseId = value10.GetString();
				_activeLeaseEndMs = value14;
				_pendingLeaseRequestId = null;
				_leaseRetryAfterMs = 0L;
				_leaseSummaryServerNowMs = serverNowMs;
				_leaseProtectedDailyMs = protectedDailyMs;
				_leaseProtectedRollingMs = protectedRollingMs;
				_leaseSummaryOffsetMinutes = offsetMinutes;
				string grantId = value10.GetString();
				if (_leaseHistory.All((LeaseSpan x) => x.GrantId != grantId))
				{
					_leaseHistory.Add(new LeaseSpan(grantId, value12, value14));
				}
				_leaseHistory.RemoveAll((LeaseSpan x) => x.EndMs < nowMs - 93600000);
				PersistStateLocked();
				_lastSyncStatus = "account-lease-active";
			}
			return true;
		}
		catch (Exception ex) when (((ex is HttpRequestException || ex is TaskCanceledException || ex is JsonException || ex is InvalidOperationException || ex is IOException) ? 1 : 0) != 0)
		{
			lock (_gate)
			{
				_leaseRetryAfterMs = nowMs + 5000;
			}
			SetSyncStatus((ex is TaskCanceledException) ? "lease-timeout" : "lease-unavailable");
			return false;
		}
		finally
		{
			_leaseGate.Release();
		}
	}

	internal void EndLocalPlaybackLease()
	{
		lock (_gate)
		{
			_activeLeaseId = null;
			_activeLeaseEndMs = 0L;
		}
	}

	internal BudgetSnapshot GetSnapshot(DateTimeOffset now)
	{
		lock (_gate)
		{
			BudgetPolicy policy = _policy;
			List<(long Start, long End)> shared = _shared;
			List<(long, long)> pending = _pending;
			int num = shared.Count + pending.Count;
			List<(long, long)> list = new List<(long, long)>(num);
			CollectionsMarshal.SetCount(list, num);
			Span<(long, long)> span = CollectionsMarshal.AsSpan(list);
			int num2 = 0;
			Span<(long, long)> span2 = CollectionsMarshal.AsSpan(shared);
			span2.CopyTo(span.Slice(num2, span2.Length));
			num2 += span2.Length;
			Span<(long, long)> span3 = CollectionsMarshal.AsSpan(pending);
			span3.CopyTo(span.Slice(num2, span3.Length));
			num2 += span3.Length;
			List<(long, long)> list2 = Merge(list);
			long unix = now.ToUnixTimeMilliseconds();
			DateTimeOffset dateTimeOffset = now.ToOffset(TimeSpan.FromMinutes(policy.OffsetMinutes));
			long midnight = new DateTimeOffset(dateTimeOffset.Year, dateTimeOffset.Month, dateTimeOffset.Day, 0, 0, 0, TimeSpan.FromMinutes(policy.OffsetMinutes)).ToUnixTimeMilliseconds();
			long val = list2.Sum<(long, long)>(((long Start, long End) x) => Math.Max(0L, Math.Min(unix, x.End) - Math.Max(midnight, x.Start)));
			val = Math.Max(val, _dailyFloor.UsedMs(list2, midnight, unix));
			val = Math.Max(val, LeaseDailyFloor(now));
			long val2 = list2.Sum<(long, long)>(((long Start, long End) x) => Math.Max(0L, Math.Min(unix, x.End) - Math.Max(unix - 3600000, x.Start)));
			val2 = Math.Max(val2, LeaseRollingFloor(now));
			bool exceeded = policy.RewardDelayGateActive || (policy.DailyEnabled && (double)val >= policy.DailyMinutes * 60000.0) || (policy.HourlyEnabled && (double)val2 >= policy.HourlyMinutes * 60000.0);
			return new BudgetSnapshot(val, val2, policy.DailyMinutes, policy.HourlyMinutes, policy.DailyEnabled, policy.HourlyEnabled, exceeded, _policySource, _lastSyncStatus, policy.RewardDelayGateActive);
		}
	}

	internal long TodayUsageMs(DateTimeOffset now)
	{
		lock (_gate)
		{
			BudgetPolicy policy = _policy;
			DateTimeOffset dateTimeOffset = now.ToOffset(TimeSpan.FromMinutes(policy.OffsetMinutes));
			long start = new DateTimeOffset(dateTimeOffset.Year, dateTimeOffset.Month, dateTimeOffset.Day, 0, 0, 0, TimeSpan.FromMinutes(policy.OffsetMinutes)).ToUnixTimeMilliseconds();
			long end = now.ToUnixTimeMilliseconds();
			List<(long Start, long End)> shared = _shared;
			List<(long, long)> pending = _pending;
			int num = shared.Count + pending.Count;
			List<(long, long)> list = new List<(long, long)>(num);
			CollectionsMarshal.SetCount(list, num);
			Span<(long, long)> span = CollectionsMarshal.AsSpan(list);
			int num2 = 0;
			Span<(long, long)> span2 = CollectionsMarshal.AsSpan(shared);
			span2.CopyTo(span.Slice(num2, span2.Length));
			num2 += span2.Length;
			Span<(long, long)> span3 = CollectionsMarshal.AsSpan(pending);
			span3.CopyTo(span.Slice(num2, span3.Length));
			num2 += span3.Length;
			List<(long, long)> list2 = Merge(list);
			return Math.Max(Math.Max(list2.Sum<(long, long)>(((long Start, long End) x) => Math.Max(0L, Math.Min(end, x.End) - Math.Max(start, x.Start))), _dailyFloor.UsedMs(list2, start, end)), LeaseDailyFloor(now));
		}
	}

	private void SetSyncStatus(string value)
	{
		lock (_gate)
		{
			_lastSyncStatus = value;
		}
	}

	internal bool IsBudgetExceeded(DateTimeOffset now)
	{
		lock (_gate)
		{
			BudgetPolicy policy = _policy;
			List<(long Start, long End)> shared = _shared;
			List<(long, long)> pending = _pending;
			int num = shared.Count + pending.Count;
			List<(long, long)> list = new List<(long, long)>(num);
			CollectionsMarshal.SetCount(list, num);
			Span<(long, long)> span = CollectionsMarshal.AsSpan(list);
			int num2 = 0;
			Span<(long, long)> span2 = CollectionsMarshal.AsSpan(shared);
			span2.CopyTo(span.Slice(num2, span2.Length));
			num2 += span2.Length;
			Span<(long, long)> span3 = CollectionsMarshal.AsSpan(pending);
			span3.CopyTo(span.Slice(num2, span3.Length));
			num2 += span3.Length;
			List<(long, long)> list2 = Merge(list);
			long unix = now.ToUnixTimeMilliseconds();
			long val = list2.Sum<(long, long)>(((long Start, long End) x) => Math.Max(0L, Math.Min(unix, x.End) - Math.Max(unix - 3600000, x.Start)));
			val = Math.Max(val, LeaseRollingFloor(now));
			DateTimeOffset dateTimeOffset = now.ToOffset(TimeSpan.FromMinutes(policy.OffsetMinutes));
			long localMidnight = new DateTimeOffset(dateTimeOffset.Year, dateTimeOffset.Month, dateTimeOffset.Day, 0, 0, 0, TimeSpan.FromMinutes(policy.OffsetMinutes)).ToUnixTimeMilliseconds();
			long val2 = list2.Sum<(long, long)>(((long Start, long End) x) => Math.Max(0L, Math.Min(unix, x.End) - Math.Max(localMidnight, x.Start)));
			val2 = Math.Max(val2, _dailyFloor.UsedMs(list2, localMidnight, unix));
			val2 = Math.Max(val2, LeaseDailyFloor(now));
			return policy.RewardDelayGateActive || (policy.HourlyEnabled && (double)val >= policy.HourlyMinutes * 60000.0) || (policy.DailyEnabled && (double)val2 >= policy.DailyMinutes * 60000.0);
		}
	}

	internal void AddVerifiedInterval(long startMs, long endMs)
	{
		if (!IsValid(startMs, endMs) || endMs - startMs > 60000)
		{
			return;
		}
		lock (_gate)
		{
			_pending.Add((startMs, endMs));
			_pending = Merge(_pending);
			PersistLocked();
		}
	}

	internal async Task<bool> TrySyncAsync(int port, DateTimeOffset now, CancellationToken cancellationToken = default(CancellationToken), bool force = false)
	{
		if ((port < 17361 || port > 17372) ? true : false)
		{
			SetSyncStatus("endpoint-unavailable");
			return false;
		}
		if (Interlocked.Exchange(ref _syncing, 1) != 0)
		{
			return false;
		}
		try
		{
			List<(long Start, long End)> snapshot;
			lock (_gate)
			{
				if (!force && now - _lastAttempt < TimeSpan.FromSeconds(5.0))
				{
					return false;
				}
				_lastAttempt = now;
				List<(long, long)> pending = _pending;
				List<(long, long)> list = new List<(long, long)>(pending.Count);
				list.AddRange(pending);
				snapshot = list;
			}
			bool flag = snapshot.Count > 0;
			if (flag)
			{
				flag = !(await ReportLeaseIntervalsAsync(port, snapshot, now, cancellationToken).ConfigureAwait(continueOnCapturedContext: false));
			}
			if (flag)
			{
				return false;
			}
			if (snapshot.Count == 0)
			{
				using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/youtube/budget/sync?browser=3f"))
				{
					request.Headers.TryAddWithoutValidation("X-3F-Client", "3f-budget-sync-v1");
					using HttpResponseMessage readResponse = await _http.SendAsync(request, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
					if (!readResponse.IsSuccessStatusCode)
					{
						SetSyncStatus($"http-{readResponse.StatusCode}");
						return false;
					}
					using JsonDocument jsonDocument = JsonDocument.Parse(await readResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false));
					JsonElement rootElement = jsonDocument.RootElement;
					if (!rootElement.TryGetProperty("ok", out var value) || value.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("shared", out var value2) || value2.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("readOnly", out var value3) || value3.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("intervals", out var value4) || value4.ValueKind != JsonValueKind.Array)
					{
						SetSyncStatus("invalid-read-only-response");
						return false;
					}
					BudgetPolicy budgetPolicy = ParsePolicy(rootElement);
					List<(long, long)> list2 = new List<(long, long)>();
					foreach (JsonElement item in value4.EnumerateArray())
					{
						if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() == 2 && item[0].TryGetInt64(out var value5) && item[1].TryGetInt64(out var value6) && IsValid(value5, value6))
						{
							list2.Add((value5, value6));
						}
					}
					list2 = Merge(list2);
					lock (_gate)
					{
						List<(long, long)> pending = _shared;
						List<(long, long)> list3 = list2;
						List<(long, long)> list4 = new List<(long, long)>(pending.Count + list3.Count);
						list4.AddRange(pending);
						list4.AddRange(list3);
						list2 = Merge(list4);
						BudgetPolicy policy = budgetPolicy ?? _policy;
						if (!ApplyDailyFloorLocked(rootElement, policy, list2, DateTimeOffset.UtcNow))
						{
							_lastSyncStatus = "invalid-daily-usage-receipt";
							return false;
						}
						_shared = list2;
						if ((object)budgetPolicy != null)
						{
							_policy = PreserveMissingTitleKeywordsLocked(budgetPolicy);
							_policySource = "focusfense-shared-policy";
						}
						else
						{
							_policy = new BudgetPolicy(HourlyEnabled: true, 10.0, DailyEnabled: true, 180.0, (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes, _policy.StatisticsExemptTitleKeywords, _policy.HasStatisticsExemptTitleKeywords, RewardDelayGateActive: true);
							_policySource = "firefox-local-default";
						}
						_lastSyncStatus = (((object)budgetPolicy == null) ? "shared-usage-readback-policy-default" : "policy-readback");
						PersistStateLocked();
					}
					return true;
				}
			}
			var value7 = new
			{
				intervals = snapshot.Select(((long Start, long End) x) => new long[2] { x.Start, x.End }).ToArray()
			};
			using HttpResponseMessage response = await _http.PostAsJsonAsync($"http://127.0.0.1:{port}/youtube/budget/sync?browser=3f", value7, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			if (!response.IsSuccessStatusCode)
			{
				SetSyncStatus($"http-{response.StatusCode}");
				return false;
			}
			using JsonDocument jsonDocument2 = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false));
			JsonElement rootElement2 = jsonDocument2.RootElement;
			ApplyIndependentDailyReceipt(rootElement2, DateTimeOffset.UtcNow);
			if (!rootElement2.TryGetProperty("ok", out var value8) || value8.ValueKind != JsonValueKind.True || !rootElement2.TryGetProperty("shared", out var value9) || value9.ValueKind != JsonValueKind.True || !rootElement2.TryGetProperty("intervals", out var value10) || value10.ValueKind != JsonValueKind.Array)
			{
				SetSyncStatus("invalid-response");
				return false;
			}
			if (snapshot.Count > 0 && (!rootElement2.TryGetProperty("accountProofRecorded", out var value11) || value11.ValueKind != JsonValueKind.True))
			{
				SetSyncStatus("account-proof-unconfirmed");
				return false;
			}
			BudgetPolicy budgetPolicy2 = ParsePolicy(rootElement2);
			List<(long Start, long End)> merged = new List<(long, long)>();
			foreach (JsonElement item2 in value10.EnumerateArray())
			{
				if (item2.ValueKind == JsonValueKind.Array && item2.GetArrayLength() == 2 && item2[0].TryGetInt64(out var value12) && item2[1].TryGetInt64(out var value13) && IsValid(value12, value13))
				{
					merged.Add((value12, value13));
				}
			}
			merged = Merge(merged);
			List<(long, long)> list5 = snapshot.Where(((long Start, long End) item) => IsCovered(item, merged)).ToList();
			bool flag2 = list5.Count == snapshot.Count;
			lock (_gate)
			{
				List<(long, long)> list3 = _shared;
				List<(long, long)> pending = merged;
				List<(long, long)> list6 = new List<(long, long)>(list3.Count + pending.Count);
				list6.AddRange(list3);
				list6.AddRange(pending);
				merged = Merge(list6);
				if (!ApplyDailyFloorLocked(rootElement2, budgetPolicy2 ?? _policy, merged, DateTimeOffset.UtcNow))
				{
					_lastSyncStatus = "invalid-daily-usage-receipt";
					return false;
				}
				_shared = merged;
				if ((object)budgetPolicy2 != null)
				{
					_policy = PreserveMissingTitleKeywordsLocked(budgetPolicy2);
					_policySource = "focusfense-shared-policy";
				}
				_pending = Subtract(_pending, list5);
				PersistLocked();
				_lastSyncStatus = (((object)budgetPolicy2 != null) ? ((snapshot.Count == 0) ? "policy-readback" : (flag2 ? "intervals-acknowledged" : "shared-usage-readback-partial")) : ((snapshot.Count == 0) ? "shared-usage-readback-policy-default" : (flag2 ? "intervals-acknowledged-policy-default" : "shared-usage-readback-partial-policy-default")));
				PersistStateLocked();
			}
			return snapshot.Count == 0 || flag2;
		}
		catch (TaskCanceledException)
		{
			SetSyncStatus("timeout");
			return false;
		}
		catch (HttpRequestException)
		{
			SetSyncStatus("connection-error");
			return false;
		}
		catch (Exception ex3) when (((ex3 is IOException || ex3 is JsonException || ex3 is InvalidOperationException) ? 1 : 0) != 0)
		{
			SetSyncStatus("invalid-response");
			return false;
		}
		finally
		{
			Volatile.Write(ref _syncing, 0);
		}
	}

	private static BudgetPolicy? ParsePolicy(JsonElement root)
	{
		if (!root.TryGetProperty("budgetPolicy", out var value2) || value2.ValueKind != JsonValueKind.Object || !value2.TryGetProperty("schemaVersion", out var value3) || value3.ValueKind != JsonValueKind.Number || !value3.TryGetInt32(out var value4) || value4 != 1 || !value2.TryGetProperty("resetMode", out var value5) || value5.ValueKind != JsonValueKind.String || value5.GetString() != "calendar_day" || !value2.TryGetProperty("dailyConfig", out var value6) || !value2.TryGetProperty("hourlyConfig", out var value7))
		{
			return null;
		}
		int value8 = (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes;
		if (value2.TryGetProperty("timezoneOffsetMinutes", out var value9))
		{
			bool flag = value9.ValueKind != JsonValueKind.Number || !value9.TryGetInt32(out value8);
			if (!flag)
			{
				bool flag2 = ((value8 < -840 || value8 > 840) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				return null;
			}
		}
		if (!ReadConfig(value6, "daily", 1440, out var enabled, out var minutes) || !ReadConfig(value7, "hourly", 60, out var enabled2, out var minutes2))
		{
			return null;
		}
		bool rewardDelayGateActive = !root.TryGetProperty("rewardDelayGateActive", out var rewardGateElement) || rewardGateElement.ValueKind != JsonValueKind.False;
		string[] statisticsExemptTitleKeywords = Array.Empty<string>();
		bool hasStatisticsExemptTitleKeywords = false;
		if (value2.TryGetProperty("titleKeywords", out var value10) || root.TryGetProperty("titleKeywords", out value10))
		{
			if (value10.ValueKind == JsonValueKind.Array && value10.GetArrayLength() <= 100)
			{
				hasStatisticsExemptTitleKeywords = true;
				statisticsExemptTitleKeywords = (from value in value10.EnumerateArray()
					where value.ValueKind == JsonValueKind.String
					select value.GetString()?.Normalize(NormalizationForm.FormKC).Trim() ?? "").Where(delegate(string value)
				{
					int length = value.Length;
					return length >= 2 && length <= 120;
				}).Distinct<string>(StringComparer.OrdinalIgnoreCase).Take(100)
					.ToArray();
			}
		}
		statisticsExemptTitleKeywords = GetMergedKeywords(statisticsExemptTitleKeywords);
		hasStatisticsExemptTitleKeywords = statisticsExemptTitleKeywords.Length > 0;
		return new BudgetPolicy(enabled2, minutes2, enabled, minutes, value8, statisticsExemptTitleKeywords, hasStatisticsExemptTitleKeywords, rewardDelayGateActive);
	}

	private bool ApplyDailyFloorLocked(JsonElement root, BudgetPolicy policy, List<(long Start, long End)> received, DateTimeOffset now)
	{
		DateTimeOffset dateTimeOffset = now.ToOffset(TimeSpan.FromMinutes(policy.OffsetMinutes));
		long dayStartMs = new DateTimeOffset(dateTimeOffset.Year, dateTimeOffset.Month, dateTimeOffset.Day, 0, 0, 0, dateTimeOffset.Offset).ToUnixTimeMilliseconds();
		YoutubeDailyUsageFloor dailyFloor = _dailyFloor;
		List<(long, long)> pending = _pending;
		int num = received.Count + pending.Count;
		List<(long, long)> list = new List<(long, long)>(num);
		CollectionsMarshal.SetCount(list, num);
		Span<(long, long)> span = CollectionsMarshal.AsSpan(list);
		int num2 = 0;
		Span<(long, long)> span2 = CollectionsMarshal.AsSpan(received);
		span2.CopyTo(span.Slice(num2, span2.Length));
		num2 += span2.Length;
		Span<(long, long)> span3 = CollectionsMarshal.AsSpan(pending);
		span3.CopyTo(span.Slice(num2, span3.Length));
		num2 += span3.Length;
		return dailyFloor.Observe(root, Merge(list), dayStartMs, now.ToUnixTimeMilliseconds());
	}

	private void ApplyIndependentDailyReceipt(JsonElement root, DateTimeOffset now)
	{
		if (!root.TryGetProperty("ok", out var value) || value.ValueKind != JsonValueKind.True || !root.TryGetProperty("dailyUsageFloor", out var value2) || value2.ValueKind != JsonValueKind.Object)
		{
			return;
		}
		BudgetPolicy budgetPolicy = ParsePolicy(root);
		if ((object)budgetPolicy == null)
		{
			return;
		}
		lock (_gate)
		{
			if (ApplyDailyFloorLocked(root, budgetPolicy, _shared, now))
			{
				_policy = PreserveMissingTitleKeywordsLocked(budgetPolicy);
				_policySource = "focusfense-shared-policy";
				PersistStateLocked();
			}
		}
	}

	private async Task<bool> ReportLeaseIntervalsAsync(int port, List<(long Start, long End)> actual, DateTimeOffset observedAt, CancellationToken cancellationToken)
	{
		LeaseSpan[] array;
		lock (_gate)
		{
			array = _leaseHistory.ToArray();
		}
		if (array.Length == 0)
		{
			return true;
		}
		long nowMs = observedAt.ToUnixTimeMilliseconds();
		LeaseSpan[] array2 = array;
		foreach (LeaseSpan lease in array2)
		{
			if (nowMs - lease.EndMs > 86400000)
			{
				continue;
			}
			List<(long Start, long End)> ranges = (from x in actual
				select (Start: Math.Max(x.Start, lease.StartMs), End: Math.Min(Math.Min(x.End, lease.EndMs), nowMs)) into x
				where x.End > x.Start
				select x).ToList();
			for (int offset = 0; offset < ranges.Count; offset += 20)
			{
				List<(long, long)> source = ranges.Skip(offset).Take(20).ToList();
				string s = lease.GrantId + "|" + string.Join(',', source.Select<(long, long), string>(((long Start, long End) x) => $"{x.Start}:{x.End}"));
				string reportId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
				using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/youtube/budget/lease/report?browser=3f");
				request.Headers.TryAddWithoutValidation("X-3F-Client", "3f-budget-sync-v1");
				request.Content = JsonContent.Create(new
				{
					deviceId = _deviceId,
					grantId = lease.GrantId,
					reportId = reportId,
					intervals = source.Select<(long, long), long[]>(((long Start, long End) x) => new long[2] { x.Start, x.End }).ToArray()
				});
				using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
				timeout.CancelAfter(TimeSpan.FromSeconds(5.0));
				using HttpResponseMessage response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
				if (!response.IsSuccessStatusCode)
				{
					SetSyncStatus($"lease-report-http-{response.StatusCode}");
					return false;
				}
				using JsonDocument jsonDocument = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: false));
				JsonElement rootElement = jsonDocument.RootElement;
				if (!rootElement.TryGetProperty("ok", out var value) || value.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("schemaVersion", out var value2) || !value2.TryGetInt32(out var value3) || value3 != 3 || !rootElement.TryGetProperty("billingMode", out var value4) || value4.GetString() != "minimum_5s_qualified_30s_account_lease_v1" || !rootElement.TryGetProperty("qualificationMs", out var value5) || !value5.TryGetInt32(out var value6) || value6 != 5000 || !rootElement.TryGetProperty("quantumMs", out var value7) || !value7.TryGetInt64(out var value8) || value8 != 30000 || !TryLeaseUsageSummary(rootElement, out var serverNowMs, out var protectedDailyMs, out var protectedRollingMs, out var offsetMinutes))
				{
					SetSyncStatus("lease-report-invalid-response");
					return false;
				}
				lock (_gate)
				{
					_leaseSummaryServerNowMs = serverNowMs;
					_leaseProtectedDailyMs = protectedDailyMs;
					_leaseProtectedRollingMs = protectedRollingMs;
					_leaseSummaryOffsetMinutes = offsetMinutes;
					PersistStateLocked();
				}
			}
		}
		return true;
	}

	private static bool ReadConfig(JsonElement config, string period, int maximum, out bool enabled, out double minutes)
	{
		enabled = false;
		minutes = 0.0;
		JsonElement value;
		JsonElement value2 = default(JsonElement);
		bool flag = config.ValueKind != JsonValueKind.Object || !config.TryGetProperty("period", out value) || value.ValueKind != JsonValueKind.String || value.GetString() != period || !config.TryGetProperty("enabled", out value2);
		if (!flag)
		{
			JsonValueKind valueKind = value2.ValueKind;
			bool flag2 = valueKind - 5 <= JsonValueKind.Object;
			flag = !flag2;
		}
		if (flag || !config.TryGetProperty("minutes", out var value3) || !value3.TryGetDouble(out minutes) || !double.IsFinite(minutes) || minutes <= 0.0 || minutes > (double)maximum)
		{
			return false;
		}
		enabled = value2.GetBoolean();
		return true;
	}

	private void PersistLocked()
	{
		string text = _outboxPath + ".tmp";
		try
		{
			File.WriteAllText(text, JsonSerializer.Serialize(new
			{
				schemaVersion = 1,
				intervals = _pending.Select(((long Start, long End) x) => new long[2] { x.Start, x.End })
			}));
			File.Move(text, _outboxPath, overwrite: true);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
			try
			{
				if (File.Exists(text))
				{
					File.Delete(text);
				}
			}
			catch
			{
			}
		}
	}

	private void LoadState()
	{
		if (!File.Exists(_statePath))
		{
			return;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(_statePath));
			JsonElement rootElement = jsonDocument.RootElement;
			if (!rootElement.TryGetProperty("schemaVersion", out var value2) || !value2.TryGetInt32(out var value3) || value3 != 1)
			{
				return;
			}
			if (rootElement.TryGetProperty("suppressedStatisticsExemptTitleKeywords", out JsonElement suppressedKeywords)
				&& suppressedKeywords.ValueKind == JsonValueKind.Array && suppressedKeywords.GetArrayLength() <= 1000)
			{
				foreach (JsonElement item in suppressedKeywords.EnumerateArray())
				{
					if (item.ValueKind != JsonValueKind.String) continue;
					string normalized = NormalizeTitleKeyword(item.GetString());
					if (normalized.Length >= 2 && normalized.Length <= 120)
						_suppressedStatisticsExemptTitleKeywords.Add(normalized);
				}
			}
			if (rootElement.TryGetProperty("deviceId", out var value4) && value4.ValueKind == JsonValueKind.String && Guid.TryParseExact(value4.GetString(), "N", out var _))
			{
				_deviceId = value4.GetString();
			}
			if (rootElement.TryGetProperty("leaseHistory", out var value5) && value5.ValueKind == JsonValueKind.Array && value5.GetArrayLength() <= 3000)
			{
				foreach (JsonElement item in value5.EnumerateArray())
				{
					if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("grantId", out var value6) && value6.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value6.GetString()) && value6.GetString().Length <= 96 && item.TryGetProperty("startMs", out var value7) && value7.TryGetInt64(out var value8) && item.TryGetProperty("endMs", out var value9) && value9.TryGetInt64(out var value10) && value8 > 0 && value10 == value8 + 30000 && value10 >= DateTimeOffset.UtcNow.AddHours(-26.0).ToUnixTimeMilliseconds())
					{
						_leaseHistory.Add(new LeaseSpan(value6.GetString(), value8, value10));
					}
				}
			}
			long value12 = default(long);
			long value14 = default(long);
			long value16 = default(long);
			int value18 = default(int);
			bool flag = rootElement.TryGetProperty("leaseSummaryServerNowMs", out var value11) && value11.TryGetInt64(out value12) && value12 > 0 && rootElement.TryGetProperty("leaseProtectedDailyMs", out var value13) && value13.TryGetInt64(out value14) && value14 >= 0 && rootElement.TryGetProperty("leaseProtectedRollingMs", out var value15) && value15.TryGetInt64(out value16) && value16 >= 0 && rootElement.TryGetProperty("leaseSummaryOffsetMinutes", out var value17) && value17.TryGetInt32(out value18);
			bool flag2;
			if (flag)
			{
				flag2 = ((value18 == 0 || value18 == 540) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				_leaseSummaryServerNowMs = value12;
				_leaseProtectedDailyMs = value14;
				_leaseProtectedRollingMs = value16;
				_leaseSummaryOffsetMinutes = value18;
			}
			if (rootElement.TryGetProperty("intervals", out var value19) && value19.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement item2 in value19.EnumerateArray())
				{
					if (item2.ValueKind == JsonValueKind.Array && item2.GetArrayLength() == 2 && item2[0].TryGetInt64(out var value20) && item2[1].TryGetInt64(out var value21) && IsValid(value20, value21))
					{
						_shared.Add((value20, value21));
					}
				}
			}
			_shared = Merge(_shared);
			if (rootElement.TryGetProperty("dailyUsageFloor", out var value22))
			{
				_dailyFloor.Restore(value22);
			}
			JsonElement value24 = default(JsonElement);
			flag = rootElement.TryGetProperty("policy", out var value23) && value23.ValueKind == JsonValueKind.Object && value23.TryGetProperty("hourlyEnabled", out value24);
			if (flag)
			{
				JsonValueKind valueKind = value24.ValueKind;
				bool flag3 = valueKind - 5 <= JsonValueKind.Object;
				flag = flag3;
			}
			JsonElement value25 = default(JsonElement);
			flag2 = flag && value23.TryGetProperty("dailyEnabled", out value25);
			if (flag2)
			{
				JsonValueKind valueKind = value25.ValueKind;
				bool flag3 = valueKind - 5 <= JsonValueKind.Object;
				flag2 = flag3;
			}
			if (flag2 && value23.TryGetProperty("hourlyMinutes", out var value26) && value26.TryGetDouble(out var value27) && double.IsFinite(value27) && value27 > 0.0 && value27 <= 60.0 && value23.TryGetProperty("dailyMinutes", out var value28) && value28.TryGetDouble(out var value29) && double.IsFinite(value29) && value29 > 0.0 && value29 <= 1440.0 && value23.TryGetProperty("offsetMinutes", out var value30) && value30.TryGetInt32(out var value31) && value31 >= -840 && value31 <= 840)
			{
				JsonElement value32;
				bool flag4 = value23.TryGetProperty("statisticsExemptTitleKeywords", out value32) && value32.ValueKind == JsonValueKind.Array;
				string[] statisticsExemptTitleKeywords = (flag4 ? (from value in value32.EnumerateArray()
					where value.ValueKind == JsonValueKind.String
					select value.GetString()?.Normalize(NormalizationForm.FormKC).Trim() ?? "").Where(delegate(string value)
				{
					int length = value.Length;
					return length >= 2 && length <= 120;
				}).Distinct<string>(StringComparer.OrdinalIgnoreCase).Take(100)
					.ToArray() : Array.Empty<string>());
				statisticsExemptTitleKeywords = GetMergedKeywords(statisticsExemptTitleKeywords);
				_policy = new BudgetPolicy(value24.GetBoolean(), value27, value25.GetBoolean(), value29, value31, statisticsExemptTitleKeywords, flag4 || statisticsExemptTitleKeywords.Length > 0, RewardDelayGateActive: true);
				_policySource = ((rootElement.TryGetProperty("policySource", out var value33) && value33.ValueKind == JsonValueKind.String && value33.GetString() == "focusfense-shared-policy") ? "focusfense-shared-policy" : "firefox-local-default");
			}
			_lastSyncStatus = "cached-readback";
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidOperationException) ? 1 : 0) != 0)
		{
		}
	}

	private bool PersistStateLocked()
	{
		string text = _statePath + ".tmp";
		try
		{
			BudgetPolicy policy = _policy;
			File.WriteAllText(text, JsonSerializer.Serialize(new
			{
				schemaVersion = 1,
				deviceId = _deviceId,
				leaseSummaryServerNowMs = _leaseSummaryServerNowMs,
				leaseProtectedDailyMs = _leaseProtectedDailyMs,
				leaseProtectedRollingMs = _leaseProtectedRollingMs,
				leaseSummaryOffsetMinutes = _leaseSummaryOffsetMinutes,
				leaseHistory = _leaseHistory.Select((LeaseSpan x) => new
				{
					grantId = x.GrantId,
					startMs = x.StartMs,
					endMs = x.EndMs
				}),
				policySource = _policySource,
				suppressedStatisticsExemptTitleKeywords = _suppressedStatisticsExemptTitleKeywords.OrderBy(keyword => keyword, StringComparer.OrdinalIgnoreCase).ToArray(),
				dailyUsageFloor = _dailyFloor.Capture(),
				policy = new
				{
					hourlyEnabled = policy.HourlyEnabled,
					hourlyMinutes = policy.HourlyMinutes,
					dailyEnabled = policy.DailyEnabled,
					dailyMinutes = policy.DailyMinutes,
					offsetMinutes = policy.OffsetMinutes,
					statisticsExemptTitleKeywords = policy.StatisticsExemptTitleKeywords
				},
				intervals = _shared.Select(((long Start, long End) x) => new long[2] { x.Start, x.End })
			}));
			File.Move(text, _statePath, overwrite: true);
			return true;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
			try
			{
				if (File.Exists(text))
				{
					File.Delete(text);
				}
			}
			catch
			{
			}
			return false;
		}
	}

	private static string NormalizeTitleKeyword(string? value) =>
		YoutubeTitleKeywordMatcher.Normalize(value);

	private static bool TitleContainsKeyword(string title, string keyword) =>
		YoutubeTitleKeywordMatcher.Matches(title, keyword);

	private static string[] GetMergedKeywords(IEnumerable<string>? existing)
	{
		HashSet<string> set = new HashSet<string>(existing ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
		set.Add("모델링");
		set.Add("3d");
		set.Add("3d max");
		set.Add("3d 맥스");
		set.Add("3ds max");
		set.Add("3d맥스");
		set.Add("blender");
		set.Add("블랜더");
		set.Add("블렌더");
		try
		{
			string pendingPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FocusFense", "pending_youtube_exemptions.json");
			if (File.Exists(pendingPath))
			{
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(pendingPath));
				if (doc.RootElement.ValueKind == JsonValueKind.Array)
				{
					foreach (JsonElement item in doc.RootElement.EnumerateArray())
					{
						if (item.TryGetProperty("status", out var st) && st.GetString() == "applied" && item.TryGetProperty("keyword", out var kw))
						{
							string? val = kw.GetString()?.Trim();
							if (!string.IsNullOrEmpty(val) && val.Length >= 2)
							{
								set.Add(val);
							}
						}
					}
				}
			}
		}
		catch
		{
		}
		return set.ToArray();
	}

	private BudgetPolicy PreserveMissingTitleKeywordsLocked(BudgetPolicy incoming)
	{
		string[] merged = GetMergedKeywords(incoming.StatisticsExemptTitleKeywords.Union(_policy?.StatisticsExemptTitleKeywords ?? Array.Empty<string>()));
		return incoming with
		{
			StatisticsExemptTitleKeywords = merged,
			HasStatisticsExemptTitleKeywords = merged.Length > 0
		};
	}

	private static bool IsValid(long start, long end)
	{
		if (start > 0 && end > start && (double)(end - start) <= TimeSpan.FromHours(26.0).TotalMilliseconds)
		{
			return end <= DateTimeOffset.UtcNow.AddMinutes(2.0).ToUnixTimeMilliseconds();
		}
		return false;
	}

	private long LeaseDailyFloor(DateTimeOffset now)
	{
		if (_leaseSummaryServerNowMs <= 0)
		{
			return 0L;
		}
		TimeSpan offset = TimeSpan.FromMinutes(_leaseSummaryOffsetMinutes);
		DateTimeOffset dateTimeOffset = DateTimeOffset.FromUnixTimeMilliseconds(_leaseSummaryServerNowMs).ToOffset(offset);
		DateTimeOffset dateTimeOffset2 = now.ToOffset(offset);
		long num = new DateTimeOffset(dateTimeOffset.Year, dateTimeOffset.Month, dateTimeOffset.Day, 0, 0, 0, offset).ToUnixTimeMilliseconds();
		long num2 = new DateTimeOffset(dateTimeOffset2.Year, dateTimeOffset2.Month, dateTimeOffset2.Day, 0, 0, 0, offset).ToUnixTimeMilliseconds();
		if (num != num2)
		{
			return 0L;
		}
		return _leaseProtectedDailyMs;
	}

	private long LeaseRollingFloor(DateTimeOffset now)
	{
		long num = now.ToUnixTimeMilliseconds() - _leaseSummaryServerNowMs;
		if (num < 0 || num > 300000)
		{
			return 0L;
		}
		return _leaseProtectedRollingMs;
	}

	private static bool TryLeaseUsageSummary(JsonElement root, out long serverNowMs, out long protectedDailyMs, out long protectedRollingMs, out int offsetMinutes)
	{
		serverNowMs = (protectedDailyMs = (protectedRollingMs = 0L));
		offsetMinutes = -1;
		if (!root.TryGetProperty("policy", out var value) || value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("timeZone", out var value2) || value2.ValueKind != JsonValueKind.String)
		{
			return false;
		}
		string @string = value2.GetString();
		int num = ((!(@string == "UTC")) ? ((!(@string == "Asia/Seoul")) ? (-1) : 540) : 0);
		offsetMinutes = num;
		if (offsetMinutes >= 0 && root.TryGetProperty("serverNowMs", out var value3) && value3.TryGetInt64(out serverNowMs) && serverNowMs > 0 && root.TryGetProperty("protectedDailyMs", out var value4) && value4.TryGetInt64(out protectedDailyMs) && protectedDailyMs >= 0 && root.TryGetProperty("protectedRollingMs", out var value5) && value5.TryGetInt64(out protectedRollingMs) && protectedRollingMs >= 0 && root.TryGetProperty("actualDailyMs", out var value6) && value6.TryGetInt64(out var value7) && value7 >= 0 && value7 <= protectedDailyMs && root.TryGetProperty("actualRollingMs", out var value8) && value8.TryGetInt64(out var value9) && value9 >= 0)
		{
			return value9 <= protectedRollingMs;
		}
		return false;
	}

	private static bool IsCovered((long Start, long End) item, List<(long Start, long End)> intervals)
	{
		return intervals.Any(((long Start, long End) x) => x.Start <= item.Start && x.End >= item.End);
	}

	private static List<(long Start, long End)> Subtract(List<(long Start, long End)> source, List<(long Start, long End)> acknowledged)
	{
		List<(long, long)> list = new List<(long, long)>();
		foreach (var item in source)
		{
			List<(long, long)> list2 = new List<(long, long)> { item };
			foreach (var item2 in acknowledged)
			{
				List<(long, long)> list3 = new List<(long, long)>();
				foreach (var item3 in list2)
				{
					if (item2.End <= item3.Item1 || item2.Start >= item3.Item2)
					{
						list3.Add(item3);
						continue;
					}
					if (item2.Start > item3.Item1)
					{
						list3.Add((item3.Item1, item2.Start));
					}
					if (item2.End < item3.Item2)
					{
						list3.Add((item2.End, item3.Item2));
					}
				}
				list2 = list3;
			}
			list.AddRange(list2);
		}
		return Merge(list);
	}

	private static List<(long Start, long End)> Merge(List<(long Start, long End)> intervals)
	{
		List<(long, long)> list = new List<(long, long)>();
		foreach (var item in from x in intervals
			where IsValid(x.Start, x.End)
			orderby x.Start
			select x)
		{
			if (list.Count != 0)
			{
				if (item.Start <= list[list.Count - 1].Item2)
				{
					list[list.Count - 1] = (list[list.Count - 1].Item1, Math.Max(list[list.Count - 1].Item2, item.End));
					continue;
				}
			}
			list.Add(item);
		}
		long cutoff = DateTimeOffset.UtcNow.AddHours(-26.0).ToUnixTimeMilliseconds();
		return list.Where<(long, long)>(((long Start, long End) x) => x.End >= cutoff).ToList();
	}

	internal async Task RecordForegroundSiteSampleAsync(string? pageUrl, bool isForeground, int port, DateTimeOffset observedAt, CancellationToken cancellationToken = default(CancellationToken))
	{
		if (!isForeground || port < 17361 || port > 17372 || !Uri.TryCreate(pageUrl, UriKind.Absolute, out Uri uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
		{
			lock (_gate)
			{
				_lastForegroundSiteHost = null;
				_lastForegroundSiteSampleAt = DateTimeOffset.MinValue;
			}
			return;
		}
		string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
		if (host.Length == 0 || uri.IsLoopback || host == "localhost" || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
			host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
			host == "youtube-nocookie.com" || host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase) ||
			host == "youtu.be")
		{
			lock (_gate)
			{
				_lastForegroundSiteHost = null;
				_lastForegroundSiteSampleAt = DateTimeOffset.MinValue;
			}
			return;
		}
		if (!await _foregroundSiteIngestGate.WaitAsync(0, cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
		{
			return;
		}
		try
		{
			int seconds = 0;
			lock (_gate)
			{
				if (string.Equals(_lastForegroundSiteHost, host, StringComparison.OrdinalIgnoreCase) && _lastForegroundSiteSampleAt != DateTimeOffset.MinValue)
				{
					double elapsed = (observedAt - _lastForegroundSiteSampleAt).TotalSeconds;
					if (elapsed >= 1.0 && elapsed <= 45.0)
					{
						seconds = Math.Max(1, (int)Math.Floor(elapsed));
					}
				}
				_lastForegroundSiteHost = host;
				_lastForegroundSiteSampleAt = observedAt;
			}
			if (seconds <= 0)
			{
				return;
			}
			using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeout.CancelAfter(TimeSpan.FromSeconds(4.0));
			using HttpResponseMessage response = await _http.PostAsJsonAsync($"http://127.0.0.1:{port}/ingest", new
			{
				host,
				seconds,
				phase = "foreground",
				browser = "3f"
			}, timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
		{
			// A brief FocusFense listener restart should not interrupt browser use.
		}
		finally
		{
			_foregroundSiteIngestGate.Release();
		}
	}

	public void Dispose()
	{
		if (_ownsClient)
		{
			_http.Dispose();
		}
	}
}



