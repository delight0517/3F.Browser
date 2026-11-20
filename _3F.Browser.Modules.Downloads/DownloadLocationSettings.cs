using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace _3F.Browser.Modules.Downloads;

internal static class DownloadLocationSettings
{
	private sealed record Settings(int Version, string Mode, string? CustomDirectory);

	private static readonly object Gate = new object();

	private static Guid DownloadsFolderId = new Guid("374DE290-123F-4565-9164-39C4925E467B");

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	private static readonly Lazy<string> WindowsDownloadsDirectory = new Lazy<string>(ResolveWindowsDownloadsDirectory);

	internal static string GetDirectory(string fallbackDirectory)
	{
		lock (Gate)
		{
			Settings settings = Read(fallbackDirectory);
			if (settings?.Mode == "custom" && TryNormalizeCustom(settings.CustomDirectory, out string directory))
			{
				return directory;
			}
			return WindowsDownloadsDirectory.Value;
		}
	}

	internal static void SetCustomDirectory(string fallbackDirectory, string directory)
	{
		string fullPath = Path.GetFullPath(directory);
		Directory.CreateDirectory(fullPath);
		Write(fallbackDirectory, new Settings(1, "custom", fullPath));
	}

	internal static void ResetToWindowsDownloads(string fallbackDirectory)
	{
		Write(fallbackDirectory, new Settings(1, "windows-downloads", null));
	}

	private static Settings? Read(string fallbackDirectory)
	{
		try
		{
			string settingsPath = GetSettingsPath(fallbackDirectory);
			if (!File.Exists(settingsPath))
			{
				return null;
			}
			Settings settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(settingsPath));
			return ((object)settings != null && settings.Version == 1) ? settings : null;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			return null;
		}
	}

	private static void Write(string fallbackDirectory, Settings settings)
	{
		lock (Gate)
		{
			string settingsPath = GetSettingsPath(fallbackDirectory);
			Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
			string text = settingsPath + ".tmp";
			File.WriteAllText(text, JsonSerializer.Serialize(settings, JsonOptions));
			File.Move(text, settingsPath, overwrite: true);
		}
	}

	private static string GetSettingsPath(string fallbackDirectory)
	{
		return Path.Combine(Directory.GetParent(Path.GetFullPath(fallbackDirectory))?.FullName ?? throw new ArgumentException("Download directory must have a parent.", "fallbackDirectory"), "download-location.json");
	}

	private static bool TryNormalizeCustom(string? value, out string directory)
	{
		directory = string.Empty;
		if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
		{
			return false;
		}
		try
		{
			directory = Path.GetFullPath(value);
			return true;
		}
		catch (Exception ex) when (((ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) ? 1 : 0) != 0)
		{
			return false;
		}
	}

	private static string ResolveWindowsDownloadsDirectory()
	{
		nint ppszPath = IntPtr.Zero;
		try
		{
			if (SHGetKnownFolderPath(ref DownloadsFolderId, 0u, IntPtr.Zero, out ppszPath) == 0 && ppszPath != IntPtr.Zero)
			{
				string text = Marshal.PtrToStringUni(ppszPath);
				if (!string.IsNullOrWhiteSpace(text))
				{
					return Path.GetFullPath(text);
				}
			}
		}
		catch (DllNotFoundException)
		{
		}
		catch (EntryPointNotFoundException)
		{
		}
		finally
		{
			if (ppszPath != IntPtr.Zero)
			{
				Marshal.FreeCoTaskMem(ppszPath);
			}
		}
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, nint hToken, out nint ppszPath);
}
