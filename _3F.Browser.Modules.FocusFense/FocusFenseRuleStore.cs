using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace _3F.Browser.Modules.FocusFense;

/// <summary>
/// 3F-owned copy of the last good FocusFense rules and schedule reservations, so blocking
/// keeps working when FocusFense is closed, removed or damaged. Empty or broken input never
/// replaces a stored good copy.
/// </summary>
internal sealed class FocusFenseRuleStore
{
	private static readonly string[] RuleListKeys = { "blockedDomains", "keywords", "searchQueries", "blockedYoutubeHandles", "blockedYoutubeChannelIds", "blockedYoutubeVideoIds" };

	private const string ExportScript =
		"import sqlite3,sys,json,pathlib\n" +
		"c=sqlite3.connect(pathlib.Path(sys.argv[1]).as_uri()+'?mode=ro',uri=True,timeout=3)\n" +
		"r=[]\n" +
		"for i,e,s,n,m in c.execute('select id,enabled,start_minute,end_minute,days_mask from schedules'):\n" +
		"  q=lambda sql:[x[0] for x in c.execute(sql,(i,))]\n" +
		"  r.append({'id':i,'enabled':bool(e),'start':s,'end':n,'mask':m," +
		"'slots':[list(x) for x in c.execute('select day,start_minute,end_minute from schedule_slots where schedule_id=?',(i,))]," +
		"'domains':q('select host from domains where schedule_id=? and enabled=1 and deleted_at is null')," +
		"'keywords':q('select pattern from keywords where schedule_id=? and enabled=1 and deleted_at is null')})\n" +
		"print(json.dumps(r))\n";

	private readonly string _path;

	private readonly string? _databasePath;

	private DateTime _exportedDatabaseStamp;

	internal FocusFenseRuleStore(string directory, string? databasePath)
	{
		_path = Path.Combine(directory, "rule-store-v1.json");
		_databasePath = databasePath;
	}

	/// <summary>Set for isolated QA profiles only.</summary>
	internal static string? DirectoryOverride { get; set; }

	/// <summary>Isolated QA switch that behaves as if FocusFense were unavailable.</summary>
	internal static bool SimulateOffline { get; set; }

	internal static FocusFenseRuleStore CreateDefault()
	{
		if (DirectoryOverride != null)
		{
			return new FocusFenseRuleStore(DirectoryOverride, null);
		}
		return new FocusFenseRuleStore(
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3F", "FocusFense"),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "six_clean_room.db"));
	}

	/// <summary>Stores a validated FocusFense response. An empty one never replaces a non-empty one.</summary>
	internal void SaveGood(string rulesJson)
	{
		try
		{
			JsonObject? data = JsonNode.Parse(rulesJson)?["data"] as JsonObject;
			if (data == null)
			{
				return;
			}
			JsonObject store = Load();
			if (RuleCount(data) == 0 && store["rules"]?["data"] is JsonObject previous && RuleCount(previous) > 0)
			{
				return;
			}
			store["rules"] = JsonNode.Parse(rulesJson);
			store["savedAtUtc"] = DateTimeOffset.UtcNow.ToString("O");
			Write(store);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidOperationException)
		{
			BrowserOpsLog.Write("FocusFense rule store save failed type=" + ex.GetType().Name);
		}
	}

	/// <summary>Mirrors schedule reservations from the FocusFense database, read-only.</summary>
	internal void MirrorSchedules(CancellationToken cancellationToken)
	{
		try
		{
			if (_databasePath == null || !File.Exists(_databasePath))
			{
				return;
			}
			string wal = _databasePath + "-wal";
			DateTime stamp = File.GetLastWriteTimeUtc(_databasePath);
			if (File.Exists(wal) && File.GetLastWriteTimeUtc(wal) > stamp)
			{
				stamp = File.GetLastWriteTimeUtc(wal);
			}
			if (stamp == _exportedDatabaseStamp)
			{
				return;
			}
			ProcessStartInfo info = new ProcessStartInfo("python")
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			info.Environment["PYTHONIOENCODING"] = "utf-8";
			info.StandardOutputEncoding = System.Text.Encoding.UTF8;
			info.ArgumentList.Add("-I");
			info.ArgumentList.Add("-c");
			info.ArgumentList.Add(ExportScript);
			info.ArgumentList.Add(_databasePath);
			using Process? process = Process.Start(info);
			if (process == null)
			{
				return;
			}
			var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
			var error = process.StandardError.ReadToEndAsync(cancellationToken);
			if (!process.WaitForExit(8000))
			{
				process.Kill(entireProcessTree: true);
				return;
			}
			if (process.ExitCode != 0 || JsonNode.Parse(output.GetAwaiter().GetResult()) is not JsonArray schedules)
			{
				BrowserOpsLog.Write("FocusFense schedule mirror failed exit=" + process.ExitCode);
				return;
			}
			_exportedDatabaseStamp = stamp;
			if (schedules.Count == 0)
			{
				return;
			}
			JsonObject store = Load();
			store["schedules"] = schedules;
			Write(store);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception || ex is OperationCanceledException)
		{
			BrowserOpsLog.Write("FocusFense schedule mirror failed type=" + ex.GetType().Name);
		}
	}

	/// <summary>
	/// Builds a rules response from the stored copy, adding the reservations that are due now.
	/// Never fails: with nothing stored it returns an unprotected, empty rule set.
	/// </summary>
	internal string BuildFallback(string? legacyCacheJson, DateTimeOffset now)
	{
		JsonObject store = Load();
		JsonObject? data = store["rules"]?["data"]?.DeepClone() as JsonObject;
		if (data == null && legacyCacheJson != null)
		{
			try
			{
				data = JsonNode.Parse(legacyCacheJson)?["data"]?.DeepClone() as JsonObject;
			}
			catch (JsonException)
			{
			}
		}
		data ??= new JsonObject { ["blockedDomains"] = new JsonArray(), ["protectionEnabled"] = false };
		bool savedProtected = ReadBool(data["protectionEnabled"]);
		DateTimeOffset? savedAt = DateTimeOffset.TryParse(store["savedAtUtc"]?.GetValue<string>(), out DateTimeOffset parsed) ? parsed : null;
		foreach (JsonObject schedule in (store["schedules"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
		{
			// A reservation that was already running while FocusFense reported protection off stays off.
			if (!IsActive(schedule, now.ToLocalTime().DateTime) || (!savedProtected && savedAt.HasValue && IsActive(schedule, savedAt.Value.ToLocalTime().DateTime)))
			{
				continue;
			}
			bool added = Union(data, "blockedDomains", schedule["domains"] as JsonArray);
			added |= Union(data, "keywords", schedule["keywords"] as JsonArray);
			if (added)
			{
				data["protectionEnabled"] = true;
			}
		}
		data["blockedDomains"] ??= new JsonArray();
		data["protectionEnabled"] ??= false;
		data["updatedAtMs"] = now.ToUnixTimeMilliseconds();
		data["port"] = 0;
		data["rulesRevision"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data["blockedDomains"]!.ToJsonString() + data["protectionEnabled"]!.ToJsonString()))).ToLowerInvariant();
		return new JsonObject { ["ok"] = true, ["data"] = data }.ToJsonString();
	}

	/// <summary>Same window semantics as the FocusFense schedules screen; day 0 is Monday.</summary>
	internal static bool IsActive(JsonObject schedule, DateTime localNow)
	{
		try
		{
			if (!ReadBool(schedule["enabled"]))
			{
				return false;
			}
			int today = ((int)localNow.DayOfWeek + 6) % 7;
			int minute = localNow.Hour * 60 + localNow.Minute;
			if (schedule["slots"] is JsonArray slots && slots.Count > 0)
			{
				return slots.OfType<JsonArray>().Any(slot => slot[0]!.GetValue<int>() == today
					&& ((slot[1]!.GetValue<int>() == 0 && slot[2]!.GetValue<int>() >= 1440)
						|| (minute >= slot[1]!.GetValue<int>() && minute < slot[2]!.GetValue<int>())));
			}
			int start = schedule["start"]!.GetValue<int>();
			int end = schedule["end"]!.GetValue<int>();
			if ((schedule["mask"]!.GetValue<int>() & (1 << today)) == 0)
			{
				return false;
			}
			if (start == end)
			{
				return true;
			}
			return start < end ? minute >= start && minute < end : minute >= start || minute < end;
		}
		catch (Exception ex) when (ex is InvalidOperationException || ex is FormatException || ex is NullReferenceException || ex is ArgumentOutOfRangeException)
		{
			return false;
		}
	}

	private static bool ReadBool(JsonNode? node)
	{
		return node is JsonValue value && value.TryGetValue(out bool result) && result;
	}

	private static int RuleCount(JsonObject data)
	{
		return RuleListKeys.Sum(key => (data[key] as JsonArray)?.Count ?? 0);
	}

	private static bool Union(JsonObject data, string key, JsonArray? additions)
	{
		if (additions == null || additions.Count == 0)
		{
			return false;
		}
		if (data[key] is not JsonArray target)
		{
			data[key] = target = new JsonArray();
		}
		HashSet<string> present = new HashSet<string>(target.Select(item => item?.ToString() ?? ""), StringComparer.OrdinalIgnoreCase);
		foreach (JsonNode? item in additions)
		{
			string text = item?.ToString() ?? "";
			if (text.Length > 0 && present.Add(text))
			{
				target.Add((JsonNode?)JsonValue.Create(text));
			}
		}
		return true;
	}

	private JsonObject Load()
	{
		foreach (string candidate in new[] { _path, _path + ".bak" })
		{
			try
			{
				if (File.Exists(candidate) && JsonNode.Parse(File.ReadAllText(candidate)) is JsonObject store)
				{
					return store;
				}
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
			{
				BrowserOpsLog.Write("FocusFense rule store unreadable type=" + ex.GetType().Name);
			}
		}
		return new JsonObject();
	}

	private void Write(JsonObject store)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
		string temporary = _path + "." + Environment.ProcessId + ".tmp";
		File.WriteAllText(temporary, store.ToJsonString());
		if (File.Exists(_path))
		{
			File.Replace(temporary, _path, _path + ".bak");
		}
		else
		{
			File.Move(temporary, _path);
		}
	}
}
