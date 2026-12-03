using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CefSharp;
using _3F.Browser.Modules.FocusFense;

namespace _3F.Browser.Modules.BrowserShell;

internal static class FocusFenceYouTubeExemptionClient
{
	private const int MaximumKeywordLength = 80;

	private static int _requestActive;

	internal static bool IsYouTubePage(string? value)
	{
		if (!Uri.TryCreate(value, UriKind.Absolute, out Uri result) || (result.Scheme != Uri.UriSchemeHttp && result.Scheme != Uri.UriSchemeHttps))
		{
			return false;
		}
		string text = result.Host.TrimEnd('.');
		if (!text.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) && !text.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase))
		{
			return text.Equals("youtu.be", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	internal static bool TryNormalizeKeyword(string? selectedText, out string keyword)
	{
		keyword = string.Empty;
		if (string.IsNullOrWhiteSpace(selectedText))
		{
			return false;
		}
		string text = string.Join(' ', selectedText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		int length = text.Length;
		bool flag = ((length > 80 || length == 0) ? true : false);
		if (flag || text.Any(char.IsControl))
		{
			return false;
		}
		keyword = text;
		return true;
	}

	internal static void AddFromContextMenu(IWebBrowser browser, string keyword)
	{
		Control owner = browser as Control;
		if (Interlocked.CompareExchange(ref _requestActive, 1, 0) != 0)
		{
			Show(owner, "FocusFence 요청을 처리 중입니다. 완료 메시지를 확인한 뒤 다시 시도해 주세요.", MessageBoxIcon.Asterisk);
		}
		else
		{
			CompleteRequestAsync(owner, keyword);
		}
	}

	private static async Task CompleteRequestAsync(Control? owner, string keyword)
	{
		string keyword2 = keyword;
		try
		{
			bool flag = await Task.Run(() => AddUsingOfficialCliAsync(keyword2)).ConfigureAwait(continueOnCapturedContext: false);
			string message = (flag ? ("'" + keyword2 + "' 키워드 예외가 예약되었습니다.\n\n즉시 우회를 방지하기 위해 10분 뒤에 자동으로 추가되며, 적용 완료 시 '이제 적용이 되었다!' 알림이 발송됩니다.\n화면 오른쪽 하단 타이머에서 남은 대기 시간 및 예약 목록을 확인하실 수 있습니다.") : "FocusFence가 키워드 예외를 저장하지 못했습니다. FocusFence 연결 상태와 YouTube 예외 설정을 확인해 주세요.");
			Show(owner, message, flag ? MessageBoxIcon.Asterisk : MessageBoxIcon.Exclamation);
		}
		catch (FileNotFoundException)
		{
			Show(owner, "FocusFence 공식 CLI를 찾지 못했습니다. FocusFence CLI 설치 상태를 확인해 주세요.", MessageBoxIcon.Exclamation);
		}
		catch (Exception)
		{
			Show(owner, "FocusFence 키워드 예외 요청이 실패했습니다. FF 앱 상태를 확인한 뒤 다시 시도해 주세요.", MessageBoxIcon.Exclamation);
		}
		finally
		{
			Interlocked.Exchange(ref _requestActive, 0);
		}
	}

	private static async Task<bool> AddUsingOfficialCliAsync(string keyword)
	{
		try
		{
			ProcessStartInfo processStartInfo = FocusFenseRuleAdapter.ResolveCliStartInfo();
			processStartInfo.UseShellExecute = false;
			processStartInfo.CreateNoWindow = true;
			processStartInfo.WindowStyle = ProcessWindowStyle.Hidden;
			processStartInfo.RedirectStandardOutput = true;
			processStartInfo.RedirectStandardError = true;
			processStartInfo.ArgumentList.Add("--json");
			processStartInfo.ArgumentList.Add("youtube-exemptions");
			processStartInfo.ArgumentList.Add("add");
			processStartInfo.ArgumentList.Add("keyword:" + keyword);
			processStartInfo.ArgumentList.Add("--wait-seconds");
			processStartInfo.ArgumentList.Add("300");
			using Process process = Process.Start(processStartInfo);
			if (process != null)
			{
				Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
				Task<string> errorTask = process.StandardError.ReadToEndAsync();
				await process.WaitForExitAsync().ConfigureAwait(continueOnCapturedContext: false);
				string output = await outputTask.ConfigureAwait(continueOnCapturedContext: false);
				await errorTask.ConfigureAwait(continueOnCapturedContext: false);
				if (process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
				{
					using JsonDocument jsonDocument = JsonDocument.Parse(output);
					JsonElement rootElement = jsonDocument.RootElement;
					if (rootElement.TryGetProperty("ok", out var value) && value.ValueKind == JsonValueKind.True)
					{
						return true;
					}
				}
			}
		}
		catch
		{
		}

		return FallbackDirectQueue(keyword);
	}

	private static bool FallbackDirectQueue(string keyword)
	{
		try
		{
			string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			string pendingPath = Path.Combine(localAppData, "FocusFense", "pending_youtube_exemptions.json");
			string dir = Path.GetDirectoryName(pendingPath);
			if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
			{
				Directory.CreateDirectory(dir);
			}

			long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
			long applyAtMs = nowMs + 600000;

			var newEntry = new JsonObject
			{
				["id"] = "yt_kw_" + nowMs,
				["keyword"] = keyword.Trim(),
				["requestedAtMs"] = nowMs,
				["applyAtMs"] = applyAtMs,
				["delayMinutes"] = 10,
				["status"] = "scheduled",
				["notified"] = false
			};

			JsonArray array = new JsonArray();
			if (File.Exists(pendingPath))
			{
				try
				{
					var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(pendingPath));
					if (node is JsonArray arr)
					{
						array = arr;
					}
				}
				catch { }
			}

			array.Add(newEntry);
			File.WriteAllText(pendingPath, array.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static void Show(Control? owner, string message, MessageBoxIcon icon)
	{
		Control owner2 = owner;
		string message2 = message;
		if (owner2 == null || owner2.IsDisposed || !owner2.IsHandleCreated)
		{
			return;
		}
		try
		{
			owner2.BeginInvoke(delegate
			{
				if (!owner2.IsDisposed)
				{
					MessageBox.Show(owner2.FindForm() ?? owner2, message2, "FocusFence YouTube 예외", MessageBoxButtons.OK, icon);
				}
			});
		}
		catch (InvalidOperationException)
		{
		}
	}
}
