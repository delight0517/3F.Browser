using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace _3F.Browser.Modules.FocusFense;

internal sealed class WebtoonBudgetSyncClient : IDisposable
{
	private readonly object _gate = new object();

	private readonly string _outboxPath;

	private readonly HttpClient _http;

	private List<(long Start, long End)> _pending = new List<(long, long)>();

	private List<(long Start, long End)> _shared = new List<(long, long)>();

	private DateTimeOffset _lastAttempt = DateTimeOffset.MinValue;

	private int _syncing;

	private string _lastSyncStatus = "not-synced";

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

	internal WebtoonBudgetSyncClient(string dataRoot, HttpMessageHandler? handler = null)
	{
		string text = Path.Combine(dataRoot, "FocusFense");
		Directory.CreateDirectory(text);
		_outboxPath = Path.Combine(text, "webtoon-budget-outbox-v1.json");
		LoadPending();
		_http = new HttpClient(handler ?? new SocketsHttpHandler
		{
			UseProxy = false,
			ConnectTimeout = TimeSpan.FromSeconds(2.0)
		})
		{
			Timeout = TimeSpan.FromSeconds(45.0)
		};
	}

	internal long TodayUsageMs(DateTimeOffset now)
	{
		lock (_gate)
		{
			DateTimeOffset dateTimeOffset = now.ToLocalTime();
			long midnight = new DateTimeOffset(dateTimeOffset.Year, dateTimeOffset.Month, dateTimeOffset.Day, 0, 0, 0, dateTimeOffset.Offset).ToUnixTimeMilliseconds();
			long end = now.ToUnixTimeMilliseconds();
			List<(long Start, long End)> shared = _shared;
			List<(long, long)> pending = _pending;
			int num = 0;
			(long, long)[] array = new(long, long)[shared.Count + pending.Count];
			Span<(long, long)> span = CollectionsMarshal.AsSpan(shared);
			span.CopyTo(new Span<(long, long)>(array).Slice(num, span.Length));
			num += span.Length;
			Span<(long, long)> span2 = CollectionsMarshal.AsSpan(pending);
			span2.CopyTo(new Span<(long, long)>(array).Slice(num, span2.Length));
			num += span2.Length;
			return Merge(new _003C_003Ez__ReadOnlyArray<(long, long)>(array)).Sum(((long Start, long End) x) => Math.Max(0L, Math.Min(end, x.End) - Math.Max(midnight, x.Start)));
		}
	}

	internal void AddVerifiedInterval(long startMs, long endMs)
	{
		if (endMs <= startMs || endMs - startMs > 15000)
		{
			return;
		}
		lock (_gate)
		{
			List<(long, long)> pending = _pending;
			int num = 0;
			(long, long)[] array = new(long, long)[1 + pending.Count];
			Span<(long, long)> span = CollectionsMarshal.AsSpan(pending);
			span.CopyTo(new Span<(long, long)>(array).Slice(num, span.Length));
			num += span.Length;
			array[num] = (startMs, endMs);
			num++;
			_pending = Merge(new _003C_003Ez__ReadOnlyArray<(long, long)>(array));
			PersistLocked();
		}
	}

	internal async Task<bool> TrySyncAsync(int port, DateTimeOffset now, CancellationToken token = default(CancellationToken))
	{
		if ((port < 17361 || port > 17372) ? true : false)
		{
			SetStatus("endpoint-unavailable");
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
				if (now - _lastAttempt < TimeSpan.FromSeconds(15.0))
				{
					return false;
				}
				_lastAttempt = now;
				List<(long, long)> pending = _pending;
				List<(long, long)> list = new List<(long, long)>(pending.Count);
				list.AddRange(pending);
				snapshot = list;
			}
			using HttpRequestMessage request = ((snapshot.Count == 0) ? new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/webtoon/budget/sync?browser=3f") : new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/webtoon/budget/sync?browser=3f"));
			if (snapshot.Count == 0)
			{
				request.Headers.TryAddWithoutValidation("X-3F-Client", "3f-budget-sync-v1");
			}
			else
			{
				request.Content = JsonContent.Create(new
				{
					intervals = snapshot.Select(((long Start, long End) x) => new long[2] { x.Start, x.End }).ToArray()
				});
			}
			using HttpResponseMessage response = await _http.SendAsync(request, token).ConfigureAwait(continueOnCapturedContext: false);
			if (!response.IsSuccessStatusCode)
			{
				SetStatus($"http-{(int)response.StatusCode}");
				return false;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(continueOnCapturedContext: false));
			JsonElement rootElement = jsonDocument.RootElement;
			if (!rootElement.TryGetProperty("ok", out var value) || value.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("shared", out var value2) || value2.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("intervals", out var value3) || value3.ValueKind != JsonValueKind.Array)
			{
				SetStatus("invalid-response");
				return false;
			}
			if (snapshot.Count == 0 && (!rootElement.TryGetProperty("readOnly", out var value4) || value4.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("accountProofRecorded", out var value5) || value5.ValueKind != JsonValueKind.False))
			{
				SetStatus("invalid-read-only-response");
				return false;
			}
			if (snapshot.Count > 0 && (!rootElement.TryGetProperty("accountProofRecorded", out var value6) || value6.ValueKind != JsonValueKind.True))
			{
				SetStatus("account-proof-unconfirmed");
				return false;
			}
			List<(long Start, long End)> merged = new List<(long, long)>();
			foreach (JsonElement item in value3.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() == 2 && item[0].TryGetInt64(out var value7) && item[1].TryGetInt64(out var value8) && value8 > value7)
				{
					merged.Add((value7, value8));
				}
			}
			merged = Merge(merged);
			if (!snapshot.All(((long Start, long End) x) => merged.Any(((long Start, long End) y) => y.Start <= x.Start && y.End >= x.End)))
			{
				SetStatus("interval-readback-unconfirmed");
				return false;
			}
			if (snapshot.Count == 0)
			{
				lock (_gate)
				{
					_shared = merged;
					_lastSyncStatus = "account-readback";
				}
				return true;
			}
			if (!snapshot.All(((long Start, long End) x) => merged.Any(((long Start, long End) y) => y.Start <= x.Start && y.End >= x.End)))
			{
				SetStatus("interval-readback-unconfirmed");
				return false;
			}
			lock (_gate)
			{
				_shared = merged;
				_pending = _pending.Where(((long Start, long End) x) => !snapshot.Any(((long Start, long End) y) => y.Start <= x.Start && y.End >= x.End)).ToList();
				PersistLocked();
				_lastSyncStatus = "intervals-acknowledged";
			}
			return true;
		}
		catch (TaskCanceledException)
		{
			SetStatus("timeout");
			return false;
		}
		catch (HttpRequestException)
		{
			SetStatus("connection-error");
			return false;
		}
		catch (Exception ex3) when (((ex3 is IOException || ex3 is JsonException || ex3 is InvalidOperationException) ? 1 : 0) != 0)
		{
			SetStatus("invalid-response");
			return false;
		}
		finally
		{
			Volatile.Write(ref _syncing, 0);
		}
	}

	private void SetStatus(string value)
	{
		lock (_gate)
		{
			_lastSyncStatus = value;
		}
	}

	private void LoadPending()
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(_outboxPath));
			if (!jsonDocument.RootElement.TryGetProperty("intervals", out var value) || value.ValueKind != JsonValueKind.Array)
			{
				return;
			}
			foreach (JsonElement item in value.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() == 2 && item[0].TryGetInt64(out var value2) && item[1].TryGetInt64(out var value3) && value3 > value2 && value3 - value2 <= 15000)
				{
					_pending.Add((value2, value3));
				}
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? 1 : 0) != 0)
		{
		}
	}

	private void PersistLocked()
	{
		string text = _outboxPath + ".tmp";
		File.WriteAllText(text, JsonSerializer.Serialize(new
		{
			schemaVersion = 1,
			intervals = _pending.Select(((long Start, long End) x) => new long[2] { x.Start, x.End }).ToArray()
		}));
		File.Move(text, _outboxPath, overwrite: true);
	}

	private static List<(long Start, long End)> Merge(IEnumerable<(long Start, long End)> source)
	{
		List<(long, long)> list = new List<(long, long)>();
		foreach (var item in from x in source
			where x.End > x.Start
			orderby x.Start
			select x)
		{
			if (list.Count > 0)
			{
				if (list[list.Count - 1].Item2 >= item.Start)
				{
					list[list.Count - 1] = (list[list.Count - 1].Item1, Math.Max(list[list.Count - 1].Item2, item.End));
					continue;
				}
			}
			list.Add(item);
		}
		return list;
	}

	public void Dispose()
	{
		_http.Dispose();
	}
}
