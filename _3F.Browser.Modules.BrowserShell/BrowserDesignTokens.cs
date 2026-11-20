using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using _3F.Browser.Modules.Appearance;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class BrowserDesignTokens : IDisposable
{
	private sealed class ThemeContract
	{
		[JsonPropertyName("moduleId")]
		public string Id { get; set; } = "3f.theme";


		[JsonPropertyName("apiVersion")]
		public int ApiVersion { get; set; } = 1;


		[JsonPropertyName("version")]
		public string? Version { get; set; } = "1.1.0";


		[JsonPropertyName("canvas")]
		public string? Canvas { get; set; } = "#F4F0FA";


		[JsonPropertyName("surface")]
		public string? Surface { get; set; } = "#FFF9FC";


		[JsonPropertyName("raised")]
		public string? Raised { get; set; } = "#FFFFFF";


		[JsonPropertyName("accent")]
		public string? Accent { get; set; } = "#7950D9";


		[JsonPropertyName("text")]
		public string? Text { get; set; } = "#20172C";


		[JsonPropertyName("muted")]
		public string? Muted { get; set; } = "#777082";


		[JsonPropertyName("warning")]
		public string? Warning { get; set; } = "#B54561";


		[JsonPropertyName("border")]
		public string? Border { get; set; } = "#D9D0E5";


		[JsonPropertyName("fontFamily")]
		public string? FontFamily { get; set; } = "Segoe UI";


		[JsonPropertyName("fontSize")]
		public float FontSize { get; set; } = 9.5f;

	}

	private static readonly object Gate = new object();

	private readonly object _reloadGate = new object();

	private static BrowserDesignTokens? _current;

	private FileSystemWatcher? _watcher;

	private Timer? _timer;

	private string? _themePath;

	private string _version = "1.1.0";

	private string _hash = "";

	private long _generation;

	private string _fontFamily = "Segoe UI";

	private float _fontSize = 9.5f;

	private Color _canvas = ColorTranslator.FromHtml("#F4F0FA");

	private Color _surface = ColorTranslator.FromHtml("#FFF9FC");

	private Color _raised = Color.White;

	private Color _accent = ColorTranslator.FromHtml("#7950D9");

	private Color _text = ColorTranslator.FromHtml("#20172C");

	private Color _muted = ColorTranslator.FromHtml("#777082");

	private Color _warning = ColorTranslator.FromHtml("#B54561");

	private Color _border = ColorTranslator.FromHtml("#D9D0E5");

	public static BrowserDesignTokens Current => _current ?? throw new InvalidOperationException("Theme module is not initialized.");

	public Color Canvas => _canvas;

	public Color Surface => _surface;

	public Color Raised => _raised;

	public Color Accent => _accent;

	public Color Text => _text;

	public Color Muted => _muted;

	public Color Warning => _warning;

	public Color Border => _border;

	public string Version => _version;

	public string FontFamily => _fontFamily;

	public float FontSize => _fontSize;

	public event Action? ThemeChanged;

	public event Action<string>? ReloadRejected;

	public static BrowserDesignTokens Create()
	{
		return _current = new BrowserDesignTokens();
	}

	public void Initialize(string dataRoot)
	{
		string text = Path.Combine(Path.GetFullPath(dataRoot), "Modules");
		Directory.CreateDirectory(text);
		_themePath = Path.Combine(text, "theme.v1.json");
		if (!File.Exists(_themePath))
		{
			WriteTheme(BrowserAppearance.Default, "1.1.0");
		}
		TryReload();
		_timer = new Timer(delegate
		{
			TryReload();
		}, null, -1, -1);
		_watcher = new FileSystemWatcher(text, "theme.v1.json")
		{
			NotifyFilter = (NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite),
			EnableRaisingEvents = true
		};
		_watcher.Changed += QueueReload;
		_watcher.Created += QueueReload;
		_watcher.Renamed += QueueReload;
	}

	public void SaveAppearance(string dataRoot, BrowserAppearance appearance)
	{
		string path = ((_themePath == null) ? "" : Path.GetDirectoryName(Path.GetDirectoryName(_themePath)));
		if (!string.Equals(Path.GetFullPath(dataRoot), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("Appearance belongs to a different 3F data root.");
		}
		WriteTheme(appearance, NextVersion(_version));
		TryReload();
	}

	private void QueueReload(object? sender, FileSystemEventArgs e)
	{
		lock (Gate)
		{
			_timer?.Change(350, -1);
		}
	}

	private void TryReload()
	{
		lock (_reloadGate)
		{
			TryReloadCore();
		}
	}

	private void TryReloadCore()
	{
		string themePath = _themePath;
		if (themePath == null)
		{
			return;
		}
		try
		{
			byte[] array = File.ReadAllBytes(themePath);
			string text = Convert.ToHexString(SHA256.HashData(array)).ToLowerInvariant();
			if (_generation <= 0 || !string.Equals(text, _hash, StringComparison.Ordinal))
			{
				ThemeContract themeContract = JsonSerializer.Deserialize<ThemeContract>(array, new JsonSerializerOptions
				{
					PropertyNameCaseInsensitive = true
				});
				if (themeContract == null || themeContract.Id != "3f.theme" || themeContract.ApiVersion != 1 || !Regex.IsMatch(themeContract.Version ?? "", "^[0-9]+\\.[0-9]+\\.[0-9]+$"))
				{
					throw new InvalidDataException("Theme contract is invalid.");
				}
				if (_generation > 0 && (!System.Version.TryParse(_version, out Version result) || !System.Version.TryParse(themeContract.Version, out Version result2) || result2 <= result))
				{
					throw new InvalidDataException("Theme version is stale; a newer module version is already active.");
				}
				Color[] array2 = new Color[8]
				{
					Parse(themeContract.Canvas),
					Parse(themeContract.Surface),
					Parse(themeContract.Raised),
					Parse(themeContract.Accent),
					Parse(themeContract.Text),
					Parse(themeContract.Muted),
					Parse(themeContract.Warning),
					Parse(themeContract.Border)
				};
				string font = themeContract.FontFamily ?? "Segoe UI";
				float fontSize = themeContract.FontSize;
				bool flag = ((fontSize < 8f || fontSize > 16f) ? true : false);
				if (flag || !System.Drawing.FontFamily.Families.Any((FontFamily f) => string.Equals(f.Name, font, StringComparison.OrdinalIgnoreCase)))
				{
					throw new InvalidDataException("Theme font is unavailable or outside supported size.");
				}
				_canvas = array2[0];
				_surface = array2[1];
				_raised = array2[2];
				_accent = array2[3];
				_text = array2[4];
				_muted = array2[5];
				_warning = array2[6];
				_border = array2[7];
				_version = themeContract.Version;
				_fontFamily = font;
				_fontSize = themeContract.FontSize;
				_hash = text;
				_generation++;
				WriteStatus("applied", null);
				this.ThemeChanged?.Invoke();
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidDataException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			WriteStatus("rejected", ex.GetType().Name);
			this.ReloadRejected?.Invoke("Theme update held · " + ex.GetType().Name);
		}
	}

	private void WriteTheme(BrowserAppearance a, string version)
	{
		string text = _themePath ?? throw new InvalidOperationException("Theme module is not initialized.");
		ThemeContract value = new ThemeContract
		{
			Version = version,
			Accent = a.AccentHex,
			FontFamily = a.FontFamily,
			FontSize = a.FontSize
		};
		string text2 = text + ".tmp-" + Guid.NewGuid().ToString("N");
		File.WriteAllText(text2, JsonSerializer.Serialize(value, new JsonSerializerOptions
		{
			WriteIndented = true
		}));
		File.Move(text2, text, overwrite: true);
	}

	private void WriteStatus(string state, string? error)
	{
		try
		{
			var value = new
			{
				moduleId = "3f.theme",
				apiVersion = 1,
				state = state,
				version = _version,
				sourceSha256 = _hash,
				generation = _generation,
				processId = Environment.ProcessId,
				error = error
			};
			File.WriteAllText(Path.Combine(Path.GetDirectoryName(_themePath), "theme.runtime.json"), JsonSerializer.Serialize(value, new JsonSerializerOptions
			{
				WriteIndented = true
			}));
		}
		catch (IOException)
		{
		}
	}

	private static Color Parse(string? value)
	{
		if (value == null || !Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$"))
		{
			throw new InvalidDataException("Invalid palette color.");
		}
		return ColorTranslator.FromHtml(value);
	}

	private static string NextVersion(string value)
	{
		string[] array = value.Split('.');
		if (array.Length != 3 || !int.TryParse(array[2], out var result))
		{
			return "1.1.1";
		}
		return $"{array[0]}.{array[1]}.{result + 1}";
	}

	public void Dispose()
	{
		_watcher?.Dispose();
		_timer?.Dispose();
	}
}
