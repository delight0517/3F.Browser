using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _3F.Browser.Modules.BrowserShell;

internal static class BrowserWindowSessionStore
{
	internal sealed record Window(string Id, BrowserSessionStore.Snapshot Session);

	internal sealed record Snapshot(IReadOnlyList<Window> Windows, string? ActiveWindowId);

	private sealed class Contract
	{
		[JsonPropertyName("schemaVersion")]
		public int Version { get; set; }

		[JsonPropertyName("activeWindowId")]
		public string? ActiveWindowId { get; set; }

		[JsonPropertyName("windows")]
		public List<WindowContract> Windows { get; set; } = new List<WindowContract>();

	}

	private sealed class WindowContract
	{
		[JsonPropertyName("id")]
		public string Id { get; set; } = string.Empty;


		[JsonPropertyName("activeIndex")]
		public int ActiveIndex { get; set; }

		[JsonPropertyName("tabs")]
		public List<string?> Tabs { get; set; } = new List<string>();

	}

	private const int SchemaVersion = 1;

	private const int MaximumWindows = 20;

	private const int MaximumBytes = 4194304;

	private static readonly object Gate = new object();

	private static string GetPath(string dataRoot)
	{
		return Path.Combine(Path.GetFullPath(dataRoot), "Session", "windows-v1.json");
	}

	internal static bool HasManifest(string dataRoot)
	{
		return File.Exists(GetPath(dataRoot));
	}

	internal static Snapshot? Load(string dataRoot)
	{
		lock (Gate)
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
					bool flag2 = ((length <= 0 || length > 4194304) ? true : false);
					flag = flag2;
				}
				if (flag)
				{
					return null;
				}
				Contract contract = JsonSerializer.Deserialize<Contract>(File.ReadAllBytes(path));
				if (contract == null || contract.Version != 1 || contract.Windows == null || contract.Windows.Count > 20)
				{
					return null;
				}
				HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
				List<Window> list = new List<Window>(contract.Windows.Count);
				foreach (WindowContract window in contract.Windows)
				{
					flag = window == null || !Guid.TryParseExact(window.Id, "N", out var _) || !hashSet.Add(window.Id) || window.Tabs == null;
					if (!flag)
					{
						int count = window.Tabs.Count;
						bool flag2 = ((count < 1 || count > 100) ? true : false);
						flag = flag2;
					}
					if (flag || window.ActiveIndex < 0 || window.ActiveIndex >= window.Tabs.Count)
					{
						return null;
					}
					List<string> list2 = new List<string>(window.Tabs.Count);
					foreach (string tab in window.Tabs)
					{
						string text = BrowserSessionStore.NormalizeUrl(tab);
						if (tab != null && text == null)
						{
							return null;
						}
						list2.Add(text);
					}
					list.Add(new Window(window.Id, new BrowserSessionStore.Snapshot(list2.AsReadOnly(), window.ActiveIndex)));
				}
				if (contract.ActiveWindowId != null && !hashSet.Contains(contract.ActiveWindowId))
				{
					return null;
				}
				return new Snapshot(list.AsReadOnly(), contract.ActiveWindowId);
			}
			catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is ArgumentException) ? 1 : 0) != 0)
			{
				return null;
			}
		}
	}

	internal static bool SaveWindow(string dataRoot, string id, IReadOnlyList<string?> urls, int activeIndex, bool makeActive)
	{
		string id2 = id;
		Guid result;
		bool flag = !Guid.TryParseExact(id2, "N", out result);
		bool flag2;
		if (!flag)
		{
			int count = urls.Count;
			flag2 = ((count < 1 || count > 100) ? true : false);
			flag = flag2;
		}
		if (flag || activeIndex < 0 || activeIndex >= urls.Count)
		{
			return false;
		}
		List<string> list = NormalizeTabs(urls);
		if (list == null)
		{
			return false;
		}
		lock (Gate)
		{
			Snapshot snapshot = Load(dataRoot);
			List<Window> list2 = snapshot?.Windows.ToList() ?? new List<Window>();
			int num = list2.FindIndex((Window item) => item.Id == id2);
			Window window = new Window(id2, new BrowserSessionStore.Snapshot(list.AsReadOnly(), activeIndex));
			if (num >= 0)
			{
				list2[num] = window;
				goto IL_00f3;
			}
			if (list2.Count < 20)
			{
				list2.Add(window);
				goto IL_00f3;
			}
			flag2 = false;
			goto end_IL_006b;
			IL_00f3:
			flag2 = Write(dataRoot, list2, makeActive ? id2 : snapshot?.ActiveWindowId);
			end_IL_006b:;
		}
		return flag2;
	}

	internal static bool RemoveWindow(string dataRoot, string id)
	{
		string id2 = id;
		lock (Gate)
		{
			Snapshot snapshot = Load(dataRoot);
			List<Window> list = snapshot?.Windows.Where((Window item) => item.Id != id2).ToList() ?? new List<Window>();
			string activeWindowId = ((!(snapshot?.ActiveWindowId == id2)) ? snapshot?.ActiveWindowId : list.LastOrDefault()?.Id);
			return Write(dataRoot, list, activeWindowId);
		}
	}

	internal static bool SetActiveWindow(string dataRoot, string id)
	{
		string id2 = id;
		lock (Gate)
		{
			Snapshot snapshot = Load(dataRoot);
			if ((object)snapshot == null || !snapshot.Windows.Any((Window item) => item.Id == id2))
			{
				return false;
			}
			return Write(dataRoot, snapshot.Windows.ToList(), id2);
		}
	}

	internal static bool Save(string dataRoot, IReadOnlyList<Window> windows, string? activeWindowId)
	{
		string activeWindowId2 = activeWindowId;
		if (windows.Count > 20 || windows.Any(delegate(Window item)
		{
			Guid result;
			bool flag = (object)item == null || !Guid.TryParseExact(item.Id, "N", out result);
			if (!flag)
			{
				int count = item.Session.Tabs.Count;
				bool flag2 = ((count < 1 || count > 100) ? true : false);
				flag = flag2;
			}
			return flag || item.Session.ActiveIndex < 0 || item.Session.ActiveIndex >= item.Session.Tabs.Count;
		}) || (activeWindowId2 != null && !windows.Any((Window item) => item.Id == activeWindowId2)))
		{
			return false;
		}
		foreach (Window window in windows)
		{
			if (NormalizeTabs(window.Session.Tabs) == null)
			{
				return false;
			}
		}
		lock (Gate)
		{
			return Write(dataRoot, windows.ToList(), activeWindowId2);
		}
	}

	private static List<string?>? NormalizeTabs(IReadOnlyList<string?> urls)
	{
		List<string> list = new List<string>(urls.Count);
		foreach (string url in urls)
		{
			string text = BrowserSessionStore.NormalizeUrl(url);
			if (url != null && text == null)
			{
				return null;
			}
			list.Add(text);
		}
		return list;
	}

	private static bool Write(string dataRoot, List<Window> windows, string? activeWindowId)
	{
		string activeWindowId2 = activeWindowId;
		if (windows.Count > 20 || (activeWindowId2 != null && !windows.Any((Window item) => item.Id == activeWindowId2)))
		{
			return false;
		}
		string path = GetPath(dataRoot);
		string directoryName = Path.GetDirectoryName(path);
		string text = path + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			string fullPath = Path.GetFullPath(dataRoot);
			if (Directory.Exists(fullPath) && (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
			{
				return false;
			}
			Directory.CreateDirectory(fullPath);
			Directory.CreateDirectory(directoryName);
			if ((File.GetAttributes(directoryName) & FileAttributes.ReparsePoint) != 0 || (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
			{
				return false;
			}
			byte[] array = JsonSerializer.SerializeToUtf8Bytes(new Contract
			{
				Version = 1,
				ActiveWindowId = activeWindowId2,
				Windows = windows.Select((Window item) => new WindowContract
				{
					Id = item.Id,
					ActiveIndex = item.Session.ActiveIndex,
					Tabs = item.Session.Tabs.ToList()
				}).ToList()
			}, new JsonSerializerOptions
			{
				WriteIndented = true
			});
			if (array.Length > 4194304)
			{
				return false;
			}
			using (FileStream fileStream = new FileStream(text, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
			{
				fileStream.Write(array);
				fileStream.Flush(flushToDisk: true);
			}
			File.Move(text, path, overwrite: true);
			return true;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			try
			{
				if (File.Exists(text))
				{
					File.Delete(text);
				}
			}
			catch (IOException)
			{
			}
			return false;
		}
	}
}
