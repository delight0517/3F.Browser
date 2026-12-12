using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace _3F.Browser.Modules.FocusFense;

internal static class FocusFenseResultFilter
{
	private sealed record FilterModule(string Version, Version ParsedVersion, string Sha256, string Template);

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

	internal const string DisableScript = "(() => { const s=window.__3fFocusFenseResultFilter; if(s?.dispose) s.dispose(); for(const n of document.querySelectorAll('[data-3f-focusfense-hidden=\"1\"]')) { try { const b=JSON.parse(n.getAttribute('data-3f-focusfense-before')||'[]'); if(b[0]) n.style.setProperty('display',b[0],b[1]); else n.style.removeProperty('display'); } catch(_) {} n.removeAttribute('data-3f-focusfense-hidden'); n.removeAttribute('data-3f-focusfense-before'); } document.querySelectorAll('[data-3f-youtube-stat-exempt=\"1\"]').forEach(n=>n.removeAttribute('data-3f-youtube-stat-exempt')); document.getElementById('threef-youtube-stat-exempt-style')?.remove(); delete window.__3fSetYoutubeBudgetVisibility; delete window.__3fFocusFenseResultFilter; })();";

	private const string ModuleId = "3f.focusfense.result-filter";

	private const int ApiVersion = 1;

	private const string PayloadToken = "__3F_FOCUSFENSE_CONFIG_JSON__";

	private static readonly object Gate = new object();

	private static FilterModule? _active;

	private static FilterModule? _previous;

	internal static string ModulePath => Path.Combine(AppContext.BaseDirectory, "Modules", "FocusFense", "PageModules");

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
			FilterModule filterModule = ReadCandidate(ModulePath);
			lock (Gate)
			{
				if ((object)_active != null)
				{
					int num = filterModule.ParsedVersion.CompareTo(_active.ParsedVersion);
					if (num < 0)
					{
						status = "stale module " + filterModule.Version + " < " + _active.Version;
						return false;
					}
					if (num == 0)
					{
						if (!string.Equals(filterModule.Sha256, _active.Sha256, StringComparison.Ordinal))
						{
							status = "same-version module hash changed";
							return false;
						}
						status = "module unchanged";
						return true;
					}
				}
				_previous = _active;
				_active = filterModule;
			}
			status = "loaded " + filterModule.Version + " sha256=" + filterModule.Sha256;
			FocusFenseResultFilter.ModuleReloaded?.Invoke();
			return true;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidDataException || ex is ArgumentException || ex is FormatException) ? 1 : 0) != 0)
		{
			status = "module rejected (" + ex.GetType().Name + ")";
			return false;
		}
	}

	internal static bool RollbackLast(out string status, bool notify = true)
	{
		lock (Gate)
		{
			if ((object)_previous == null)
			{
				status = "no previous module";
				return false;
			}
			FilterModule? previous = _previous;
			FilterModule active = _active;
			_active = previous;
			_previous = active;
			status = "rolled back to " + _active.Version + " sha256=" + _active.Sha256;
		}
		if (notify)
		{
			FocusFenseResultFilter.ModuleReloaded?.Invoke();
		}
		return true;
	}

	internal static string CreateScript(string payloadJson)
	{
		FilterModule filterModule;
		lock (Gate)
		{
			filterModule = _active ?? (_active = ReadCandidate(ModulePath));
		}
		JsonObject obj = JsonNode.Parse(payloadJson)?.AsObject() ?? throw new InvalidDataException("FocusFense filter payload must be a JSON object.");
		obj["moduleVersion"] = filterModule.Version;
		obj["moduleSha256"] = filterModule.Sha256;
		string newValue = JsonSerializer.Serialize(JsonSerializer.Serialize(obj));
		return YoutubeTitleKeywordMatcher.JavaScriptSource + Environment.NewLine + filterModule.Template.Replace("__3F_FOCUSFENSE_CONFIG_JSON__", newValue, StringComparison.Ordinal);
	}

	private static FilterModule ReadCandidate(string directory)
	{
		RejectLink(directory);
		string path = Path.Combine(directory, "module.json");
		string text = Path.Combine(directory, "result-filter.js");
		RejectLink(path);
		RejectLink(text);
		ModuleManifest moduleManifest = JsonSerializer.Deserialize<ModuleManifest>(File.ReadAllBytes(path)) ?? throw new InvalidDataException("Filter module manifest is empty.");
		if (moduleManifest.ModuleId != "3f.focusfense.result-filter" || moduleManifest.ApiVersion != 1 || !Regex.IsMatch(moduleManifest.Version ?? "", "^\\d+\\.\\d+\\.\\d+$") || !Regex.IsMatch(moduleManifest.Sha256 ?? "", "^[0-9a-f]{64}$", RegexOptions.IgnoreCase))
		{
			throw new InvalidDataException("Filter module identity, API, or version is unsupported.");
		}
		long length = new FileInfo(text).Length;
		if ((length <= 0 || length > 131072) ? true : false)
		{
			throw new InvalidDataException("Filter module size is outside limits.");
		}
		byte[] array = File.ReadAllBytes(text);
		string text2 = Convert.ToHexString(SHA256.HashData(array)).ToLowerInvariant();
		if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(text2), Convert.FromHexString(moduleManifest.Sha256 ?? "")))
		{
			throw new InvalidDataException("Filter module hash does not match its manifest.");
		}
		string @string = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(array);
		if (@string.CountOccurrences("__3F_FOCUSFENSE_CONFIG_JSON__") != 1 || @string.Contains("eval(", StringComparison.Ordinal))
		{
			throw new InvalidDataException("Filter module template contract failed validation.");
		}
		return new FilterModule(moduleManifest.Version, Version.Parse(moduleManifest.Version), text2, @string);
	}

	private static void RejectLink(string path)
	{
		FileSystemInfo fileSystemInfo = (Directory.Exists(path) ? ((FileSystemInfo)new DirectoryInfo(path)) : ((FileSystemInfo)new FileInfo(path)));
		if (!fileSystemInfo.Exists || (fileSystemInfo.Attributes & FileAttributes.ReparsePoint) != 0)
		{
			throw new InvalidDataException("Filter module paths must be existing regular files/directories.");
		}
	}

	private static int CountOccurrences(this string value, string token)
	{
		return value.Split(token).Length - 1;
	}
}
