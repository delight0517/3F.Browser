using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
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
			string message = (flag ? ("'" + keyword2 + "' 키워드를 FF YouTube 시청량 계산 제외 목록에 추가했습니다. 사이트·영상 차단 규칙은 계속 적용됩니다.") : "FocusFence가 키워드 예외를 저장하지 못했습니다. FocusFence 연결 상태와 YouTube 예외 설정을 확인해 주세요.");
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
		using Process process = Process.Start(processStartInfo) ?? throw new InvalidOperationException("FocusFence CLI did not start.");
		Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
		Task<string> errorTask = process.StandardError.ReadToEndAsync();
		await process.WaitForExitAsync().ConfigureAwait(continueOnCapturedContext: false);
		string output = await outputTask.ConfigureAwait(continueOnCapturedContext: false);
		await errorTask.ConfigureAwait(continueOnCapturedContext: false);
		if (process.ExitCode != 0)
		{
			return false;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(output);
			JsonElement rootElement = jsonDocument.RootElement;
			if (!rootElement.TryGetProperty("ok", out var value) || value.ValueKind != JsonValueKind.True || !rootElement.TryGetProperty("data", out var value2) || value2.ValueKind != JsonValueKind.Object || !value2.TryGetProperty("job", out var value3) || value3.ValueKind != JsonValueKind.Object || !value3.TryGetProperty("state", out var value4) || value4.GetString() != "succeeded" || !value3.TryGetProperty("result", out var value5) || value5.ValueKind != JsonValueKind.Object)
			{
				return false;
			}
			JsonElement value6;
			JsonElement value7;
			return value5.TryGetProperty("scope", out value6) && value6.GetString() == "youtube-time-budget-only" && value5.TryGetProperty("preview", out value7) && value7.ValueKind == JsonValueKind.False;
		}
		catch (JsonException)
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
