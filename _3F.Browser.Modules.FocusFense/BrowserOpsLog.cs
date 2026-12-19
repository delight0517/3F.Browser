using System;
using System.IO;
using System.Text.RegularExpressions;

namespace _3F.Browser.Modules.FocusFense;

/// <summary>Always-on operational log. URLs are reduced to scheme and host; one rotated backup is kept.</summary>
internal static class BrowserOpsLog
{
	private const long MaximumBytes = 1024 * 1024;

	private const int MaximumLineLength = 600;

	private static readonly object Gate = new object();

	private static readonly Regex UrlPattern = new Regex("(?<scheme>[a-z][a-z0-9+.-]*)://(?<authority>[^\\s/?#\"']*)[^\\s\"']*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static string? _path;

	internal static void Initialize(string dataRoot)
	{
		_path = Path.Combine(dataRoot, "Logs", "ops.log");
	}

	internal static string Sanitize(string message)
	{
		string text = UrlPattern.Replace(message ?? "", delegate(Match match)
		{
			string authority = match.Groups["authority"].Value;
			return match.Groups["scheme"].Value + "://" + authority.Substring(authority.LastIndexOf('@') + 1);
		});
		text = text.Replace('\r', ' ').Replace('\n', ' ');
		return text.Length > MaximumLineLength ? text.Substring(0, MaximumLineLength) : text;
	}

	internal static void Write(string message)
	{
		string? path = _path;
		if (path == null)
		{
			return;
		}
		try
		{
			lock (Gate)
			{
				Directory.CreateDirectory(Path.GetDirectoryName(path)!);
				FileInfo info = new FileInfo(path);
				if (info.Exists && info.Length > MaximumBytes)
				{
					File.Move(path, path + ".1", overwrite: true);
				}
				File.AppendAllText(path, $"{DateTimeOffset.Now:O} pid={Environment.ProcessId} {Sanitize(message)}{Environment.NewLine}");
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}
}
