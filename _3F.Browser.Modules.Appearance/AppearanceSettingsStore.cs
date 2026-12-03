using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using _3F.Browser.Modules.Search;

namespace _3F.Browser.Modules.Appearance;

internal static class AppearanceSettingsStore
{
	private sealed class AppearanceFile
	{
		[JsonPropertyName("moduleId")]
		public string ModuleId { get; set; } = "3f.appearance";


		[JsonPropertyName("schemaVersion")]
		public int SchemaVersion { get; set; } = 1;


		[JsonPropertyName("accentHex")]
		public string AccentHex { get; set; } = "#7950D9";


		[JsonPropertyName("fontFamily")]
		public string FontFamily { get; set; } = "Segoe UI";


		[JsonPropertyName("fontSize")]
		public float FontSize { get; set; } = 9.5f;


		[JsonPropertyName("backgroundFileName")]
		public string? BackgroundFileName { get; set; }

		[JsonPropertyName("backgroundSha256")]
		public string? BackgroundSha256 { get; set; }

		[JsonPropertyName("showShortcuts")]
		public bool ShowShortcuts { get; set; } = true;


		[JsonPropertyName("showWidgets")]
		public bool ShowWidgets { get; set; } = true;


		[JsonPropertyName("searchProvider")]
		public string? SearchProvider { get; set; } = "google";


		[JsonPropertyName("enablePageContentScanning")]
		public bool EnablePageContentScanning { get; set; }

		[JsonPropertyName("enableSearchResultScanning")]
		public bool? EnableSearchResultScanning { get; set; }

		[JsonPropertyName("enableYoutubeFeedScanning")]
		public bool? EnableYoutubeFeedScanning { get; set; }

		[JsonPropertyName("hideYoutubeResultsWhenBudgetExceeded")]
		public bool? HideYoutubeResultsWhenBudgetExceeded { get; set; }

		[JsonPropertyName("nightMode")]
		public bool? NightMode { get; set; }
	}

	public const long MaximumImageBytes = 15728640L;

	private const int MaximumImageDimension = 12000;

	private const long MaximumImagePixels = 70000000L;

	private static readonly HashSet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".bmp" };

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	public static string AppearanceRoot(string dataRoot)
	{
		return Path.GetFullPath(Path.Combine(dataRoot, "Appearance"));
	}

	public static BrowserAppearance Load(string dataRoot)
	{
		BrowserAppearance @default = BrowserAppearance.Default;
		try
		{
			string text = AppearanceRoot(dataRoot);
			RejectReparsePoint(text, allowMissing: true);
			string text2 = Path.Combine(text, "appearance.v1.json");
			if (!File.Exists(text2))
			{
				return @default;
			}
			RejectReparsePoint(text2, allowMissing: false);
			AppearanceFile appearanceFile = JsonSerializer.Deserialize<AppearanceFile>(File.ReadAllBytes(text2));
			bool flag = appearanceFile == null || appearanceFile.SchemaVersion != 1 || appearanceFile.ModuleId != "3f.appearance" || !IsColor(appearanceFile.AccentHex) || !IsInstalledFont(appearanceFile.FontFamily);
			if (!flag)
			{
				float fontSize = appearanceFile.FontSize;
				bool flag2 = ((fontSize < 8f || fontSize > 16f) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				return @default;
			}
			string text3 = null;
			if (!string.IsNullOrWhiteSpace(appearanceFile.BackgroundFileName))
			{
				string fileName = Path.GetFileName(appearanceFile.BackgroundFileName);
				if (!string.Equals(fileName, appearanceFile.BackgroundFileName, StringComparison.Ordinal) || !AllowedExtensions.Contains(Path.GetExtension(fileName)))
				{
					return @default;
				}
				string text4 = Path.Combine(text, "Images");
				RejectReparsePoint(text4, allowMissing: true);
				text3 = Path.GetFullPath(Path.Combine(text4, fileName));
				EnsureWithin(text4, text3);
				RejectReparsePoint(text3, allowMissing: false);
				FileInfo fileInfo = new FileInfo(text3);
				if (fileInfo.Length <= 0 || fileInfo.Length > 15728640)
				{
					return @default;
				}
				using FileStream source = File.OpenRead(text3);
				if (!FixedTimeHexEquals(Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant(), appearanceFile.BackgroundSha256))
				{
					return @default;
				}
				ValidateImage(text3);
			}
			return new BrowserAppearance(appearanceFile.AccentHex, appearanceFile.FontFamily, appearanceFile.FontSize, text3, appearanceFile.ShowShortcuts, appearanceFile.ShowWidgets, SearchProviderCatalog.IsKnown(appearanceFile.SearchProvider) ? appearanceFile.SearchProvider : "google", appearanceFile.EnablePageContentScanning, appearanceFile.EnableSearchResultScanning.GetValueOrDefault(true), appearanceFile.EnableYoutubeFeedScanning.GetValueOrDefault(), appearanceFile.HideYoutubeResultsWhenBudgetExceeded.GetValueOrDefault(), appearanceFile.NightMode.GetValueOrDefault());
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is ArgumentException || ex is InvalidDataException || ex is OutOfMemoryException || ex is ExternalException) ? 1 : 0) != 0)
		{
			return @default;
		}
	}

	public static void Save(string dataRoot, BrowserAppearance appearance)
	{
		ArgumentNullException.ThrowIfNull(appearance, "appearance");
		bool flag = !IsColor(appearance.AccentHex) || !IsInstalledFont(appearance.FontFamily);
		if (!flag)
		{
			float fontSize = appearance.FontSize;
			bool flag2 = ((fontSize < 8f || fontSize > 16f) ? true : false);
			flag = flag2;
		}
		if (flag || !SearchProviderCatalog.IsKnown(appearance.SearchProvider))
		{
			throw new InvalidDataException("Appearance settings are outside the supported bounds.");
		}
		string text = AppearanceRoot(dataRoot);
		Directory.CreateDirectory(text);
		RejectReparsePoint(text, allowMissing: false);
		AppearanceFile appearanceFile = new AppearanceFile
		{
			AccentHex = appearance.AccentHex,
			FontFamily = appearance.FontFamily,
			FontSize = appearance.FontSize,
			ShowShortcuts = appearance.ShowShortcuts,
			ShowWidgets = appearance.ShowWidgets,
			SearchProvider = appearance.SearchProvider,
			EnablePageContentScanning = appearance.EnablePageContentScanning,
			EnableSearchResultScanning = appearance.EnableSearchResultScanning,
			EnableYoutubeFeedScanning = appearance.EnableYoutubeFeedScanning,
			HideYoutubeResultsWhenBudgetExceeded = appearance.HideYoutubeResultsWhenBudgetExceeded,
			NightMode = appearance.NightMode
		};
		if (!string.IsNullOrWhiteSpace(appearance.BackgroundImagePath))
		{
			string fullPath = Path.GetFullPath(appearance.BackgroundImagePath);
			EnsureWithin(Path.Combine(text, "Images"), fullPath);
			RejectReparsePoint(fullPath, allowMissing: false);
			string extension = Path.GetExtension(fullPath);
			if (!AllowedExtensions.Contains(extension))
			{
				throw new InvalidDataException("Choose a PNG, JPG, JPEG, or BMP image.");
			}
			FileInfo fileInfo = new FileInfo(fullPath);
			if (fileInfo.Length <= 0 || fileInfo.Length > 15728640)
			{
				throw new InvalidDataException("Wallpaper images must be between 1 byte and 15 MB.");
			}
			ValidateImage(fullPath);
			using FileStream source = File.OpenRead(fullPath);
			appearanceFile.BackgroundFileName = Path.GetFileName(fullPath);
			appearanceFile.BackgroundSha256 = Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
		}
		string text2 = Path.Combine(text, "appearance.v1.json");
		RejectReparsePoint(text2, allowMissing: true);
		string text3 = text2 + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			File.WriteAllText(text3, JsonSerializer.Serialize(appearanceFile, JsonOptions));
			File.Move(text3, text2, overwrite: true);
		}
		finally
		{
			if (File.Exists(text3))
			{
				File.Delete(text3);
			}
		}
	}

	public static string CopyBackgroundImage(string dataRoot, string sourcePath)
	{
		string fullPath = Path.GetFullPath(sourcePath);
		string extension = Path.GetExtension(fullPath);
		if (!AllowedExtensions.Contains(extension))
		{
			throw new InvalidDataException("Choose a PNG, JPG, JPEG, or BMP image.");
		}
		RejectReparsePoint(fullPath, allowMissing: false);
		FileInfo fileInfo = new FileInfo(fullPath);
		if (fileInfo.Length <= 0 || fileInfo.Length > 15728640)
		{
			throw new InvalidDataException("Wallpaper images must be between 1 byte and 15 MB.");
		}
		ValidateImage(fullPath);
		using FileStream fileStream = File.OpenRead(fullPath);
		string text = Convert.ToHexString(SHA256.HashData(fileStream)).ToLowerInvariant();
		string text2 = Path.Combine(AppearanceRoot(dataRoot), "Images");
		Directory.CreateDirectory(text2);
		RejectReparsePoint(text2, allowMissing: false);
		string text3 = Path.Combine(text2, "wallpaper-" + text.Substring(0, 24) + extension.ToLowerInvariant());
		if (File.Exists(text3))
		{
			RejectReparsePoint(text3, allowMissing: false);
			using FileStream source = File.OpenRead(text3);
			if (!FixedTimeHexEquals(Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant(), text))
			{
				throw new InvalidDataException("An existing wallpaper asset failed its integrity check.");
			}
			return text3;
		}
		string text4 = text3 + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			fileStream.Position = 0L;
			using (FileStream destination = new FileStream(text4, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				fileStream.CopyTo(destination);
			}
			RejectReparsePoint(text4, allowMissing: false);
			File.Move(text4, text3);
			return text3;
		}
		finally
		{
			if (File.Exists(text4))
			{
				File.Delete(text4);
			}
		}
	}

	private static void ValidateImage(string path)
	{
		using FileStream stream = File.OpenRead(path);
		using Image image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
		if (image.Width <= 0 || image.Height <= 0 || image.Width > 12000 || image.Height > 12000 || (long)image.Width * (long)image.Height > 70000000)
		{
			throw new InvalidDataException("Wallpaper dimensions exceed 12,000 px or 70 megapixels.");
		}
	}

	private static bool IsColor(string? value)
	{
		if (value != null)
		{
			return Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$");
		}
		return false;
	}

	private static bool IsInstalledFont(string? value)
	{
		string value2 = value;
		if (!string.IsNullOrWhiteSpace(value2))
		{
			return FontFamily.Families.Any((FontFamily f) => string.Equals(f.Name, value2, StringComparison.OrdinalIgnoreCase));
		}
		return false;
	}

	private static void EnsureWithin(string root, string path)
	{
		ReadOnlySpan<char> readOnlySpan = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
		char reference = Path.DirectorySeparatorChar;
		string value = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
		if (!Path.GetFullPath(path).StartsWith(value, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("Appearance assets must remain inside the 3F data directory.");
		}
	}

	private static void RejectReparsePoint(string imagePath, bool allowMissing)
	{
		FileSystemInfo fileSystemInfo = (Directory.Exists(imagePath) ? ((FileSystemInfo)new DirectoryInfo(imagePath)) : ((FileSystemInfo)new FileInfo(imagePath)));
		if ((!allowMissing || fileSystemInfo.Exists) && (!fileSystemInfo.Exists || (fileSystemInfo.Attributes & FileAttributes.ReparsePoint) != 0))
		{
			throw new InvalidDataException("Appearance paths must be regular 3F-owned files and directories.");
		}
	}

	private static bool FixedTimeHexEquals(string actual, string? expected)
	{
		if (string.IsNullOrEmpty(expected) || actual.Length != expected.Length || !Regex.IsMatch(expected, "^[0-9a-fA-F]{64}$"))
		{
			return false;
		}
		return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(actual), Convert.FromHexString(expected));
	}
}
