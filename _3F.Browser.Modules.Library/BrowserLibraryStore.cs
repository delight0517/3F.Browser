using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace _3F.Browser.Modules.Library;

internal sealed class BrowserLibraryStore
{
	private readonly string _historyPath;

	private readonly string _bookmarksPath;

	private readonly object _gate = new object();

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	public BrowserLibraryStore(string dataRoot)
	{
		string path = Path.Combine(Path.GetFullPath(dataRoot), "Library");
		_historyPath = Path.Combine(path, "history.json");
		_bookmarksPath = Path.Combine(path, "bookmarks.json");
	}

	public IReadOnlyList<HistoryEntry> LoadHistory()
	{
		lock (_gate)
		{
			return (from item in Read<HistoryEntry>(_historyPath)
				orderby item.VisitedAt descending
				select item).ToArray();
		}
	}

	public IReadOnlyList<BookmarkEntry> LoadBookmarks()
	{
		lock (_gate)
		{
			return Read<BookmarkEntry>(_bookmarksPath).OrderBy<BookmarkEntry, string>((BookmarkEntry item) => item.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
		}
	}

	public void RecordVisit(string? title, string? url)
	{
		if (!TryNormalizeWebUrl(url, out string normalized))
		{
			return;
		}
		lock (_gate)
		{
			List<HistoryEntry> list = Read<HistoryEntry>(_historyPath);
			DateTimeOffset utcNow = DateTimeOffset.UtcNow;
			if (list.Count > 0)
			{
				if (list[list.Count - 1].Url.Equals(normalized, StringComparison.OrdinalIgnoreCase))
				{
					if (utcNow - list[list.Count - 1].VisitedAt < TimeSpan.FromSeconds(5.0))
					{
						return;
					}
				}
			}
			list.Add(new HistoryEntry(CleanTitle(title, normalized), normalized, utcNow));
			Write(_historyPath, list.OrderByDescending((HistoryEntry item) => item.VisitedAt).Take(2000).Reverse()
				.ToList());
		}
	}

	public void AddBookmark(string? title, string? url)
	{
		if (!TryNormalizeWebUrl(url, out string normalized))
		{
			return;
		}
		lock (_gate)
		{
			List<BookmarkEntry> list = Read<BookmarkEntry>(_bookmarksPath);
			if (!list.Any((BookmarkEntry item) => item.Url.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
			{
				list.Add(new BookmarkEntry(CleanTitle(title, normalized), normalized, DateTimeOffset.UtcNow));
				Write(_bookmarksPath, list);
			}
		}
	}

	public void RemoveHistory(string url)
	{
		string url2 = url;
		lock (_gate)
		{
			Write(_historyPath, (from item in Read<HistoryEntry>(_historyPath)
				where !string.Equals(item.Url, url2, StringComparison.OrdinalIgnoreCase)
				select item).ToList());
		}
	}

	public void ClearHistory()
	{
		lock (_gate)
		{
			Write(_historyPath, new List<HistoryEntry>());
		}
	}

	public void RemoveBookmark(string url)
	{
		string url2 = url;
		lock (_gate)
		{
			Write(_bookmarksPath, (from item in Read<BookmarkEntry>(_bookmarksPath)
				where item.Url != url2
				select item).ToList());
		}
	}

	private static List<T> Read<T>(string path)
	{
		if (!File.Exists(path))
		{
			return new List<T>();
		}
		try
		{
			return JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path)) ?? new List<T>();
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? 1 : 0) != 0)
		{
			return new List<T>();
		}
	}

	private static void Write<T>(string path, List<T> values)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path));
		string text = path + ".tmp";
		File.WriteAllText(text, JsonSerializer.Serialize(values, JsonOptions));
		File.Move(text, path, overwrite: true);
	}

	private static bool TryNormalizeWebUrl(string? value, out string normalized)
	{
		normalized = string.Empty;
		Uri result;
		bool flag = !Uri.TryCreate(value, UriKind.Absolute, out result);
		if (!flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = !flag2;
		}
		if (flag)
		{
			return false;
		}
		Uri uri = new UriBuilder(result)
		{
			UserName = string.Empty,
			Password = string.Empty,
			Fragment = string.Empty
		}.Uri;
		normalized = uri.GetLeftPart(UriPartial.Path) + uri.Query;
		return normalized.Length <= 4096;
	}

	private static string CleanTitle(string? title, string url)
	{
		string text = (title ?? string.Empty).Trim();
		int length = text.Length;
		if (length <= 0 || length > 300)
		{
			return url;
		}
		return text;
	}
}
