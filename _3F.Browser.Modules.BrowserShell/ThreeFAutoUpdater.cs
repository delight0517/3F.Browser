using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace _3F.Browser.Modules.BrowserShell;

internal static class ThreeFAutoUpdater
{
	private const string DefaultVersionTag = "3f-browser-v1.0.1";
	private const string ReleasesApiUrl = "https://api.github.com/repos/delight0517/FocusFense-Downloads/releases?per_page=15";
	private static bool _started;

	public static void StartBackgroundCheck(Form hostForm)
	{
		if (_started || hostForm == null || hostForm.IsDisposed)
		{
			return;
		}
		_started = true;
		_ = Task.Run(() => CheckAndPromptAsync(hostForm));
	}

	private static string ReadCurrentTag()
	{
		try
		{
			string marker = Path.Combine(AppContext.BaseDirectory, "3f_version.txt");
			if (File.Exists(marker))
			{
				string raw = File.ReadAllText(marker).Trim();
				if (raw.StartsWith("3f-browser-v", StringComparison.OrdinalIgnoreCase))
				{
					return raw;
				}
			}
		}
		catch
		{
		}
		return DefaultVersionTag;
	}

	private static Version ParseTagVersion(string tag)
	{
		string cleaned = tag.Trim();
		if (cleaned.StartsWith("3f-browser-v", StringComparison.OrdinalIgnoreCase))
		{
			cleaned = cleaned.Substring("3f-browser-v".Length);
		}
		else if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
		{
			cleaned = cleaned.Substring(1);
		}
		int plus = cleaned.IndexOf('+');
		if (plus >= 0) cleaned = cleaned.Substring(0, plus);
		int dash = cleaned.IndexOf('-');
		if (dash >= 0) cleaned = cleaned.Substring(0, dash);
		return Version.TryParse(cleaned, out Version? v) ? v : new Version(0, 0, 0);
	}

	private static async Task CheckAndPromptAsync(Form hostForm)
	{
		try
		{
			await Task.Delay(3500).ConfigureAwait(false);
			using HttpClient client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("3F-Browser-Updater/1.0");
			client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

			string json = await client.GetStringAsync(ReleasesApiUrl).ConfigureAwait(false);
			using JsonDocument doc = JsonDocument.Parse(json);
			if (doc.RootElement.ValueKind != JsonValueKind.Array)
			{
				return;
			}

			string currentTag = ReadCurrentTag();
			Version currentVer = ParseTagVersion(currentTag);

			string? targetTag = null;
			string? downloadUrl = null;
			string? assetName = null;

			foreach (JsonElement rel in doc.RootElement.EnumerateArray())
			{
				if (rel.TryGetProperty("draft", out JsonElement draftEl) && draftEl.ValueKind == JsonValueKind.True)
				{
					continue;
				}
				string tag = rel.TryGetProperty("tag_name", out JsonElement tagEl) ? (tagEl.GetString() ?? "") : "";
				if (!tag.StartsWith("3f-browser-v", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				Version remoteVer = ParseTagVersion(tag);
				if (remoteVer <= currentVer)
				{
					continue;
				}
				if (rel.TryGetProperty("assets", out JsonElement assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
				{
					foreach (JsonElement asset in assetsEl.EnumerateArray())
					{
						string name = asset.TryGetProperty("name", out JsonElement nameEl) ? (nameEl.GetString() ?? "") : "";
						string url = asset.TryGetProperty("browser_download_url", out JsonElement urlEl) ? (urlEl.GetString() ?? "") : "";
						if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(url))
						{
							targetTag = tag;
							assetName = name;
							downloadUrl = url;
							break;
						}
					}
				}
				if (targetTag != null)
				{
					break;
				}
			}

			if (targetTag == null || downloadUrl == null || assetName == null)
			{
				return;
			}

			string updateDir = Path.Combine(
				Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
				"3FBrowser",
				"updates");
			Directory.CreateDirectory(updateDir);
			string zipPath = Path.Combine(updateDir, assetName);

			byte[] data = await client.GetByteArrayAsync(downloadUrl).ConfigureAwait(false);
			await File.WriteAllBytesAsync(zipPath, data).ConfigureAwait(false);

			string installDir = AppContext.BaseDirectory.TrimEnd('\\');
			string scriptPath = Path.Combine(updateDir, "apply_3f_update.ps1");
			string psScript = $@"param([int]$WaitForPid = 0)
$ErrorActionPreference = 'Stop'
if ($WaitForPid -gt 0) {{
  for ($i = 0; $i -lt 80; $i++) {{
    if (-not (Get-Process -Id $WaitForPid -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 250
  }}
}}
Expand-Archive -LiteralPath '{zipPath.Replace("'", "''")}' -DestinationPath '{installDir.Replace("'", "''")}' -Force
Set-Content -LiteralPath '{Path.Combine(installDir, "3f_version.txt").Replace("'", "''")}' -Value '{targetTag}' -Encoding UTF8
Remove-Item -LiteralPath '{zipPath.Replace("'", "''")}' -Force -ErrorAction SilentlyContinue
Start-Process -FilePath '{Path.Combine(installDir, "3F.Browser.exe").Replace("'", "''")}'
";
			await File.WriteAllTextAsync(scriptPath, psScript).ConfigureAwait(false);

			if (hostForm.IsDisposed || !hostForm.IsHandleCreated)
			{
				return;
			}
			hostForm.BeginInvoke(new Action(() =>
			{
				if (hostForm.IsDisposed) return;
				DialogResult choice = MessageBox.Show(
					hostForm,
					$"3F 브라우저 새 버전({targetTag})이 다운로드되었습니다.\n지금 재시작하여 자동 업데이트를 적용할까요?",
					"3F Browser 자동 업데이트",
					MessageBoxButtons.YesNo,
					MessageBoxIcon.Information);
				if (choice == DialogResult.Yes)
				{
					int pid = Environment.ProcessId;
					Process.Start(new ProcessStartInfo
					{
						FileName = "powershell.exe",
						Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" -WaitForPid {pid}",
						UseShellExecute = false,
						CreateNoWindow = true,
					});
					Application.Exit();
				}
			}));
		}
		catch
		{
		}
	}
}
