using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace _3F.Browser.Modules.BrowserShell;

internal static class ChromiumSessionRestoreBlocker
{
	internal static void PurgeBeforeCefInit(string dataRoot)
	{
		if (string.IsNullOrWhiteSpace(dataRoot))
		{
			return;
		}
		int deletedSessions = 0;
		int patchedPrefs = 0;
		string[] profileDirs = new string[3]
		{
			Path.Combine(dataRoot, "Profile", "Default"),
			Path.Combine(dataRoot, "Profile", "Cache"),
			Path.Combine(dataRoot, "Profile", "Cache", "Default")
		};
		string[] legacySessionFiles = new string[4] { "Current Session", "Current Tabs", "Last Session", "Last Tabs" };
		foreach (string profileDir in profileDirs)
		{
			if (!Directory.Exists(profileDir))
			{
				continue;
			}
			string sessionsDir = Path.Combine(profileDir, "Sessions");
			if (Directory.Exists(sessionsDir))
			{
				try
				{
					foreach (string file in Directory.EnumerateFiles(sessionsDir))
					{
						string name = Path.GetFileName(file);
						if (name.StartsWith("Session_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Tabs_", StringComparison.OrdinalIgnoreCase))
						{
							try
							{
								File.Delete(file);
								deletedSessions++;
							}
							catch
							{
							}
						}
					}
				}
				catch
				{
				}
			}
			foreach (string legacyName in legacySessionFiles)
			{
				string legacyPath = Path.Combine(profileDir, legacyName);
				if (File.Exists(legacyPath))
				{
					try
					{
						File.Delete(legacyPath);
						deletedSessions++;
					}
					catch
					{
					}
				}
			}
			string prefsPath = Path.Combine(profileDir, "Preferences");
			if (File.Exists(prefsPath) && TryPatchPreferences(prefsPath))
			{
				patchedPrefs++;
			}
		}
		Program.QaLog($"Chromium session restore purge completed deletedFiles={deletedSessions} patchedPreferences={patchedPrefs}");
	}

	private static bool TryPatchPreferences(string prefsPath)
	{
		try
		{
			string raw = File.ReadAllText(prefsPath);
			JsonNode? rootNode = JsonNode.Parse(raw);
			if (rootNode is not JsonObject root)
			{
				return false;
			}
			if (root["profile"] is not JsonObject profileObj)
			{
				profileObj = new JsonObject();
				root["profile"] = profileObj;
			}
			profileObj["exit_type"] = "Normal";
			profileObj["exited_cleanly"] = true;

			string tmp = prefsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
			File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
			File.Move(tmp, prefsPath, overwrite: true);
			return true;
		}
		catch
		{
			return false;
		}
	}
}
