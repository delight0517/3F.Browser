using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace _3F.Browser.Modules.BrowserShell;

internal static class ThreeFPipeIdentity
{
	internal const string ProductionName = "3F.Browser.OnlyChat.v1";

	internal static string Resolve(string dataRoot)
	{
		string text = Path.GetFullPath(dataRoot).TrimEnd(Path.DirectorySeparatorChar);
		ReadOnlySpan<char> readOnlySpan = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
		char reference = Path.DirectorySeparatorChar;
		string value = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
		if (!text.StartsWith(value, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(text).StartsWith("3f-qa-", StringComparison.OrdinalIgnoreCase))
		{
			return "3F.Browser.OnlyChat.v1";
		}
		for (DirectoryInfo directoryInfo = new DirectoryInfo(text); directoryInfo != null; directoryInfo = directoryInfo.Parent)
		{
			if (directoryInfo.Exists && (directoryInfo.Attributes & FileAttributes.ReparsePoint) != 0)
			{
				throw new InvalidDataException("QA control profile must not use redirected directories.");
			}
		}
		string text2 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToUpperInvariant()))).ToLowerInvariant();
		return "3F.Browser.OnlyChat.v1.qa." + text2.Substring(0, 32);
	}
}
