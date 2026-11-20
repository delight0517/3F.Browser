using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace _3F.Browser.Modules.BrowserShell;

internal static class BrowserTabIntentModule
{
	private sealed record Candidate(string Version, Version ParsedVersion, string Sha256, string Template);

	private sealed class ModuleManifest
	{
		[JsonPropertyName("moduleId")]
		public string? ModuleId { get; set; }

		[JsonPropertyName("apiVersion")]
		public int ApiVersion { get; set; }

		[JsonPropertyName("version")]
		public string? Version { get; set; }

		[JsonPropertyName("sha256")]
		public string? Sha256 { get; set; }
	}

	private const string ModuleId = "3f.browser.tab-intent";

	private const int ApiVersion = 1;

	private const string VersionToken = "__3F_TAB_INTENT_VERSION__";

	private const string HashToken = "__3F_TAB_INTENT_SHA256__";

	private static readonly object Gate = new object();

	private static Candidate? _active;

	private static Candidate? _previous;

	internal const string BackgroundTargetPrefix = "__3f_background_tab_";

	internal static string ModulePath => Path.Combine(AppContext.BaseDirectory, "Modules", "BrowserShell", "PageModules");

	internal static string LoadedVersion
	{
		get
		{
			lock (Gate)
			{
				return _active?.Version ?? "unloaded";
			}
		}
	}

	internal static string LoadedHash
	{
		get
		{
			lock (Gate)
			{
				return _active?.Sha256 ?? "unloaded";
			}
		}
	}

	internal static event Action? ModuleReloaded;

	internal static bool TryReload(out string status)
	{
		try
		{
			Candidate candidate = ReadCandidate(ModulePath);
			lock (Gate)
			{
				if ((object)_active != null)
				{
					int num = candidate.ParsedVersion.CompareTo(_active.ParsedVersion);
					if (num < 0)
					{
						status = "stale module " + candidate.Version + " < " + _active.Version;
						return false;
					}
					if (num == 0)
					{
						if (!string.Equals(candidate.Sha256, _active.Sha256, StringComparison.Ordinal))
						{
							status = "same-version module hash changed";
							return false;
						}
						status = "module unchanged";
						return true;
					}
				}
				_previous = _active;
				_active = candidate;
			}
			status = "loaded " + candidate.Version + " sha256=" + candidate.Sha256;
			BrowserTabIntentModule.ModuleReloaded?.Invoke();
			return true;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidDataException || ex is ArgumentException || ex is FormatException) ? 1 : 0) != 0)
		{
			status = "module rejected (" + ex.GetType().Name + ")";
			return false;
		}
	}

	internal static bool RollbackLast(out string status)
	{
		lock (Gate)
		{
			if ((object)_previous == null)
			{
				status = "no previous module";
				return false;
			}
			Candidate? previous = _previous;
			Candidate active = _active;
			_active = previous;
			_previous = active;
			status = "rolled back to " + _active.Version + " sha256=" + _active.Sha256;
		}
		BrowserTabIntentModule.ModuleReloaded?.Invoke();
		return true;
	}

	internal static string CreateScript()
	{
		Candidate candidate;
		lock (Gate)
		{
			candidate = _active ?? (_active = ReadCandidate(ModulePath));
		}
		return candidate.Template.Replace("__3F_TAB_INTENT_VERSION__", candidate.Version, StringComparison.Ordinal).Replace("__3F_TAB_INTENT_SHA256__", candidate.Sha256, StringComparison.Ordinal);
	}

	private static Candidate ReadCandidate(string directory)
	{
		RejectLink(directory);
		string path = Path.Combine(directory, "module.json");
		string text = Path.Combine(directory, "middle-click.js");
		RejectLink(path);
		RejectLink(text);
		ModuleManifest moduleManifest = JsonSerializer.Deserialize<ModuleManifest>(File.ReadAllBytes(path)) ?? throw new InvalidDataException("Tab-intent module manifest is empty.");
		if (moduleManifest.ModuleId != "3f.browser.tab-intent" || moduleManifest.ApiVersion != 1 || !Regex.IsMatch(moduleManifest.Version ?? "", "^\\d+\\.\\d+\\.\\d+$") || !Regex.IsMatch(moduleManifest.Sha256 ?? "", "^[0-9a-f]{64}$", RegexOptions.IgnoreCase))
		{
			throw new InvalidDataException("Tab-intent module identity, API, or version is unsupported.");
		}
		long length = new FileInfo(text).Length;
		if ((length <= 0 || length > 65536) ? true : false)
		{
			throw new InvalidDataException("Tab-intent module size is outside limits.");
		}
		byte[] array = File.ReadAllBytes(text);
		string text2 = Convert.ToHexString(SHA256.HashData(array)).ToLowerInvariant();
		if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(text2), Convert.FromHexString(moduleManifest.Sha256 ?? "")))
		{
			throw new InvalidDataException("Tab-intent module hash does not match its manifest.");
		}
		string @string = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(array);
		if (@string.CountOccurrences("__3F_TAB_INTENT_VERSION__") != 1 || @string.CountOccurrences("__3F_TAB_INTENT_SHA256__") != 1 || @string.Contains("eval(", StringComparison.Ordinal))
		{
			throw new InvalidDataException("Tab-intent module template contract failed validation.");
		}
		return new Candidate(moduleManifest.Version, Version.Parse(moduleManifest.Version), text2, @string);
	}

	private static void RejectLink(string path)
	{
		FileSystemInfo fileSystemInfo = (Directory.Exists(path) ? ((FileSystemInfo)new DirectoryInfo(path)) : ((FileSystemInfo)new FileInfo(path)));
		if (!fileSystemInfo.Exists || (fileSystemInfo.Attributes & FileAttributes.ReparsePoint) != 0)
		{
			throw new InvalidDataException("Tab-intent module paths must be existing regular files/directories.");
		}
	}

	private static int CountOccurrences(this string value, string token)
	{
		return value.Split(token).Length - 1;
	}
}
