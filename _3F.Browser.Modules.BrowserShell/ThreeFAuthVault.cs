using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class ThreeFAuthVault
{
	internal sealed class StoredPasskeyRecord
	{
		public string CredentialId { get; set; } = string.Empty;

		public string RpId { get; set; } = string.Empty;

		public string PrivateKey { get; set; } = string.Empty;

		public string? UserHandle { get; set; }

		public string UserName { get; set; } = string.Empty;

		public string UserDisplayName { get; set; } = string.Empty;

		public double SignCount { get; set; }

		public bool IsResidentKey { get; set; }

		public bool? BackupEligibility { get; set; }

		public bool? BackupState { get; set; }

		public string CreatedAtUtc { get; set; } = string.Empty;

		public string UpdatedAtUtc { get; set; } = string.Empty;
	}

	internal sealed class PasskeyMetadata
	{
		public string CredentialId { get; init; } = string.Empty;

		public string RpId { get; init; } = string.Empty;

		public string UserName { get; init; } = string.Empty;

		public string UserDisplayName { get; init; } = string.Empty;

		public double SignCount { get; init; }

		public bool IsResidentKey { get; init; }

		public string CreatedAtUtc { get; init; } = string.Empty;

		public string UpdatedAtUtc { get; init; } = string.Empty;
	}

	internal sealed class StoredCredentialRecord
	{
		public string Id { get; set; } = string.Empty;

		public string Origin { get; set; } = string.Empty;

		public string Host { get; set; } = string.Empty;

		public string Label { get; set; } = string.Empty;

		public string Username { get; set; } = string.Empty;

		public string Password { get; set; } = string.Empty;

		public string TotpSecret { get; set; } = string.Empty;

		public string Notes { get; set; } = string.Empty;

		public string UpdatedAtUtc { get; set; } = string.Empty;
	}

	internal sealed class CredentialMetadata
	{
		public string Id { get; init; } = string.Empty;

		public string Origin { get; init; } = string.Empty;

		public string Host { get; init; } = string.Empty;

		public string Label { get; init; } = string.Empty;

		public string Username { get; init; } = string.Empty;

		public bool HasPassword { get; init; }

		public bool HasTotp { get; init; }

		public string Notes { get; init; } = string.Empty;

		public string UpdatedAtUtc { get; init; } = string.Empty;
	}

	internal sealed class TotpResult
	{
		public string Code { get; init; } = string.Empty;

		public int RemainingSeconds { get; init; }

		public int PeriodSeconds { get; init; } = 30;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DATA_BLOB
	{
		public int cbData;
		public IntPtr pbData;
	}

	private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

	[DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	private static extern bool CryptProtectData(
		ref DATA_BLOB pDataIn,
		string? szDataDescr,
		IntPtr pOptionalEntropy,
		IntPtr pvReserved,
		IntPtr pPromptStruct,
		int dwFlags,
		out DATA_BLOB pDataOut);

	[DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	private static extern bool CryptUnprotectData(
		ref DATA_BLOB pDataIn,
		IntPtr ppszDataDescr,
		IntPtr pOptionalEntropy,
		IntPtr pvReserved,
		IntPtr pPromptStruct,
		int dwFlags,
		out DATA_BLOB pDataOut);

	[DllImport("kernel32.dll")]
	private static extern IntPtr LocalFree(IntPtr hMem);

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		PropertyNameCaseInsensitive = true,
		WriteIndented = false
	};

	private readonly object _gate = new object();
	private readonly string _vaultDir;
	private readonly string _passkeysPath;
	private readonly string _credentialsPath;

	public ThreeFAuthVault(string dataRoot)
	{
		_vaultDir = Path.Combine(Path.GetFullPath(dataRoot), "Vault");
		_passkeysPath = Path.Combine(_vaultDir, "passkeys.dpapi");
		_credentialsPath = Path.Combine(_vaultDir, "credentials.dpapi");
	}

	internal IReadOnlyList<PasskeyMetadata> ListPasskeys(string? rpIdFilter = null)
	{
		lock (_gate)
		{
			string? filter = string.IsNullOrWhiteSpace(rpIdFilter) ? null : rpIdFilter.Trim();
			return LoadList<StoredPasskeyRecord>(_passkeysPath)
				.Where(p => filter == null || HostOrRpMatches(p.RpId, filter))
				.OrderByDescending(p => p.UpdatedAtUtc, StringComparer.Ordinal)
				.Select(ToPasskeyMetadata)
				.ToArray();
		}
	}

	internal IReadOnlyList<StoredPasskeyRecord> GetPasskeysForAuthenticator(string? rpIdFilter = null)
	{
		lock (_gate)
		{
			string? filter = string.IsNullOrWhiteSpace(rpIdFilter) ? null : rpIdFilter.Trim();
			return LoadList<StoredPasskeyRecord>(_passkeysPath)
				.Where(p => filter == null || HostOrRpMatches(p.RpId, filter))
				.ToArray();
		}
	}

	internal int UpsertPasskeys(IEnumerable<StoredPasskeyRecord> items)
	{
		lock (_gate)
		{
			List<StoredPasskeyRecord> list = LoadList<StoredPasskeyRecord>(_passkeysPath);
			string now = DateTime.UtcNow.ToString("O");
			int count = 0;
			foreach (StoredPasskeyRecord item in items)
			{
				if (string.IsNullOrWhiteSpace(item.CredentialId) || string.IsNullOrWhiteSpace(item.RpId) || string.IsNullOrWhiteSpace(item.PrivateKey))
				{
					continue;
				}
				StoredPasskeyRecord? existing = list.FirstOrDefault(p => string.Equals(p.CredentialId, item.CredentialId, StringComparison.Ordinal));
				if (existing != null)
				{
					existing.RpId = item.RpId;
					existing.PrivateKey = item.PrivateKey;
					existing.UserHandle = item.UserHandle;
					if (!string.IsNullOrEmpty(item.UserName))
					{
						existing.UserName = item.UserName;
					}
					if (!string.IsNullOrEmpty(item.UserDisplayName))
					{
						existing.UserDisplayName = item.UserDisplayName;
					}
					existing.SignCount = Math.Max(existing.SignCount, item.SignCount);
					existing.IsResidentKey = item.IsResidentKey;
					existing.BackupEligibility = item.BackupEligibility ?? existing.BackupEligibility;
					existing.BackupState = item.BackupState ?? existing.BackupState;
					existing.UpdatedAtUtc = now;
				}
				else
				{
					list.Add(new StoredPasskeyRecord
					{
						CredentialId = item.CredentialId,
						RpId = item.RpId,
						PrivateKey = item.PrivateKey,
						UserHandle = item.UserHandle,
						UserName = item.UserName ?? string.Empty,
						UserDisplayName = item.UserDisplayName ?? string.Empty,
						SignCount = item.SignCount,
						IsResidentKey = item.IsResidentKey,
						BackupEligibility = item.BackupEligibility,
						BackupState = item.BackupState,
						CreatedAtUtc = string.IsNullOrWhiteSpace(item.CreatedAtUtc) ? now : item.CreatedAtUtc,
						UpdatedAtUtc = now
					});
				}
				count++;
			}
			SaveList(_passkeysPath, list);
			return count;
		}
	}

	internal bool DeletePasskey(string credentialId)
	{
		if (string.IsNullOrWhiteSpace(credentialId))
		{
			throw new ArgumentException("credentialId is required.");
		}
		lock (_gate)
		{
			List<StoredPasskeyRecord> list = LoadList<StoredPasskeyRecord>(_passkeysPath);
			int removed = list.RemoveAll(p => string.Equals(p.CredentialId, credentialId.Trim(), StringComparison.Ordinal));
			if (removed > 0)
			{
				SaveList(_passkeysPath, list);
			}
			return removed > 0;
		}
	}

	internal IReadOnlyList<CredentialMetadata> ListCredentials(string? originOrHostFilter = null)
	{
		lock (_gate)
		{
			string? filter = string.IsNullOrWhiteSpace(originOrHostFilter) ? null : NormalizeHostFilter(originOrHostFilter);
			return LoadList<StoredCredentialRecord>(_credentialsPath)
				.Where(c => filter == null ||
					string.Equals(c.Origin, originOrHostFilter!.Trim(), StringComparison.OrdinalIgnoreCase) ||
					HostOrRpMatches(c.Host, filter))
				.OrderByDescending(c => c.UpdatedAtUtc, StringComparer.Ordinal)
				.Select(ToCredentialMetadata)
				.ToArray();
		}
	}

	internal CredentialMetadata SaveCredential(
		string origin,
		string username,
		string? password,
		string? totpSecret,
		string? label,
		string? notes,
		string? id)
	{
		if (string.IsNullOrWhiteSpace(origin))
		{
			throw new ArgumentException("origin or URL is required.");
		}
		(string normalizedOrigin, string host) = NormalizeOriginAndHost(origin);
		string cleanUser = (username ?? string.Empty).Trim();
		string cleanLabel = (label ?? string.Empty).Trim();
		string cleanNotes = notes ?? string.Empty;
		string now = DateTime.UtcNow.ToString("O");

		if (!string.IsNullOrWhiteSpace(totpSecret))
		{
			_ = GenerateTotp(totpSecret);
		}

		lock (_gate)
		{
			List<StoredCredentialRecord> list = LoadList<StoredCredentialRecord>(_credentialsPath);
			StoredCredentialRecord? existing = null;
			if (!string.IsNullOrWhiteSpace(id))
			{
				existing = list.FirstOrDefault(c => string.Equals(c.Id, id.Trim(), StringComparison.Ordinal));
			}
			if (existing == null && !string.IsNullOrEmpty(cleanUser))
			{
				existing = list.FirstOrDefault(c =>
					string.Equals(c.Origin, normalizedOrigin, StringComparison.OrdinalIgnoreCase) &&
					string.Equals(c.Username, cleanUser, StringComparison.OrdinalIgnoreCase));
			}
			if (existing == null && !string.IsNullOrEmpty(cleanLabel))
			{
				existing = list.FirstOrDefault(c =>
					string.Equals(c.Origin, normalizedOrigin, StringComparison.OrdinalIgnoreCase) &&
					string.Equals(c.Label, cleanLabel, StringComparison.OrdinalIgnoreCase));
			}

			if (existing != null)
			{
				existing.Origin = normalizedOrigin;
				existing.Host = host;
				if (!string.IsNullOrEmpty(cleanUser))
				{
					existing.Username = cleanUser;
				}
				if (password != null)
				{
					existing.Password = password;
				}
				if (totpSecret != null)
				{
					existing.TotpSecret = NormalizeBase32Secret(totpSecret);
				}
				if (!string.IsNullOrEmpty(cleanLabel))
				{
					existing.Label = cleanLabel;
				}
				if (notes != null)
				{
					existing.Notes = cleanNotes;
				}
				existing.UpdatedAtUtc = now;
				SaveList(_credentialsPath, list);
				return ToCredentialMetadata(existing);
			}

			StoredCredentialRecord created = new StoredCredentialRecord
			{
				Id = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id.Trim(),
				Origin = normalizedOrigin,
				Host = host,
				Label = string.IsNullOrEmpty(cleanLabel) ? host : cleanLabel,
				Username = cleanUser,
				Password = password ?? string.Empty,
				TotpSecret = string.IsNullOrWhiteSpace(totpSecret) ? string.Empty : NormalizeBase32Secret(totpSecret),
				Notes = cleanNotes,
				UpdatedAtUtc = now
			};
			list.Add(created);
			SaveList(_credentialsPath, list);
			return ToCredentialMetadata(created);
		}
	}

	internal int DeleteCredential(string idOrOrigin)
	{
		if (string.IsNullOrWhiteSpace(idOrOrigin))
		{
			throw new ArgumentException("id or origin is required.");
		}
		string key = idOrOrigin.Trim();
		lock (_gate)
		{
			List<StoredCredentialRecord> list = LoadList<StoredCredentialRecord>(_credentialsPath);
			int removed = list.RemoveAll(c =>
				string.Equals(c.Id, key, StringComparison.Ordinal) ||
				string.Equals(c.Origin, key, StringComparison.OrdinalIgnoreCase));
			if (removed > 0)
			{
				SaveList(_credentialsPath, list);
			}
			return removed;
		}
	}

	internal StoredCredentialRecord? FindBestCredentialForUrl(string url, string? idOrLabel = null)
	{
		lock (_gate)
		{
			List<StoredCredentialRecord> list = LoadList<StoredCredentialRecord>(_credentialsPath);
			if (!string.IsNullOrWhiteSpace(idOrLabel))
			{
				string key = idOrLabel.Trim();
				StoredCredentialRecord? explicitMatch = list.FirstOrDefault(c =>
					string.Equals(c.Id, key, StringComparison.Ordinal) ||
					string.Equals(c.Label, key, StringComparison.OrdinalIgnoreCase));
				if (explicitMatch != null)
				{
					return CloneCredential(explicitMatch);
				}
			}

			if (string.IsNullOrWhiteSpace(url))
			{
				return null;
			}
			(string normalizedOrigin, string host) = NormalizeOriginAndHost(url);

			StoredCredentialRecord? exactOrigin = list
				.Where(c => string.Equals(c.Origin, normalizedOrigin, StringComparison.OrdinalIgnoreCase))
				.OrderByDescending(c => c.UpdatedAtUtc, StringComparer.Ordinal)
				.FirstOrDefault();
			if (exactOrigin != null)
			{
				return CloneCredential(exactOrigin);
			}

			StoredCredentialRecord? hostMatch = list
				.Where(c => HostOrRpMatches(host, c.Host) || HostOrRpMatches(c.Host, host))
				.OrderByDescending(c => c.UpdatedAtUtc, StringComparer.Ordinal)
				.FirstOrDefault();
			return hostMatch != null ? CloneCredential(hostMatch) : null;
		}
	}

	internal TotpResult GenerateTotpForCredential(string idOrOrigin)
	{
		if (string.IsNullOrWhiteSpace(idOrOrigin))
		{
			throw new ArgumentException("id or origin is required.");
		}
		string key = idOrOrigin.Trim();
		lock (_gate)
		{
			List<StoredCredentialRecord> list = LoadList<StoredCredentialRecord>(_credentialsPath);
			StoredCredentialRecord? match = list.FirstOrDefault(c =>
				string.Equals(c.Id, key, StringComparison.Ordinal) ||
				string.Equals(c.Label, key, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(c.Origin, key, StringComparison.OrdinalIgnoreCase) ||
				HostOrRpMatches(c.Host, NormalizeHostFilter(key)));
			if (match == null)
			{
				throw new InvalidOperationException("No saved vault credential matched '" + key + "'.");
			}
			if (string.IsNullOrWhiteSpace(match.TotpSecret))
			{
				throw new InvalidOperationException("Matched vault credential does not have a TOTP secret.");
			}
			return GenerateTotp(match.TotpSecret);
		}
	}

	internal static TotpResult GenerateTotp(string base32Secret)
	{
		byte[] key = DecodeBase32(base32Secret);
		long unixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		const int period = 30;
		long counter = unixSeconds / period;
		int remaining = period - (int)(unixSeconds % period);

		Span<byte> counterBytes = stackalloc byte[8];
		BinaryPrimitives.WriteInt64BigEndian(counterBytes, counter);

		byte[] hash = HMACSHA1.HashData(key, counterBytes);
		int offset = hash[^1] & 0x0F;
		int binary =
			((hash[offset] & 0x7F) << 24) |
			((hash[offset + 1] & 0xFF) << 16) |
			((hash[offset + 2] & 0xFF) << 8) |
			(hash[offset + 3] & 0xFF);
		int otp = binary % 1_000_000;
		return new TotpResult
		{
			Code = otp.ToString("D6"),
			RemainingSeconds = remaining,
			PeriodSeconds = period
		};
	}

	private static string NormalizeBase32Secret(string secret)
	{
		_ = DecodeBase32(secret);
		return new string(secret.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '=').Select(char.ToUpperInvariant).ToArray());
	}

	private static byte[] DecodeBase32(string base32)
	{
		if (string.IsNullOrWhiteSpace(base32))
		{
			throw new ArgumentException("TOTP secret cannot be empty.");
		}
		const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
		string cleaned = new string(base32.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '=').Select(char.ToUpperInvariant).ToArray());
		if (cleaned.Length == 0)
		{
			throw new ArgumentException("TOTP secret has no valid Base32 characters.");
		}
		List<byte> bytes = new List<byte>((cleaned.Length * 5) / 8);
		int buffer = 0;
		int bitsLeft = 0;
		foreach (char ch in cleaned)
		{
			int val = alphabet.IndexOf(ch);
			if (val < 0)
			{
				throw new ArgumentException("Invalid Base32 character in TOTP secret.");
			}
			buffer = (buffer << 5) | val;
			bitsLeft += 5;
			if (bitsLeft >= 8)
			{
				bitsLeft -= 8;
				bytes.Add((byte)((buffer >> bitsLeft) & 0xFF));
			}
		}
		if (bytes.Count == 0)
		{
			throw new ArgumentException("TOTP secret decoded to zero bytes.");
		}
		return bytes.ToArray();
	}

	internal static (string Origin, string Host) NormalizeOriginAndHost(string originOrUrl)
	{
		string trimmed = originOrUrl.Trim();
		if (!trimmed.Contains("://", StringComparison.Ordinal))
		{
			trimmed = "https://" + trimmed;
		}
		if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
		{
			throw new ArgumentException("Invalid HTTP/HTTPS origin or URL: " + originOrUrl);
		}
		string origin = uri.GetLeftPart(UriPartial.Authority);
		return (origin, uri.Host.ToLowerInvariant());
	}

	private static string NormalizeHostFilter(string value)
	{
		string trimmed = value.Trim();
		if (Uri.TryCreate(trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed, UriKind.Absolute, out Uri? uri))
		{
			return uri.Host.ToLowerInvariant();
		}
		return trimmed.ToLowerInvariant();
	}

	private static bool HostOrRpMatches(string candidate, string target)
	{
		if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(target))
		{
			return false;
		}
		string a = candidate.Trim().ToLowerInvariant();
		string b = target.Trim().ToLowerInvariant();
		return a == b || a.EndsWith("." + b, StringComparison.Ordinal) || b.EndsWith("." + a, StringComparison.Ordinal);
	}

	private static PasskeyMetadata ToPasskeyMetadata(StoredPasskeyRecord p) => new PasskeyMetadata
	{
		CredentialId = p.CredentialId,
		RpId = p.RpId,
		UserName = p.UserName,
		UserDisplayName = p.UserDisplayName,
		SignCount = p.SignCount,
		IsResidentKey = p.IsResidentKey,
		CreatedAtUtc = p.CreatedAtUtc,
		UpdatedAtUtc = p.UpdatedAtUtc
	};

	private static CredentialMetadata ToCredentialMetadata(StoredCredentialRecord c) => new CredentialMetadata
	{
		Id = c.Id,
		Origin = c.Origin,
		Host = c.Host,
		Label = c.Label,
		Username = c.Username,
		HasPassword = !string.IsNullOrEmpty(c.Password),
		HasTotp = !string.IsNullOrEmpty(c.TotpSecret),
		Notes = c.Notes,
		UpdatedAtUtc = c.UpdatedAtUtc
	};

	private static StoredCredentialRecord CloneCredential(StoredCredentialRecord c) => new StoredCredentialRecord
	{
		Id = c.Id,
		Origin = c.Origin,
		Host = c.Host,
		Label = c.Label,
		Username = c.Username,
		Password = c.Password,
		TotpSecret = c.TotpSecret,
		Notes = c.Notes,
		UpdatedAtUtc = c.UpdatedAtUtc
	};

	private List<T> LoadList<T>(string path)
	{
		if (!File.Exists(path))
		{
			return new List<T>();
		}
		byte[] encrypted = File.ReadAllBytes(path);
		if (encrypted.Length == 0)
		{
			return new List<T>();
		}
		byte[] plain = DpapiUnprotect(encrypted);
		string json = Encoding.UTF8.GetString(plain);
		return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? new List<T>();
	}

	private void SaveList<T>(string path, List<T> items)
	{
		Directory.CreateDirectory(_vaultDir);
		string json = JsonSerializer.Serialize(items, JsonOptions);
		byte[] plain = Encoding.UTF8.GetBytes(json);
		byte[] encrypted = DpapiProtect(plain);
		string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
			{
				fs.Write(encrypted, 0, encrypted.Length);
				fs.Flush(flushToDisk: true);
			}
			File.Move(tmp, path, overwrite: true);
		}
		finally
		{
			if (File.Exists(tmp))
			{
				File.Delete(tmp);
			}
		}
	}

	private static byte[] DpapiProtect(byte[] plain)
	{
		if (plain.Length == 0)
		{
			return Array.Empty<byte>();
		}
		DATA_BLOB inBlob = default;
		DATA_BLOB outBlob = default;
		inBlob.cbData = plain.Length;
		inBlob.pbData = Marshal.AllocHGlobal(plain.Length);
		try
		{
			Marshal.Copy(plain, 0, inBlob.pbData, plain.Length);
			if (!CryptProtectData(ref inBlob, "3F.Browser.Vault", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
			{
				throw new InvalidOperationException("DPAPI CryptProtectData failed with Win32 error " + Marshal.GetLastWin32Error());
			}
			byte[] result = new byte[outBlob.cbData];
			Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
			return result;
		}
		finally
		{
			if (inBlob.pbData != IntPtr.Zero)
			{
				Marshal.FreeHGlobal(inBlob.pbData);
			}
			if (outBlob.pbData != IntPtr.Zero)
			{
				LocalFree(outBlob.pbData);
			}
		}
	}

	private static byte[] DpapiUnprotect(byte[] encrypted)
	{
		if (encrypted.Length == 0)
		{
			return Array.Empty<byte>();
		}
		DATA_BLOB inBlob = default;
		DATA_BLOB outBlob = default;
		inBlob.cbData = encrypted.Length;
		inBlob.pbData = Marshal.AllocHGlobal(encrypted.Length);
		try
		{
			Marshal.Copy(encrypted, 0, inBlob.pbData, encrypted.Length);
			if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
			{
				throw new InvalidOperationException("DPAPI CryptUnprotectData failed with Win32 error " + Marshal.GetLastWin32Error());
			}
			byte[] result = new byte[outBlob.cbData];
			Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
			return result;
		}
		finally
		{
			if (inBlob.pbData != IntPtr.Zero)
			{
				Marshal.FreeHGlobal(inBlob.pbData);
			}
			if (outBlob.pbData != IntPtr.Zero)
			{
				LocalFree(outBlob.pbData);
			}
		}
	}
}
