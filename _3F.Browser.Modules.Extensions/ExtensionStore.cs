using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace _3F.Browser.Modules.Extensions;

internal static class ExtensionStore
{
	private const int MaxFiles = 5000;

	private const long MaxBytes = 209715200L;

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	public static string Root(string dataRoot)
	{
		return Path.GetFullPath(Path.Combine(dataRoot, "Extensions"));
	}

	private static string IndexPath(string dataRoot)
	{
		return Path.Combine(Root(dataRoot), "installed.json");
	}

	public static IReadOnlyList<ExtensionRegistration> ReadInstalled(string dataRoot)
	{
		string root = Root(dataRoot);
		string path = IndexPath(dataRoot);
		if (!File.Exists(path))
		{
			return Array.Empty<ExtensionRegistration>();
		}
		try
		{
			return (JsonSerializer.Deserialize<List<ExtensionRegistration>>(File.ReadAllBytes(path)) ?? new List<ExtensionRegistration>()).Where((ExtensionRegistration entry) => IsValidInstalled(root, entry)).ToArray();
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			return Array.Empty<ExtensionRegistration>();
		}
	}

	public static IReadOnlyList<string> LoadPaths(string dataRoot)
	{
		string root = Root(dataRoot);
		return (from entry in ReadInstalled(dataRoot)
			select Path.GetFullPath(Path.Combine(root, entry.RelativePath))).ToArray();
	}

	public static ExtensionCandidate Inspect(string sourcePath)
	{
		string fullPath = Path.GetFullPath(sourcePath);
		if (!Directory.Exists(fullPath))
		{
			throw new DirectoryNotFoundException("확장 폴더를 찾을 수 없습니다.");
		}
		string text = Path.Combine(fullPath, "manifest.json");
		RejectReparsePoint(text);
		FileInfo fileInfo = new FileInfo(text);
		if (!fileInfo.Exists || fileInfo.Length > 1000000)
		{
			throw new InvalidDataException("manifest.json이 없거나 너무 큽니다.");
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllBytes(text));
		JsonElement rootElement = jsonDocument.RootElement;
		JsonElement value;
		int value2;
		int num = ((rootElement.TryGetProperty("manifest_version", out value) && value.TryGetInt32(out value2)) ? value2 : 0);
		string text2 = ReadString(rootElement, "name", 120);
		string text3 = ReadString(rootElement, "version", 40);
		bool flag = (uint)(num - 2) <= 1u;
		if (!flag || text2.Length == 0 || text3.Length == 0)
		{
			throw new InvalidDataException("Manifest v2/v3, 이름, 버전이 필요합니다.");
		}
		List<FileInfo> files = EnumerateSafeFiles(fullPath);
		ValidateLimits(files);
		return new ExtensionCandidate(text2, text3, num, HashTree(fullPath, files), ReadArray(rootElement, "permissions"), ReadArray(rootElement, "host_permissions"));
	}

	public static ExtensionRegistration Add(string dataRoot, string sourcePath, ExtensionCandidate candidate)
	{
		string text = Root(dataRoot);
		Directory.CreateDirectory(text);
		RejectReparsePoint(text);
		string fullPath = Path.GetFullPath(sourcePath);
		List<FileInfo> list = EnumerateSafeFiles(fullPath);
		ValidateLimits(list);
		if (!string.Equals(HashTree(fullPath, list), candidate.SourceHash, StringComparison.OrdinalIgnoreCase))
		{
			throw new IOException("확장 폴더가 검토 후 변경되었습니다. 다시 검토하세요.");
		}
		string id = candidate.SourceHash.Substring(0, 24);
		string fullPath2 = Path.GetFullPath(Path.Combine(text, id));
		EnsureWithin(text, fullPath2);
		if (Directory.Exists(fullPath2))
		{
			List<FileInfo> files = EnumerateSafeFiles(fullPath2);
			ValidateLimits(files);
			if (!string.Equals(HashTree(fullPath2, files), candidate.SourceHash, StringComparison.OrdinalIgnoreCase))
			{
				throw new IOException("An existing 3F extension copy failed its integrity check; remove it before re-adding.");
			}
		}
		else
		{
			if (File.Exists(fullPath2))
			{
				throw new IOException("The extension destination is occupied by a file.");
			}
			string text2 = Path.Combine(text, id + ".staging-" + Guid.NewGuid().ToString("N"));
			try
			{
				Directory.CreateDirectory(text2);
				foreach (FileInfo item in list)
				{
					string text3 = Path.Combine(text2, Path.GetRelativePath(fullPath, item.FullName));
					Directory.CreateDirectory(Path.GetDirectoryName(text3));
					item.CopyTo(text3, overwrite: false);
				}
				Directory.Move(text2, fullPath2);
			}
			finally
			{
				if (Directory.Exists(text2))
				{
					Directory.Delete(text2, recursive: true);
				}
			}
		}
		ExtensionRegistration extensionRegistration = new ExtensionRegistration(id, candidate.Name, candidate.Version, candidate.ManifestVersion, id, candidate.SourceHash);
		List<ExtensionRegistration> entries = (from x in ReadInstalled(dataRoot)
			where x.Id != id
			select x).Append(extensionRegistration).ToList();
		SaveIndex(dataRoot, entries);
		return extensionRegistration;
	}

	public static void Remove(string dataRoot, string id)
	{
		string id2 = id;
		List<ExtensionRegistration> entries = (from entry in ReadInstalled(dataRoot)
			where !string.Equals(entry.Id, id2, StringComparison.Ordinal)
			select entry).ToList();
		SaveIndex(dataRoot, entries);
	}

	private static bool IsValidInstalled(string root, ExtensionRegistration entry)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(entry.RelativePath) || Path.IsPathRooted(entry.RelativePath))
			{
				return false;
			}
			string fullPath = Path.GetFullPath(Path.Combine(root, entry.RelativePath));
			EnsureWithin(root, fullPath);
			if (!Directory.Exists(fullPath) || !File.Exists(Path.Combine(fullPath, "manifest.json")))
			{
				return false;
			}
			List<FileInfo> files = EnumerateSafeFiles(fullPath);
			ValidateLimits(files);
			return string.Equals(HashTree(fullPath, files), entry.Sha256, StringComparison.OrdinalIgnoreCase);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			return false;
		}
	}

	private static void SaveIndex(string dataRoot, List<ExtensionRegistration> entries)
	{
		Directory.CreateDirectory(Root(dataRoot));
		string text = IndexPath(dataRoot);
		string text2 = text + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			File.WriteAllText(text2, JsonSerializer.Serialize(entries, JsonOptions), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			File.Move(text2, text, overwrite: true);
		}
		finally
		{
			if (File.Exists(text2))
			{
				File.Delete(text2);
			}
		}
	}

	private static List<FileInfo> EnumerateSafeFiles(string root)
	{
		List<FileInfo> list = new List<FileInfo>();
		Stack<DirectoryInfo> stack = new Stack<DirectoryInfo>();
		DirectoryInfo directoryInfo = new DirectoryInfo(root);
		RejectReparsePoint(directoryInfo.FullName);
		stack.Push(directoryInfo);
		while (stack.Count > 0)
		{
			foreach (FileSystemInfo item in stack.Pop().EnumerateFileSystemInfos())
			{
				if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
				{
					throw new InvalidDataException("링크/재분석 지점이 있는 확장 폴더는 허용하지 않습니다.");
				}
				if ((item.Attributes & FileAttributes.Directory) != 0)
				{
					stack.Push((DirectoryInfo)item);
				}
				else
				{
					list.Add((FileInfo)item);
				}
				if (list.Count > 5000)
				{
					throw new InvalidDataException("확장 파일 수 제한을 초과합니다.");
				}
			}
		}
		return list;
	}

	private static void ValidateLimits(List<FileInfo> files)
	{
		if (files.Count > 5000 || files.Sum((FileInfo file) => file.Length) > 209715200)
		{
			throw new InvalidDataException("확장 크기 제한(파일 5,000개 / 200 MB)을 초과합니다.");
		}
	}

	private static string HashTree(string root, List<FileInfo> files)
	{
		string root2 = root;
		using IncrementalHash incrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		foreach (FileInfo item in files.OrderBy<FileInfo, string>((FileInfo file) => Path.GetRelativePath(root2, file.FullName), StringComparer.OrdinalIgnoreCase))
		{
			string text = Path.GetRelativePath(root2, item.FullName).Replace('\\', '/');
			incrementalHash.AppendData(Encoding.UTF8.GetBytes(text + "\0"));
			using FileStream source = item.OpenRead();
			incrementalHash.AppendData(SHA256.HashData(source));
		}
		return Convert.ToHexString(incrementalHash.GetHashAndReset()).ToLowerInvariant();
	}

	private static string ReadString(JsonElement json, string key, int max)
	{
		if (!json.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String || (value.GetString()?.Trim().Length ?? (max + 1)) > max)
		{
			return "";
		}
		return value.GetString().Trim();
	}

	private static IReadOnlyList<string> ReadArray(JsonElement json, string key)
	{
		if (!json.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Array)
		{
			return Array.Empty<string>();
		}
		return (from x in value.EnumerateArray()
			where x.ValueKind == JsonValueKind.String
			select x.GetString() ?? "" into x
			where x.Length <= 160
			select x).Take(80).ToArray();
	}

	private static void RejectReparsePoint(string path)
	{
		FileSystemInfo fileSystemInfo = (Directory.Exists(path) ? ((FileSystemInfo)new DirectoryInfo(path)) : ((FileSystemInfo)new FileInfo(path)));
		if (!fileSystemInfo.Exists || (fileSystemInfo.Attributes & FileAttributes.ReparsePoint) != 0)
		{
			throw new InvalidDataException("확장 경로는 일반 파일과 폴더만 허용합니다.");
		}
	}

	private static void EnsureWithin(string root, string path)
	{
		ReadOnlySpan<char> readOnlySpan = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
		char reference = Path.DirectorySeparatorChar;
		string value = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
		if (!Path.GetFullPath(path).StartsWith(value, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("확장 경로가 3F 저장소 밖을 가리킵니다.");
		}
	}
}
