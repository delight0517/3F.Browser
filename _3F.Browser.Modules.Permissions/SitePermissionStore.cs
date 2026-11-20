using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _3F.Browser.Modules.Permissions;

internal sealed class SitePermissionStore
{
	private sealed record PermissionsFile(int SchemaVersion, string ModuleId, int ApiVersion, List<SitePermissionEntry> Entries);

	internal const string ModuleId = "3f.site-permissions";

	internal const int ApiVersion = 1;

	private const int SchemaVersion = 1;

	private const int MaximumEntries = 500;

	private static readonly ConcurrentDictionary<string, object> PathGates = new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true,
		Converters = { (JsonConverter)new JsonStringEnumConverter() }
	};

	private readonly string _path;

	private readonly object _gate;

	private bool _loadInvalid;

	public bool IsReadable
	{
		get
		{
			lock (_gate)
			{
				Load();
				return !_loadInvalid;
			}
		}
	}

	public SitePermissionStore(string dataRoot)
	{
		_path = Path.Combine(Path.GetFullPath(dataRoot), "Permissions", "site-permissions.v1.json");
		_gate = PathGates.GetOrAdd(_path, (string _) => new object());
	}

	public IReadOnlyList<SitePermissionEntry> List()
	{
		lock (_gate)
		{
			return Load().Entries.OrderBy<SitePermissionEntry, string>((SitePermissionEntry x) => x.Origin, StringComparer.OrdinalIgnoreCase).ThenBy<SitePermissionEntry, string>((SitePermissionEntry x) => x.Permission, StringComparer.Ordinal).ToArray();
		}
	}

	public SitePermissionChoice? Resolve(string origin, IReadOnlyCollection<string> permissions)
	{
		if (!TryNormalizeOrigin(origin, out string normalized) || permissions.Count == 0)
		{
			return null;
		}
		lock (_gate)
		{
			List<SitePermissionEntry> entries = Load().Entries;
			if (_loadInvalid)
			{
				return null;
			}
			SitePermissionChoice? sitePermissionChoice = null;
			foreach (string permission in permissions)
			{
				if (!IsPermissionKey(permission))
				{
					return null;
				}
				SitePermissionEntry sitePermissionEntry = entries.FirstOrDefault((SitePermissionEntry x) => x.Origin.Equals(normalized, StringComparison.OrdinalIgnoreCase) && x.Permission.Equals(permission, StringComparison.Ordinal));
				if ((object)sitePermissionEntry == null)
				{
					return null;
				}
				if (sitePermissionChoice.HasValue && sitePermissionChoice != sitePermissionEntry.Choice)
				{
					return SitePermissionChoice.Block;
				}
				sitePermissionChoice = sitePermissionEntry.Choice;
			}
			return sitePermissionChoice;
		}
	}

	public bool Save(string origin, IReadOnlyCollection<string> permissions, SitePermissionChoice choice)
	{
		if (!TryNormalizeOrigin(origin, out string normalized) || permissions.Count == 0 || permissions.Any((string x) => !IsPermissionKey(x)))
		{
			return false;
		}
		lock (_gate)
		{
			PermissionsFile permissionsFile = Load();
			if (_loadInvalid)
			{
				return false;
			}
			HashSet<string> keys = permissions.ToHashSet<string>(StringComparer.Ordinal);
			List<SitePermissionEntry> list = permissionsFile.Entries.Where((SitePermissionEntry x) => !x.Origin.Equals(normalized, StringComparison.OrdinalIgnoreCase) || !keys.Contains(x.Permission)).ToList();
			if (list.Count + keys.Count > 500)
			{
				return false;
			}
			DateTimeOffset now = DateTimeOffset.UtcNow;
			list.AddRange(keys.Select((string permission) => new SitePermissionEntry(normalized, permission, choice, now)));
			return TryWrite(new PermissionsFile(1, "3f.site-permissions", 1, list));
		}
	}

	public bool Remove(string origin, string permission)
	{
		string permission2 = permission;
		if (!TryNormalizeOrigin(origin, out string normalized) || !IsPermissionKey(permission2))
		{
			return false;
		}
		lock (_gate)
		{
			PermissionsFile permissionsFile = Load();
			if (_loadInvalid)
			{
				return false;
			}
			List<SitePermissionEntry> list = permissionsFile.Entries.Where((SitePermissionEntry x) => !x.Origin.Equals(normalized, StringComparison.OrdinalIgnoreCase) || !x.Permission.Equals(permission2, StringComparison.Ordinal)).ToList();
			return list.Count == permissionsFile.Entries.Count || TryWrite(new PermissionsFile(1, "3f.site-permissions", 1, list));
		}
	}

	public bool Clear()
	{
		lock (_gate)
		{
			bool num = TryWrite(new PermissionsFile(1, "3f.site-permissions", 1, new List<SitePermissionEntry>()));
			if (num)
			{
				_loadInvalid = false;
			}
			return num;
		}
	}

	public static bool TryNormalizeOrigin(string? value, out string origin)
	{
		origin = string.Empty;
		Uri result = default(Uri);
		bool flag = string.IsNullOrWhiteSpace(value) || value.Length > 2048 || !Uri.TryCreate(value, UriKind.Absolute, out result);
		if (!flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = !flag2;
		}
		if (flag || string.IsNullOrWhiteSpace(result.IdnHost) || !string.IsNullOrEmpty(result.UserInfo) || result.AbsolutePath != "/" || !string.IsNullOrEmpty(result.Query) || !string.IsNullOrEmpty(result.Fragment))
		{
			return false;
		}
		try
		{
			origin = result.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
		}
		catch (UriFormatException)
		{
			return false;
		}
		return origin.Length <= 512;
	}

	internal static bool IsPermissionKey(string? key)
	{
		if (key != null)
		{
			int length = key.Length;
			if (length > 0 && length <= 64)
			{
				return key.All(delegate(char ch)
				{
					bool flag = char.IsAsciiLetterOrDigit(ch);
					if (!flag)
					{
						bool flag2 = ((ch == '-' || ch == '_') ? true : false);
						flag = flag2;
					}
					return flag;
				});
			}
		}
		return false;
	}

	private PermissionsFile Load()
	{
		try
		{
			RejectReparsePoint(Path.GetDirectoryName(_path), allowMissing: true);
			if (!File.Exists(_path))
			{
				_loadInvalid = false;
				return Empty();
			}
			RejectReparsePoint(_path, allowMissing: false);
			PermissionsFile permissionsFile = JsonSerializer.Deserialize<PermissionsFile>(File.ReadAllBytes(_path), JsonOptions);
			if ((object)permissionsFile == null || permissionsFile.SchemaVersion != 1 || permissionsFile.ModuleId != "3f.site-permissions" || permissionsFile.ApiVersion != 1 || permissionsFile.Entries.Count > 500 || permissionsFile.Entries.Any((SitePermissionEntry entry) => !TryNormalizeOrigin(entry.Origin, out string origin) || !origin.Equals(entry.Origin, StringComparison.Ordinal) || !IsPermissionKey(entry.Permission) || !Enum.IsDefined(entry.Choice)))
			{
				_loadInvalid = true;
				return Empty();
			}
			_loadInvalid = false;
			return permissionsFile;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is ArgumentException || ex is InvalidDataException) ? 1 : 0) != 0)
		{
			_loadInvalid = true;
			return Empty();
		}
	}

	private bool TryWrite(PermissionsFile file)
	{
		string directoryName = Path.GetDirectoryName(_path);
		try
		{
			Directory.CreateDirectory(directoryName);
			RejectReparsePoint(directoryName, allowMissing: false);
			RejectReparsePoint(_path, allowMissing: true);
			string text = _path + ".tmp-" + Guid.NewGuid().ToString("N");
			try
			{
				File.WriteAllText(text, JsonSerializer.Serialize(file, JsonOptions));
				RejectReparsePoint(text, allowMissing: false);
				File.Move(text, _path, overwrite: true);
				return true;
			}
			finally
			{
				if (File.Exists(text))
				{
					File.Delete(text);
				}
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidDataException || ex is NotSupportedException) ? 1 : 0) != 0)
		{
			return false;
		}
	}

	private static PermissionsFile Empty()
	{
		return new PermissionsFile(1, "3f.site-permissions", 1, new List<SitePermissionEntry>());
	}

	private static void RejectReparsePoint(string path, bool allowMissing)
	{
		if (!File.Exists(path) && !Directory.Exists(path))
		{
			if (!allowMissing)
			{
				throw new FileNotFoundException("Permission settings path is missing.");
			}
		}
		else if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
		{
			throw new InvalidDataException("Permission settings path cannot be a reparse point.");
		}
	}
}
