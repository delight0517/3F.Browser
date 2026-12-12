using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace _3F.Browser.Modules.BrowserShell;

[SupportedOSPlatform("windows")]
internal static class DefaultBrowserSettingsLauncher
{
	private const string AppName = "3F Browser";

	private const string RegisteredApplicationsPath = "Software\\RegisteredApplications";

	private const string CapabilitiesPath = "Software\\Clients\\StartMenuInternet\\3F Browser\\Capabilities";

	private const string LegacyCapabilitiesPath = "Software\\3F\\Browser\\Capabilities";

	internal static void EnsureRegistered(string? executablePath = null)
	{
		if (!OperatingSystem.IsWindows()) return;
		string path = executablePath ?? Environment.ProcessPath ?? string.Empty;
		if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
		{
			try { RegisterForCurrentUser(path); } catch { }
		}
	}

	internal static (bool Success, string Message) Open()
	{
		if (!OperatingSystem.IsWindows())
		{
			return (Success: false, Message: "Windows 기본 앱 설정은 Windows에서만 열 수 있습니다.");
		}
		string processPath = Environment.ProcessPath;
		if (string.IsNullOrWhiteSpace(processPath) || !File.Exists(processPath))
		{
			return (Success: false, Message: "3F 실행 파일 경로를 확인하지 못했습니다. 설치된 3F에서 다시 시도해 주세요.");
		}
		try
		{
			RegisterForCurrentUser(processPath);
			string fileName = "ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString("3F Browser");
			try
			{
				Process.Start(new ProcessStartInfo(fileName)
				{
					UseShellExecute = true
				});
			}
			catch (Exception ex) when (((ex is InvalidOperationException || ex is Win32Exception) ? 1 : 0) != 0)
			{
				Process.Start(new ProcessStartInfo("ms-settings:defaultapps")
				{
					UseShellExecute = true
				});
			}
			return (Success: true, Message: "Windows 기본 앱 설정을 열었습니다. ‘웹 브라우저’에서 3F Browser를 선택하고 HTTP와 HTTPS 연결을 확인해 주세요.");
		}
		catch (Exception ex2) when (((ex2 is InvalidOperationException || ex2 is Win32Exception || ex2 is UnauthorizedAccessException || ex2 is IOException) ? 1 : 0) != 0)
		{
			return (Success: false, Message: "3F를 기본 브라우저 후보로 등록하거나 Windows 설정을 여는 데 실패했습니다: " + ex2.Message);
		}
	}

	private static void RegisterForCurrentUser(string executablePath)
	{
		string fullPath = Path.GetFullPath(executablePath);
		string command = "\"" + fullPath + "\" \"%1\"";
		string icon = "\"" + fullPath + "\",0";
		using RegistryKey registryKey = Registry.CurrentUser.OpenSubKey(RegisteredApplicationsPath);
		string text = registryKey?.GetValue("3F Browser") as string;
		if (text != null && !string.Equals(text, CapabilitiesPath, StringComparison.OrdinalIgnoreCase) && !string.Equals(text, LegacyCapabilitiesPath, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("A different 3F Browser registration already exists. It was left unchanged.");
		}
		ValidateCapabilitiesPath(CapabilitiesPath, text);
		ValidateCapabilitiesPath(LegacyCapabilitiesPath, text);
		EnsureProtocolIsOwnedOrAbsent("http", fullPath);
		EnsureProtocolIsOwnedOrAbsent("https", fullPath);
		bool flag = KeyExists(CapabilitiesPath);
		bool flag2 = KeyExists("Software\\Classes\\3F.BrowserURL.http");
		bool flag3 = KeyExists("Software\\Classes\\3F.BrowserURL.https");
		try
		{
			using (RegistryKey registryKey4 = Registry.CurrentUser.CreateSubKey(CapabilitiesPath, writable: true) ?? throw new IOException("Could not create 3F Browser capabilities."))
			{
				registryKey4.SetValue("ApplicationName", "3F Browser", RegistryValueKind.String);
				registryKey4.SetValue("ApplicationDescription", "3F Browser handles web links.", RegistryValueKind.String);
				using (RegistryKey registryKey5 = registryKey4.CreateSubKey("URLAssociations", writable: true) ?? throw new IOException("Could not create 3F Browser URL associations."))
				{
					registryKey5.SetValue("http", "3F.BrowserURL.http", RegistryValueKind.String);
					registryKey5.SetValue("https", "3F.BrowserURL.https", RegistryValueKind.String);
				}
				using (RegistryKey? fileAssocKey = registryKey4.CreateSubKey("FileAssociations", writable: true))
				{
					fileAssocKey?.SetValue(".htm", "3F.BrowserHTML", RegistryValueKind.String);
					fileAssocKey?.SetValue(".html", "3F.BrowserHTML", RegistryValueKind.String);
				}
			}
			RegisterProtocol("http", fullPath, command, icon);
			RegisterProtocol("https", fullPath, command, icon);
			using (RegistryKey htmlKey = Registry.CurrentUser.CreateSubKey("Software\\Classes\\3F.BrowserHTML", writable: true))
			{
				htmlKey.SetValue(string.Empty, "3F HTML Document", RegistryValueKind.String);
				using (RegistryKey htmlIconKey = htmlKey.CreateSubKey("DefaultIcon", writable: true))
				{
					htmlIconKey.SetValue(string.Empty, icon, RegistryValueKind.String);
				}
				using (RegistryKey htmlCmdKey = htmlKey.CreateSubKey("shell\\open\\command", writable: true))
				{
					htmlCmdKey.SetValue(string.Empty, command, RegistryValueKind.String);
				}
			}
			try
			{
				using RegistryKey? ffKey = Registry.CurrentUser.OpenSubKey("Software\\Classes\\FirefoxURL-308046B0AF4A39CB\\shell\\open\\command", writable: true);
				if (ffKey != null)
				{
					ffKey.SetValue(string.Empty, command, RegistryValueKind.String);
				}
			}
			catch { }
			using RegistryKey registryKey6 = Registry.CurrentUser.CreateSubKey("Software\\RegisteredApplications", writable: true) ?? throw new IOException("Could not open the current-user RegisteredApplications key.");
			registryKey6.SetValue(AppName, CapabilitiesPath, RegistryValueKind.String);
		}
		catch
		{
			using (RegistryKey? registryKey7 = Registry.CurrentUser.CreateSubKey(RegisteredApplicationsPath, writable: true))
			{
				if (text == null)
				{
					registryKey7?.DeleteValue(AppName, throwOnMissingValue: false);
				}
				else
				{
					registryKey7?.SetValue(AppName, text, RegistryValueKind.String);
				}
			}
			if (!flag2)
			{
				Registry.CurrentUser.DeleteSubKeyTree("Software\\Classes\\3F.BrowserURL.http", throwOnMissingSubKey: false);
			}
			if (!flag3)
			{
				Registry.CurrentUser.DeleteSubKeyTree("Software\\Classes\\3F.BrowserURL.https", throwOnMissingSubKey: false);
			}
			if (!flag)
			{
				Registry.CurrentUser.DeleteSubKeyTree(CapabilitiesPath, throwOnMissingSubKey: false);
			}
			throw;
		}
	}

	private static void ValidateCapabilitiesPath(string path, string? registeredPath)
	{
		using RegistryKey? capabilitiesKey = Registry.CurrentUser.OpenSubKey(path);
		if (capabilitiesKey == null)
		{
			return;
		}

		string? applicationName = capabilitiesKey.GetValue("ApplicationName") as string;
		if (applicationName != null && !string.Equals(applicationName, AppName, StringComparison.Ordinal))
		{
			throw new InvalidOperationException("The existing 3F capabilities belong to another application. They were left unchanged.");
		}
		if (applicationName == null && !string.Equals(registeredPath, path, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("An unrecognized 3F capabilities key already exists. It was left unchanged.");
		}

		using RegistryKey? urlAssociations = capabilitiesKey.OpenSubKey("URLAssociations");
		if (urlAssociations == null ||
			!string.Equals(urlAssociations.GetValue("http") as string, "3F.BrowserURL.http", StringComparison.OrdinalIgnoreCase) ||
			!string.Equals(urlAssociations.GetValue("https") as string, "3F.BrowserURL.https", StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("Existing 3F URL capabilities differ from this version. They were left unchanged.");
		}
	}

	private static void EnsureProtocolIsOwnedOrAbsent(string scheme, string executable)
	{
		string name = "Software\\Classes\\3F.BrowserURL." + scheme;
		using RegistryKey registryKey = Registry.CurrentUser.OpenSubKey(name);
		if (registryKey == null)
		{
			return;
		}
		using RegistryKey registryKey2 = registryKey.OpenSubKey("shell\\open\\command");
		string text = registryKey2?.GetValue(string.Empty) as string;
		if (string.IsNullOrWhiteSpace(text) || text.IndexOf(executable, StringComparison.OrdinalIgnoreCase) < 0)
		{
			throw new InvalidOperationException("An unrecognized " + scheme + " protocol registration already exists. It was left unchanged.");
		}
	}

	private static bool KeyExists(string path)
	{
		using RegistryKey registryKey = Registry.CurrentUser.OpenSubKey(path);
		return registryKey != null;
	}

	private static void RegisterProtocol(string scheme, string executable, string command, string icon)
	{
		string subkey = "Software\\Classes\\3F.BrowserURL." + scheme;
		using RegistryKey registryKey = Registry.CurrentUser.CreateSubKey(subkey, writable: true) ?? throw new IOException("Could not create the " + scheme + " protocol registration.");
		if (registryKey.OpenSubKey("shell\\open\\command")?.GetValue(string.Empty) is string text && text.IndexOf(executable, StringComparison.OrdinalIgnoreCase) < 0)
		{
			throw new InvalidOperationException("The existing " + scheme + " protocol registration points to a different executable. It was left unchanged.");
		}
		registryKey.SetValue(string.Empty, "3F Browser URL", RegistryValueKind.String);
		registryKey.SetValue("URL Protocol", string.Empty, RegistryValueKind.String);
		using (RegistryKey registryKey2 = registryKey.CreateSubKey("DefaultIcon", writable: true) ?? throw new IOException("Could not register the " + scheme + " icon."))
		{
			registryKey2.SetValue(string.Empty, icon, RegistryValueKind.String);
		}
		using RegistryKey registryKey3 = registryKey.CreateSubKey("shell\\open\\command", writable: true) ?? throw new IOException("Could not register the " + scheme + " command.");
		registryKey3.SetValue(string.Empty, command, RegistryValueKind.String);
	}
}

