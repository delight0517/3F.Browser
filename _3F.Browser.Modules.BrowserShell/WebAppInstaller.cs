using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class WebAppSpec
{
	public string Id { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public string StartUrl { get; set; } = string.Empty;
	public string PrimaryHost { get; set; } = string.Empty;
	public List<string> AllowedTopLevelHosts { get; set; } = new List<string>();
	public List<string> AllowedSubresourceSuffixes { get; set; } = new List<string>();
	public string IconPath { get; set; } = string.Empty;
	public DateTimeOffset InstalledAtUtc { get; set; } = DateTimeOffset.UtcNow;

	public bool IsYouTubeMusic =>
		PrimaryHost.Equals("music.youtube.com", StringComparison.OrdinalIgnoreCase)
		|| Id.Equals("youtube-music", StringComparison.OrdinalIgnoreCase);

	public bool IsTopLevelNavigationAllowed(string? rawUrl)
	{
		if (string.IsNullOrWhiteSpace(rawUrl))
		{
			return false;
		}
		if (rawUrl.Equals("about:blank", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri) || uri == null)
		{
			return false;
		}
		if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
			&& !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		if (!string.IsNullOrEmpty(uri.UserInfo))
		{
			return false;
		}

		string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
		if (string.IsNullOrEmpty(host))
		{
			return false;
		}

		// Explicitly block general YouTube / Google escapes when locked to YouTube Music
		if (IsYouTubeMusic)
		{
			if (host == "youtube.com"
				|| host == "www.youtube.com"
				|| host == "m.youtube.com"
				|| host == "youtu.be"
				|| host == "studio.youtube.com"
				|| host == "tv.youtube.com"
				|| host == "kids.youtube.com"
				|| host == "youtube-nocookie.com"
				|| host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
		}

		foreach (string allowed in AllowedTopLevelHosts)
		{
			string normalized = allowed.Trim().TrimStart('.').ToLowerInvariant();
			if (string.IsNullOrEmpty(normalized))
			{
				continue;
			}
			if (host.Equals(normalized, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
			if (normalized == "music.youtube.com" && host.EndsWith(".music.youtube.com", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	public bool IsSubresourceAllowed(string? rawUrl)
	{
		if (string.IsNullOrWhiteSpace(rawUrl))
		{
			return false;
		}
		if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri) || uri == null)
		{
			return true;
		}
		string scheme = uri.Scheme.ToLowerInvariant();
		if (scheme == "devtools" || scheme == "chrome" || scheme == "file")
		{
			return false;
		}
		if (scheme == "data" || scheme == "blob" || scheme == "about" || scheme == "chrome-extension")
		{
			return true;
		}
		if (scheme != "http" && scheme != "https" && scheme != "ws" && scheme != "wss")
		{
			return false;
		}

		string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
		if (IsTopLevelNavigationAllowed("https://" + host + "/"))
		{
			return true;
		}

		if (IsYouTubeMusic)
		{
			foreach (string suffix in AllowedSubresourceSuffixes)
			{
				string norm = suffix.Trim().TrimStart('.').ToLowerInvariant();
				if (host == norm || host.EndsWith("." + norm, StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}
			// Allow YouTube Music's own player scripts, BotGuard, and CDN endpoints
			// while keeping top-level www.youtube.com navigation and /embed/ strictly blocked.
			string path = uri.AbsolutePath.ToLowerInvariant();
			if ((host == "www.youtube.com" || host == "s.youtube.com")
				&& (path.StartsWith("/s/player/") || path.StartsWith("/youtubei/") || path.StartsWith("/api/") || path == "/iframe_api" || path == "/ptracking"))
			{
				return true;
			}
			if (host == "www.google.com" && (path.StartsWith("/js/") || path.StartsWith("/recaptcha/")))
			{
				return true;
			}
			if (host == "gvt1.com" || host.EndsWith(".gvt1.com", StringComparison.OrdinalIgnoreCase)
				|| host == "gvt2.com" || host.EndsWith(".gvt2.com", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
			return false;
		}

		return true;
	}
}

internal static class WebAppInstaller
{
	[DllImport("shell32.dll")]
	private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

	private static readonly HttpClient Http = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(8)
	};

	public static string GetAppsDirectory(string? dataRoot = null)
	{
		string root = string.IsNullOrWhiteSpace(dataRoot)
			? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3F")
			: dataRoot;
		return Path.Combine(root, "Apps");
	}

	public static WebAppSpec CreateSpec(string rawUrl, string? customName = null, string? customId = null)
	{
		if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri)
			|| (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
			|| string.IsNullOrWhiteSpace(uri.Host))
		{
			throw new ArgumentException("유효한 http/https 웹 앱 URL이 아닙니다.", nameof(rawUrl));
		}

		string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
		bool isYtMusic = host == "music.youtube.com" || host.EndsWith(".music.youtube.com", StringComparison.OrdinalIgnoreCase);

		string id = !string.IsNullOrWhiteSpace(customId)
			? SanitizeId(customId)
			: (isYtMusic ? "youtube-music" : SanitizeId(host));

		string name = !string.IsNullOrWhiteSpace(customName)
			? customName.Trim()
			: (isYtMusic ? "YouTube Music" : host);

		var allowedTopLevel = new List<string>();
		var allowedSubresources = new List<string>();

		if (isYtMusic)
		{
			allowedTopLevel.AddRange(new[]
			{
				"music.youtube.com",
				"accounts.google.com",
				"accounts.youtube.com",
				"consent.youtube.com",
				"consent.google.com"
			});
			allowedSubresources.AddRange(new[]
			{
				"music.youtube.com",
				"googlevideo.com",
				"ytimg.com",
				"ggpht.com",
				"googleusercontent.com",
				"gstatic.com",
				"googleapis.com",
				"play.google.com",
				"ogs.google.com",
				"accounts.google.com",
				"accounts.youtube.com",
				"consent.youtube.com",
				"consent.google.com"
			});
		}
		else
		{
			allowedTopLevel.Add(host);
			if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
			{
				allowedTopLevel.Add(host.Substring(4));
			}
			else
			{
				allowedTopLevel.Add("www." + host);
			}
			allowedTopLevel.AddRange(new[]
			{
				"accounts.google.com",
				"login.microsoftonline.com",
				"appleid.apple.com"
			});
		}

		return new WebAppSpec
		{
			Id = id,
			Name = name,
			StartUrl = uri.AbsoluteUri,
			PrimaryHost = host,
			AllowedTopLevelHosts = allowedTopLevel.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
			AllowedSubresourceSuffixes = allowedSubresources.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
			InstalledAtUtc = DateTimeOffset.UtcNow
		};
	}

	public static WebAppSpec? TryLoadSpec(string dataRoot, string? appId, string? appUrl, string? appName)
	{
		if (!string.IsNullOrWhiteSpace(appId))
		{
			string path = Path.Combine(GetAppsDirectory(dataRoot), SanitizeId(appId) + ".json");
			if (File.Exists(path))
			{
				try
				{
					WebAppSpec? loaded = JsonSerializer.Deserialize<WebAppSpec>(File.ReadAllText(path, Encoding.UTF8));
					if (loaded != null && !string.IsNullOrWhiteSpace(loaded.StartUrl))
					{
						return loaded;
					}
				}
				catch
				{
				}
			}
		}

		if (!string.IsNullOrWhiteSpace(appUrl))
		{
			return CreateSpec(appUrl, appName, appId);
		}
		return null;
	}

	public static (WebAppSpec Spec, string DesktopShortcutPath, string StartMenuShortcutPath) InstallWebApp(
		string dataRoot,
		string rawUrl,
		string? customName = null,
		string? customId = null)
	{
		WebAppSpec spec = CreateSpec(rawUrl, customName, customId);
		string appsDir = GetAppsDirectory(dataRoot);
		string iconsDir = Path.Combine(appsDir, "icons");
		Directory.CreateDirectory(appsDir);
		Directory.CreateDirectory(iconsDir);

		string iconPath = Path.Combine(iconsDir, spec.Id + ".ico");
		EnsureAppIcon(spec, iconPath);
		spec.IconPath = iconPath;

		string manifestPath = Path.Combine(appsDir, spec.Id + ".json");
		string json = JsonSerializer.Serialize(spec, new JsonSerializerOptions { WriteIndented = true });
		File.WriteAllText(manifestPath, json, Encoding.UTF8);

		string exePath = Environment.ProcessPath ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "3F.Browser.exe");
		string args = $"--app=\"{spec.StartUrl}\" --app-id=\"{spec.Id}\" --app-name=\"{spec.Name}\"";

		string safeFileName = SanitizeFileName(spec.Name) + ".lnk";
		string desktopShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), safeFileName);
		string startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "3F Apps");
		Directory.CreateDirectory(startMenuDir);
		string startMenuShortcut = Path.Combine(startMenuDir, safeFileName);

		CreateShortcut(desktopShortcut, exePath, args, iconPath, $"{spec.Name} (3F App)");
		CreateShortcut(startMenuShortcut, exePath, args, iconPath, $"{spec.Name} (3F App)");

		try
		{
			SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
		}
		catch
		{
		}

		Program.QaLog($"3F WebApp installed id={spec.Id} name={spec.Name} url={spec.StartUrl} shortcut={desktopShortcut}");
		return (spec, desktopShortcut, startMenuShortcut);
	}

	private static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string iconPath, string description)
	{
		Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
		if (shellType == null)
		{
			throw new InvalidOperationException("WScript.Shell COM object unavailable");
		}
		dynamic shell = Activator.CreateInstance(shellType)!;
		try
		{
			dynamic shortcut = shell.CreateShortcut(shortcutPath);
			shortcut.TargetPath = targetPath;
			shortcut.Arguments = arguments;
			shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath) ?? string.Empty;
			shortcut.Description = description;
			if (File.Exists(iconPath))
			{
				shortcut.IconLocation = iconPath + ", 0";
			}
			shortcut.Save();
			Marshal.FinalReleaseComObject(shortcut);
		}
		finally
		{
			Marshal.FinalReleaseComObject(shell);
		}
	}

	private static void EnsureAppIcon(WebAppSpec spec, string iconPath)
	{
		try
		{
			if (spec.IsYouTubeMusic)
			{
				CreateYouTubeMusicTileIcon(iconPath);
				return;
			}
			if (TryDownloadFaviconAsIco(spec.StartUrl, iconPath))
			{
				return;
			}
		}
		catch
		{
		}
		CreateGenericTileIcon(spec.Name, iconPath);
	}

	private static bool TryDownloadFaviconAsIco(string startUrl, string iconPath)
	{
		if (!Uri.TryCreate(startUrl, UriKind.Absolute, out Uri? baseUri))
		{
			return false;
		}
		string faviconUrl = $"{baseUri.Scheme}://{baseUri.Authority}/favicon.ico";
		byte[] bytes = Http.GetByteArrayAsync(faviconUrl).GetAwaiter().GetResult();
		if (bytes == null || bytes.Length < 64)
		{
			return false;
		}
		using MemoryStream ms = new MemoryStream(bytes);
		using Bitmap src = new Bitmap(ms);
		WritePngIco(src, iconPath);
		return true;
	}

	private static void CreateYouTubeMusicTileIcon(string iconPath)
	{
		using Bitmap bmp = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
		using (Graphics g = Graphics.FromImage(bmp))
		{
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.Clear(Color.Transparent);

			// Dark Dune Basalt rounded app tile + crimson ring
			using (GraphicsPath tilePath = CreateRoundedRectPath(new Rectangle(12, 12, 232, 232), 48))
			using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(24, 21, 18)))
			using (Pen borderPen = new Pen(Color.FromArgb(225, 29, 72), 8f))
			{
				g.FillPath(bgBrush, tilePath);
				g.DrawPath(borderPen, tilePath);
			}

			// Inner YouTube Music red circle
			using (SolidBrush circleBrush = new SolidBrush(Color.FromArgb(239, 35, 60)))
			{
				g.FillEllipse(circleBrush, 52, 42, 152, 152);
			}
			using (Pen innerRing = new Pen(Color.FromArgb(245, 239, 230), 6f))
			{
				g.DrawEllipse(innerRing, 72, 62, 112, 112);
			}

			// Play triangle
			Point[] tri =
			{
				new Point(113, 94),
				new Point(113, 142),
				new Point(155, 118)
			};
			using (SolidBrush playBrush = new SolidBrush(Color.FromArgb(245, 239, 230)))
			{
				g.FillPolygon(playBrush, tri);
			}

			// Bottom badge: [3F MUSIC]
			using (SolidBrush badgeBrush = new SolidBrush(Color.FromArgb(212, 136, 78)))
			using (GraphicsPath badgePath = CreateRoundedRectPath(new Rectangle(46, 200, 164, 30), 10))
			using (Font font = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel))
			using (SolidBrush textBrush = new SolidBrush(Color.FromArgb(24, 21, 18)))
			using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
			{
				g.FillPath(badgeBrush, badgePath);
				g.DrawString("3F YT MUSIC", font, textBrush, new RectangleF(46, 200, 164, 30), sf);
			}
		}
		WritePngIco(bmp, iconPath);
	}

	private static void CreateGenericTileIcon(string appName, string iconPath)
	{
		using Bitmap bmp = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
		using (Graphics g = Graphics.FromImage(bmp))
		{
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.Clear(Color.Transparent);

			using (GraphicsPath tilePath = CreateRoundedRectPath(new Rectangle(12, 12, 232, 232), 48))
			using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(24, 21, 18)))
			using (Pen borderPen = new Pen(Color.FromArgb(212, 136, 78), 8f))
			{
				g.FillPath(bgBrush, tilePath);
				g.DrawPath(borderPen, tilePath);
			}

			string letter = string.IsNullOrWhiteSpace(appName) ? "3F" : appName.Substring(0, 1).ToUpperInvariant();
			using (Font font = new Font("Segoe UI", 104f, FontStyle.Bold, GraphicsUnit.Pixel))
			using (SolidBrush textBrush = new SolidBrush(Color.FromArgb(245, 239, 230)))
			using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
			{
				g.DrawString(letter, font, textBrush, new RectangleF(12, 12, 232, 232), sf);
			}
		}
		WritePngIco(bmp, iconPath);
	}

	private static void WritePngIco(Bitmap source, string iconPath)
	{
		int[] sizes = new[] { 256, 64, 32 };
		var pngEntries = new List<(int Size, byte[] Data)>();

		foreach (int size in sizes)
		{
			using Bitmap resized = new Bitmap(size, size, PixelFormat.Format32bppArgb);
			using (Graphics g = Graphics.FromImage(resized))
			{
				g.InterpolationMode = InterpolationMode.HighQualityBicubic;
				g.SmoothingMode = SmoothingMode.HighQuality;
				g.DrawImage(source, 0, 0, size, size);
			}
			using MemoryStream ms = new MemoryStream();
			resized.Save(ms, ImageFormat.Png);
			pngEntries.Add((size, ms.ToArray()));
		}

		using FileStream fs = new FileStream(iconPath, FileMode.Create, FileAccess.Write);
		using BinaryWriter bw = new BinaryWriter(fs);

		// ICONDIR
		bw.Write((ushort)0); // Reserved
		bw.Write((ushort)1); // Type: 1 = ICO
		bw.Write((ushort)pngEntries.Count);

		int offset = 6 + (16 * pngEntries.Count);
		foreach ((int size, byte[] data) in pngEntries)
		{
			bw.Write((byte)(size >= 256 ? 0 : size));
			bw.Write((byte)(size >= 256 ? 0 : size));
			bw.Write((byte)0); // Color count
			bw.Write((byte)0); // Reserved
			bw.Write((ushort)1); // Planes
			bw.Write((ushort)32); // BitCount
			bw.Write(data.Length);
			bw.Write(offset);
			offset += data.Length;
		}

		foreach ((_, byte[] data) in pngEntries)
		{
			bw.Write(data);
		}
	}

	private static GraphicsPath CreateRoundedRectPath(Rectangle rect, int radius)
	{
		GraphicsPath path = new GraphicsPath();
		int d = radius * 2;
		path.AddArc(rect.X, rect.Y, d, d, 180, 90);
		path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
		path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
		path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
		path.CloseFigure();
		return path;
	}

	private static string SanitizeId(string value)
	{
		string clean = Regex.Replace(value.Trim().ToLowerInvariant(), @"[^a-z0-9\-_]+", "-").Trim('-');
		return string.IsNullOrEmpty(clean) ? "webapp" : clean;
	}

	private static string SanitizeFileName(string value)
	{
		char[] invalid = Path.GetInvalidFileNameChars();
		string clean = new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
		return string.IsNullOrEmpty(clean) ? "3F Web App" : clean;
	}
}
