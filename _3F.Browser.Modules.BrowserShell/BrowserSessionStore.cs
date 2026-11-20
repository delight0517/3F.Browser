using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _3F.Browser.Modules.BrowserShell;

internal static class BrowserSessionStore
{
	internal sealed record Snapshot(IReadOnlyList<string?> Tabs, int ActiveIndex);

	private sealed class Contract
	{
		[JsonPropertyName("schemaVersion")]
		public int Version { get; set; }

		[JsonPropertyName("activeIndex")]
		public int ActiveIndex { get; set; }

		[JsonPropertyName("tabs")]
		public List<string?> Tabs { get; set; } = new List<string>();

	}

	private const int SchemaVersion = 1;

	private const int MaximumTabs = 100;

	private const int MaximumUrlLength = 8192;

	private const int MaximumSnapshotBytes = 1048576;

	private static readonly HashSet<string> SensitiveQueryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"access_token", "refresh_token", "id_token", "token", "auth", "authorization", "password", "passwd", "secret", "client_secret",
		"code", "session", "sessionid", "session_id", "jwt", "samlresponse", "assertion"
	};

	private static string GetPath(string dataRoot)
	{
		return Path.Combine(Path.GetFullPath(dataRoot), "Session", "tabs-v1.json");
	}

	internal static Snapshot? Load(string dataRoot)
	{
		string path = GetPath(dataRoot);
		if (!File.Exists(path))
		{
			return null;
		}
		try
		{
			bool flag = (File.GetAttributes(Path.GetDirectoryName(path)) & FileAttributes.ReparsePoint) != 0 || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
			if (!flag)
			{
				long length = new FileInfo(path).Length;
				bool flag2 = ((length <= 0 || length > 1048576) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				return null;
			}
			Contract contract = JsonSerializer.Deserialize<Contract>(File.ReadAllBytes(path));
			flag = contract == null || contract.Tabs == null || contract.Version != 1;
			if (!flag)
			{
				int count = contract.Tabs.Count;
				bool flag2 = ((count < 1 || count > 100) ? true : false);
				flag = flag2;
			}
			if (flag || contract.ActiveIndex < 0 || contract.ActiveIndex >= contract.Tabs.Count)
			{
				return null;
			}
			List<string> list = new List<string>(contract.Tabs.Count);
			foreach (string tab in contract.Tabs)
			{
				string text = NormalizeUrl(tab);
				if (tab != null && text == null)
				{
					return null;
				}
				list.Add(text);
			}
			return new Snapshot(list.AsReadOnly(), contract.ActiveIndex);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			return null;
		}
	}

	internal static bool Save(string dataRoot, IReadOnlyList<string?> urls, int activeIndex)
	{
		int count = urls.Count;
		bool flag = ((count < 1 || count > 100) ? true : false);
		if (flag || activeIndex < 0 || activeIndex >= urls.Count)
		{
			return false;
		}
		List<string> list = new List<string>(urls.Count);
		foreach (string url in urls)
		{
			string text = NormalizeUrl(url);
			if (url != null && text == null)
			{
				flag = false;
				goto IL_01d4;
			}
			list.Add(text);
		}
		string path = GetPath(dataRoot);
		string directoryName = Path.GetDirectoryName(path);
		string text2 = path + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			string fullPath = Path.GetFullPath(dataRoot);
			if (Directory.Exists(fullPath) && (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
			{
				flag = false;
			}
			else
			{
				Directory.CreateDirectory(fullPath);
				Directory.CreateDirectory(directoryName);
				if ((File.GetAttributes(directoryName) & FileAttributes.ReparsePoint) != 0 || (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
				{
					flag = false;
				}
				else
				{
					byte[] array = JsonSerializer.SerializeToUtf8Bytes(new Contract
					{
						Version = 1,
						ActiveIndex = activeIndex,
						Tabs = list
					}, new JsonSerializerOptions
					{
						WriteIndented = true
					});
					using (FileStream fileStream = new FileStream(text2, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
					{
						fileStream.Write(array);
						fileStream.Flush(flushToDisk: true);
					}
					File.Move(text2, path, overwrite: true);
					flag = true;
				}
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			try
			{
				if (File.Exists(text2))
				{
					File.Delete(text2);
				}
			}
			catch (IOException)
			{
			}
			flag = false;
		}
		goto IL_01d4;
		IL_01d4:
		return flag;
	}

	internal static string? NormalizeUrl(string? value)
	{
		Uri result = default(Uri);
		bool flag = string.IsNullOrWhiteSpace(value) || value.Length > 8192 || !Uri.TryCreate(value, UriKind.Absolute, out result);
		if (!flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = !flag2;
		}
		if (flag || !string.IsNullOrEmpty(result.UserInfo))
		{
			return null;
		}
		string[] array = result.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
		for (int i = 0; i < array.Length; i++)
		{
			string stringToUnescape = array[i].Split('=', 2)[0].Replace('+', ' ');
			try
			{
				stringToUnescape = Uri.UnescapeDataString(stringToUnescape);
			}
			catch (UriFormatException)
			{
				return null;
			}
			if (SensitiveQueryKeys.Contains(stringToUnescape))
			{
				return null;
			}
		}
		return result.AbsoluteUri;
	}
}
