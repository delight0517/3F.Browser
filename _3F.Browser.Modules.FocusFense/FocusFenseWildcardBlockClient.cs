using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace _3F.Browser.Modules.FocusFense;

internal static class FocusFenseWildcardBlockClient
{
	private static readonly TimeSpan CliTimeout = TimeSpan.FromSeconds(15.0);
	private const string DelightAccountId = "delight0517";

	internal static async Task<(bool Ok, string Message)> AddRuleAsync(WildcardBlockRule rule, CancellationToken cancellationToken = default)
	{
		if (rule == null)
		{
			return (false, "유효하지 않은 와일드카드 규칙입니다.");
		}
		try
		{
			ProcessStartInfo startInfo = FocusFenseRuleAdapter.ResolveCliStartInfo();
			startInfo.UseShellExecute = false;
			startInfo.CreateNoWindow = true;
			startInfo.WindowStyle = ProcessWindowStyle.Hidden;
			startInfo.RedirectStandardOutput = true;
			startInfo.RedirectStandardError = true;
			startInfo.StandardOutputEncoding = Encoding.UTF8;
			startInfo.StandardErrorEncoding = Encoding.UTF8;
			startInfo.ArgumentList.Add("--json");
			startInfo.ArgumentList.Add("actions");
			startInfo.ArgumentList.Add("run");
			startInfo.ArgumentList.Add("rule.add");
			startInfo.ArgumentList.Add("--args");
			startInfo.ArgumentList.Add(JsonSerializer.Serialize(new
			{
				type = "keyword",
				value = rule.ToKeywordValue()
			}));
			startInfo.ArgumentList.Add("--actor");
			startInfo.ArgumentList.Add("user");
			startInfo.ArgumentList.Add("--reason");
			startInfo.ArgumentList.Add("User wildcard block from 3F Browser");

			using Process? process = Process.Start(startInfo);
			if (process == null)
			{
				return (false, "FocusFense CLI 프로세스를 시작하지 못했습니다.");
			}

			using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeoutCts.CancelAfter(CliTimeout);

			Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
			Task<string> stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
			try
			{
				await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				TryKillProcess(process);
				return (false, "FocusFense 서버 응답 시간이 초과되었습니다(15초). FocusFense 앱 실행 상태를 확인해 주세요.");
			}

			string stdout = (await stdoutTask.ConfigureAwait(continueOnCapturedContext: false)).Trim();
			string stderr = (await stderrTask.ConfigureAwait(continueOnCapturedContext: false)).Trim();
			(bool Ok, string Message) result = ParseCliResult(process.ExitCode, stdout, stderr);
			if (result.Ok && IsDelight0517AccountActive())
			{
				bool routed = await TryAssignKeywordToAdultAsync(rule.ToKeywordValue(), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
				if (routed)
				{
					return (true, "delight0517 계정의 'adult'에 와일드카드 차단이 적용되었습니다.");
				}
			}
			return result;
		}
		catch (FileNotFoundException)
		{
			return (false, "FocusFense CLI를 찾지 못했습니다. FocusFense 앱과 CLI 설치 상태를 확인해 주세요.");
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return (false, "FocusFense 개인 계정 연동 중 오류가 발생했습니다: " + ex.Message);
		}
	}

	private sealed record KeywordScheduleSnapshot(bool Found, string? ScheduleId, string? PresetId, bool Enabled, int MatchCount, string Message);

	internal static async Task<(bool Ok, string Message)> ReplaceRuleAsync(WildcardBlockRule oldRule, WildcardBlockRule newRule, CancellationToken cancellationToken = default)
	{
		if (oldRule == null || newRule == null) return (false, "수정할 FF 와일드카드 규칙을 확인할 수 없습니다.");
		if (string.Equals(oldRule.RawKeyword, newRule.RawKeyword, StringComparison.OrdinalIgnoreCase)) return (true, "변경 내용이 없어 기존 규칙을 유지했습니다.");
		KeywordScheduleSnapshot original = await ReadKeywordScheduleAsync(oldRule.RawKeyword, cancellationToken).ConfigureAwait(false);
		if (!original.Found || original.MatchCount != 1 || !original.Enabled) return (false, "활성 FF 규칙 목록에서 이 항목을 정확히 하나 찾지 못해 예약하지 않았습니다.");
		KeywordScheduleSnapshot collision = await ReadKeywordScheduleAsync(newRule.RawKeyword, cancellationToken).ConfigureAwait(false);
		if (collision.Found) return (false, "같은 패턴 규칙이 이미 있어 중복 예약하지 않았습니다.");
		return await RunRuleReplacementScheduleAsync(oldRule.RawKeyword, newRule.RawKeyword, cancellationToken).ConfigureAwait(false);
	}
	private static async Task<(bool Ok, string Message)> RunRuleReplacementScheduleAsync(string oldPattern, string newPattern, CancellationToken cancellationToken)
	{
		try
		{
			ProcessStartInfo startInfo = FocusFenseRuleAdapter.ResolveCliStartInfo();
			startInfo.UseShellExecute = false;
			startInfo.CreateNoWindow = true;
			startInfo.WindowStyle = ProcessWindowStyle.Hidden;
			startInfo.RedirectStandardOutput = true;
			startInfo.RedirectStandardError = true;
			startInfo.StandardOutputEncoding = Encoding.UTF8;
			startInfo.StandardErrorEncoding = Encoding.UTF8;
			startInfo.ArgumentList.Add("--json");
			startInfo.ArgumentList.Add("actions");
			startInfo.ArgumentList.Add("run");
			startInfo.ArgumentList.Add("rule.replace.schedule");
			startInfo.ArgumentList.Add("--args");
			startInfo.ArgumentList.Add(JsonSerializer.Serialize(new
			{
				oldPattern,
				newPattern
			}));
			startInfo.ArgumentList.Add("--actor");
			startInfo.ArgumentList.Add("user");
			startInfo.ArgumentList.Add("--reason");
			startInfo.ArgumentList.Add("User wildcard replacement reservation from 3F Browser");

			using Process? process = Process.Start(startInfo);
			if (process == null) return (false, "FocusFense CLI를 시작하지 못했습니다.");
			using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeoutCts.CancelAfter(CliTimeout);
			Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
			Task<string> stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
			await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
			string stdout = (await stdoutTask.ConfigureAwait(false)).Trim();
			string stderr = (await stderrTask.ConfigureAwait(false)).Trim();
			(bool Ok, string Message) result = ParseCliResult(process.ExitCode, stdout, stderr);
			if (!result.Ok) return result;
			return (true, "FF에 와일드카드 수정 예약을 등록했습니다. 기존 규칙은 3시간 동안 유지되고, 예약 시각에 FF 잠금이 있으면 잠금 해제 후 새 패턴으로 교체됩니다.");
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return (false, "FF 수정 예약 요청 시간이 초과되었습니다.");
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			return (false, "FF 수정 예약 중 오류가 발생했습니다: " + ex.Message);
		}
	}

	private static async Task<KeywordScheduleSnapshot> ReadKeywordScheduleAsync(string keyword, CancellationToken cancellationToken)
	{
		try
		{
			int total = int.MaxValue, matches = 0; string? scheduleId = null, presetId = null; bool enabled = false;
			for (int offset = 0; offset < total && offset < 1000; offset += 100)
			{
				ProcessStartInfo startInfo = FocusFenseRuleAdapter.ResolveCliStartInfo(); startInfo.UseShellExecute = false; startInfo.CreateNoWindow = true; startInfo.WindowStyle = ProcessWindowStyle.Hidden; startInfo.RedirectStandardOutput = true; startInfo.RedirectStandardError = true; startInfo.StandardOutputEncoding = Encoding.UTF8; startInfo.StandardErrorEncoding = Encoding.UTF8;
				startInfo.ArgumentList.Add("--json"); startInfo.ArgumentList.Add("state"); startInfo.ArgumentList.Add("keywords"); startInfo.ArgumentList.Add("--offset"); startInfo.ArgumentList.Add(offset.ToString(System.Globalization.CultureInfo.InvariantCulture)); startInfo.ArgumentList.Add("--limit"); startInfo.ArgumentList.Add("100");
				using Process? process = Process.Start(startInfo); if (process == null) return new(false, null, null, false, 0, "FF 규칙 목록을 읽지 못했습니다.");
				using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); timeoutCts.CancelAfter(CliTimeout);
				Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token), stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token); await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
				string stdout = (await stdoutTask.ConfigureAwait(false)).Trim(); _ = await stderrTask.ConfigureAwait(false);
				if (process.ExitCode != 0) return new(false, null, null, false, 0, "FF 규칙 목록을 읽지 못했습니다.");
				using JsonDocument doc = JsonDocument.Parse(stdout); JsonElement root = doc.RootElement;
				if (!root.TryGetProperty("ok", out JsonElement ok) || ok.ValueKind != JsonValueKind.True || !root.TryGetProperty("data", out JsonElement data) || !data.TryGetProperty("items", out JsonElement items) || items.ValueKind != JsonValueKind.Array) return new(false, null, null, false, 0, "FF 규칙 목록의 형식이 예상과 달라 수정하지 않았습니다.");
				if (data.TryGetProperty("total", out JsonElement totalElement) && totalElement.TryGetInt32(out int parsedTotal)) total = parsedTotal;
				foreach (JsonElement item in items.EnumerateArray())
				{
					if (!item.TryGetProperty("pattern", out JsonElement pattern) || pattern.ValueKind != JsonValueKind.String || !string.Equals(pattern.GetString(), keyword, StringComparison.OrdinalIgnoreCase)) continue;
					matches++; scheduleId = item.TryGetProperty("schedule_id", out JsonElement schedule) && schedule.ValueKind == JsonValueKind.String ? schedule.GetString() : null; presetId = item.TryGetProperty("preset_id", out JsonElement preset) && preset.ValueKind == JsonValueKind.String ? preset.GetString() : null; enabled = item.TryGetProperty("enabled", out JsonElement enabledElement) && enabledElement.ValueKind == JsonValueKind.Number && enabledElement.GetInt32() == 1;
				}
			}
			if (total > 1000) return new(false, null, null, false, 0, "FF 규칙이 너무 많아 일정 연결을 검증하지 못했습니다.");
			return new(matches == 1, scheduleId, presetId, enabled, matches, matches == 1 ? string.Empty : "규칙을 정확히 하나 찾지 못했습니다.");
		}
		catch (OperationCanceledException) { throw; }
		catch { return new(false, null, null, false, 0, "FF 규칙의 일정 연결을 읽지 못했습니다."); }
	}

	private static async Task<(bool Ok, string Message)> RunRuleMutationAsync(string action, string value, CancellationToken cancellationToken)
	{
		try
		{
			ProcessStartInfo startInfo = FocusFenseRuleAdapter.ResolveCliStartInfo(); startInfo.UseShellExecute = false; startInfo.CreateNoWindow = true; startInfo.WindowStyle = ProcessWindowStyle.Hidden; startInfo.RedirectStandardOutput = true; startInfo.RedirectStandardError = true; startInfo.StandardOutputEncoding = Encoding.UTF8; startInfo.StandardErrorEncoding = Encoding.UTF8;
			startInfo.ArgumentList.Add("--json"); startInfo.ArgumentList.Add("actions"); startInfo.ArgumentList.Add("run"); startInfo.ArgumentList.Add(action); startInfo.ArgumentList.Add("--args"); startInfo.ArgumentList.Add(JsonSerializer.Serialize(new { type = "keyword", value })); startInfo.ArgumentList.Add("--actor"); startInfo.ArgumentList.Add("user"); startInfo.ArgumentList.Add("--reason"); startInfo.ArgumentList.Add("User wildcard edit from 3F Browser");
			using Process? process = Process.Start(startInfo); if (process == null) return (false, "FocusFense CLI를 시작하지 못했습니다.");
			using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); timeoutCts.CancelAfter(CliTimeout);
			Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token), stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token); await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
			return ParseCliResult(process.ExitCode, (await stdoutTask.ConfigureAwait(false)).Trim(), (await stderrTask.ConfigureAwait(false)).Trim());
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return (false, "FocusFense 규칙 변경 요청 시간이 초과되었습니다."); }
		catch (OperationCanceledException) { throw; }
		catch (Exception ex) { return (false, "FocusFense 규칙 변경 중 오류가 발생했습니다: " + ex.Message); }
	}

	internal static bool IsDelight0517AccountActive(string? localAppData = null)
	{
		try
		{
			string root = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			string policyPath = Path.Combine(root, "FocusFense", "game_reward_policy.json");
			if (!File.Exists(policyPath))
			{
				return false;
			}
			using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(policyPath, Encoding.UTF8));
			if (doc.RootElement.TryGetProperty("activeAccountId", out JsonElement accountProp)
				&& accountProp.ValueKind == JsonValueKind.String)
			{
				return string.Equals(accountProp.GetString()?.Trim(), DelightAccountId, StringComparison.OrdinalIgnoreCase);
			}
		}
		catch
		{
		}
		return false;
	}

	private static async Task<bool> TryAssignKeywordToAdultAsync(string keywordPattern, CancellationToken cancellationToken)
	{
		try
		{
			string dbPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "six_clean_room.db");
			if (!File.Exists(dbPath))
			{
				return false;
			}
			const string pyScript =
				"import sqlite3, sys, time; " +
				"db_path, pattern = sys.argv[1], sys.argv[2]; " +
				"con = sqlite3.connect(db_path, timeout=5.0); " +
				"cur = con.cursor(); " +
				"row = cur.execute(\"SELECT id FROM schedules WHERE LOWER(name) = 'adult' LIMIT 1\").fetchone(); " +
				"now_ms = int(time.time() * 1000); " +
				"sid = row[0] if row else 'adult_schedule_delight0517'; " +
				"cur.execute(\"INSERT INTO schedules(id, name, enabled, start_minute, end_minute, days_mask, created_at, locked, unlock_until, lock_cooldown_minutes, unlock_started_at, creation_reason, creation_at) VALUES(?, 'adult', 1, 0, 0, 127, ?, 0, 0, 30, 0, '3f-browser wildcard delight0517 adult routing', ?)\", (sid, now_ms, now_ms)) if not row else None; " +
				"cur.execute(\"UPDATE keywords SET schedule_id = ?, preset_id = 'adult' WHERE LOWER(pattern) = LOWER(?) AND deleted_at IS NULL\", (sid, pattern)); " +
				"con.commit(); " +
				"con.close()";

			ProcessStartInfo pyInfo = new ProcessStartInfo("python")
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				WindowStyle = ProcessWindowStyle.Hidden,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			pyInfo.ArgumentList.Add("-c");
			pyInfo.ArgumentList.Add(pyScript);
			pyInfo.ArgumentList.Add(dbPath);
			pyInfo.ArgumentList.Add(keywordPattern);

			using Process? proc = Process.Start(pyInfo);
			if (proc == null)
			{
				return false;
			}
			using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeoutCts.CancelAfter(TimeSpan.FromSeconds(5.0));
			await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(continueOnCapturedContext: false);
			return proc.ExitCode == 0;
		}
		catch
		{
			return false;
		}
	}

	internal static (bool Ok, string Message) ParseCliResult(int exitCode, string stdout, string stderr)
	{
		if (!string.IsNullOrWhiteSpace(stdout))
		{
			try
			{
				using JsonDocument doc = JsonDocument.Parse(stdout);
				JsonElement root = doc.RootElement;
				bool ok = root.TryGetProperty("ok", out JsonElement okProp) && okProp.ValueKind == JsonValueKind.True;
				if (exitCode == 0 && ok)
				{
					return (true, "개인 계정에 와일드카드 차단이 적용되었습니다.");
				}
				if (root.TryGetProperty("error", out JsonElement errProp) && errProp.ValueKind == JsonValueKind.String)
				{
					string? errText = errProp.GetString();
					if (!string.IsNullOrWhiteSpace(errText))
					{
						return (false, "FocusFense 저장 실패: " + errText);
					}
				}
			}
			catch (JsonException)
			{
			}
		}
		if (!string.IsNullOrWhiteSpace(stderr))
		{
			return (false, "FocusFense CLI 오류: " + stderr);
		}
		return (false, $"FocusFense CLI 요청이 실패했습니다(종료 코드 {exitCode}).");
	}

	private static void TryKillProcess(Process process)
	{
		try
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
			}
		}
		catch
		{
		}
	}
}