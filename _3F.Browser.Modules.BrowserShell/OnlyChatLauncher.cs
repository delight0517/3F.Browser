using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace _3F.Browser.Modules.BrowserShell;

internal static class OnlyChatLauncher
{
	private const string ExecutableName = "Only Chat.exe";

	private const string InstallFolderPrefix = "OnlyChat-Electron-";

	internal static bool TryLaunch(out string error)
	{
		string text = ResolveExecutable();
		if (text == null)
		{
			error = "Only Chat 설치본을 찾을 수 없습니다. Only Chat을 설치한 뒤 다시 시도해 주세요.";
			return false;
		}
		try
		{
			Process.Start(new ProcessStartInfo
			{
				FileName = text,
				UseShellExecute = true,
				WorkingDirectory = Path.GetDirectoryName(text)
			});
			error = string.Empty;
			return true;
		}
		catch (Exception ex) when (((ex is InvalidOperationException || ex is Win32Exception || ex is IOException) ? 1 : 0) != 0)
		{
			error = "Only Chat을 열지 못했습니다 (" + ex.GetType().Name + "). 설치 상태를 확인한 뒤 다시 시도해 주세요.";
			return false;
		}
	}

	internal static string? ResolveExecutable()
	{
		string fullPath = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));
		string text = FindRunningExecutable(fullPath);
		if (text != null)
		{
			return text;
		}
		try
		{
			return (from folder in Directory.EnumerateDirectories(fullPath, "OnlyChat-Electron-*", SearchOption.TopDirectoryOnly)
				select new
				{
					Folder = folder,
					Version = ParseInstallVersion(folder),
					Executable = Path.Combine(folder, "Only Chat.exe")
				} into candidate
				where (object)candidate.Version != null && File.Exists(candidate.Executable)
				orderby candidate.Version descending
				select Path.GetFullPath(candidate.Executable)).FirstOrDefault();
		}
		catch (Exception ex) when (((ex is DirectoryNotFoundException || ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
			return null;
		}
	}

	private static string? FindRunningExecutable(string programsRoot)
	{
		Process[] processesByName = Process.GetProcessesByName(Path.GetFileNameWithoutExtension("Only Chat.exe"));
		foreach (Process process in processesByName)
		{
			using (process)
			{
				try
				{
					string text = process.MainModule?.FileName;
					if (text != null && IsSupportedInstall(text, programsRoot))
					{
						return Path.GetFullPath(text);
					}
				}
				catch (Exception ex) when (((ex is InvalidOperationException || ex is Win32Exception || ex is NotSupportedException) ? 1 : 0) != 0)
				{
				}
			}
		}
		return null;
	}

	private static bool IsSupportedInstall(string path, string programsRoot)
	{
		string fullPath = Path.GetFullPath(path);
		ReadOnlySpan<char> readOnlySpan = programsRoot.TrimEnd(Path.DirectorySeparatorChar);
		char reference = Path.DirectorySeparatorChar;
		string value = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
		if (!fullPath.StartsWith(value, StringComparison.OrdinalIgnoreCase) || !string.Equals(Path.GetFileName(fullPath), "Only Chat.exe", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		string fileName = Path.GetFileName(Path.GetDirectoryName(fullPath));
		if (fileName != null)
		{
			return (object)ParseInstallVersion(fileName) != null;
		}
		return false;
	}

	private static Version? ParseInstallVersion(string folder)
	{
		string fileName = Path.GetFileName(folder);
		if (!fileName.StartsWith("OnlyChat-Electron-", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string text = fileName;
		int length = "OnlyChat-Electron-".Length;
		if (!Version.TryParse(text.Substring(length, text.Length - length), out Version result))
		{
			return null;
		}
		return result;
	}
}
