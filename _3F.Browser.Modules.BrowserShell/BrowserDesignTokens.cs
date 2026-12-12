using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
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
		public string? Canvas { get; set; } = "#111215";


		[JsonPropertyName("surface")]
		public string? Surface { get; set; } = "#181A1F";


		[JsonPropertyName("raised")]
		public string? Raised { get; set; } = "#20232A";


		[JsonPropertyName("accent")]
		public string? Accent { get; set; } = "#4F8EF7";


		[JsonPropertyName("text")]
		public string? Text { get; set; } = "#EDF0F5";


		[JsonPropertyName("muted")]
		public string? Muted { get; set; } = "#8B929E";


		[JsonPropertyName("warning")]
		public string? Warning { get; set; } = "#E05D5D";


		[JsonPropertyName("border")]
		public string? Border { get; set; } = "#2C303A";


		[JsonPropertyName("fontFamily")]
		public string? FontFamily { get; set; } = "Segoe UI";


		[JsonPropertyName("fontSize")]
		public float FontSize { get; set; } = 9.5f;

	}

	private static readonly object Gate = new object();

	private readonly object _reloadGate = new object();

	private static BrowserDesignTokens? _current;

	private FileSystemWatcher? _watcher;

	private System.Threading.Timer? _timer;

	private string? _themePath;

	private string _version = "1.1.0";

	private string _hash = "";

	private long _generation;

	private string _fontFamily = "Segoe UI";

	private float _fontSize = 9.5f;

	private Color _canvas = ColorTranslator.FromHtml("#111215");

	private Color _surface = ColorTranslator.FromHtml("#181A1F");

	private Color _raised = ColorTranslator.FromHtml("#20232A");

	private Color _accent = ColorTranslator.FromHtml("#4F8EF7");

	private Color _text = ColorTranslator.FromHtml("#EDF0F5");

	private Color _muted = ColorTranslator.FromHtml("#8B929E");

	private Color _warning = ColorTranslator.FromHtml("#E05D5D");

	private Color _border = ColorTranslator.FromHtml("#2C303A");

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
		_timer = new System.Threading.Timer(delegate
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

	internal static void ApplyMenuTheme(ContextMenuStrip menu, bool lightOverride = false)
	{
		Color surface = lightOverride ? Color.White : Current.Surface;
		Color raised = lightOverride ? Color.FromArgb(228, 228, 232) : Current.Raised;
		Color border = lightOverride ? Color.FromArgb(212, 212, 218) : Current.Border;
		Color text = lightOverride ? Color.FromArgb(24, 24, 27) : Current.Text;
		Color muted = lightOverride ? Color.FromArgb(113, 113, 122) : Current.Muted;
		Color accent = Current.Accent;

		menu.ShowImageMargin = false;
		menu.BackColor = surface;
		menu.ForeColor = text;
		menu.Renderer = new StudioMenuRenderer(surface, raised, border, text, muted, accent);
		ApplyMenuItemsTheme(menu.Items, surface, text, muted, menu.Renderer);
	}

	private static void ApplyMenuItemsTheme(ToolStripItemCollection items, Color surface, Color text, Color muted, ToolStripRenderer renderer)
	{
		foreach (ToolStripItem item in items)
		{
			item.BackColor = surface;
			item.ForeColor = item.Enabled ? text : muted;
			if (item is ToolStripDropDownItem dropDownItem && dropDownItem.HasDropDownItems)
			{
				dropDownItem.DropDown.BackColor = surface;
				dropDownItem.DropDown.ForeColor = text;
				dropDownItem.DropDown.Renderer = renderer;
				if (dropDownItem.DropDown is ToolStripDropDownMenu dropDownMenu)
				{
					dropDownMenu.ShowImageMargin = false;
				}
				ApplyMenuItemsTheme(dropDownItem.DropDownItems, surface, text, muted, renderer);
			}
		}
	}

	private sealed class StudioMenuRenderer : ToolStripProfessionalRenderer
	{
		private readonly Color _surface;
		private readonly Color _raised;
		private readonly Color _border;
		private readonly Color _text;
		private readonly Color _muted;
		private readonly Color _accent;

		public StudioMenuRenderer(Color surface, Color raised, Color border, Color text, Color muted, Color accent)
			: base(new StudioColorTable(surface, raised, border))
		{
			_surface = surface;
			_raised = raised;
			_border = border;
			_text = text;
			_muted = muted;
			_accent = accent;
			RoundedEdges = false;
		}

		protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
		{
			using SolidBrush brush = new SolidBrush(_surface);
			e.Graphics.FillRectangle(brush, e.AffectedBounds);
		}

		protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
		{
			using Pen pen = new Pen(_border);
			Rectangle rect = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
			e.Graphics.DrawRectangle(pen, rect);
		}

		protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
		{
			Rectangle rect = new Rectangle(2, 1, e.Item.Width - 5, e.Item.Height - 2);
			if (e.Item.Selected && e.Item.Enabled)
			{
				using SolidBrush fill = new SolidBrush(_raised);
				using Pen pen = new Pen(_accent);
				e.Graphics.FillRectangle(fill, rect);
				e.Graphics.DrawRectangle(pen, rect);
				return;
			}
			using SolidBrush bg = new SolidBrush(_surface);
			e.Graphics.FillRectangle(bg, e.Item.ContentRectangle);
		}

		protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
		{
			e.TextColor = e.Item.Enabled ? _text : _muted;
			base.OnRenderItemText(e);
		}

		protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
		{
			e.ArrowColor = e.Item?.Enabled == false ? _muted : _text;
			base.OnRenderArrow(e);
		}

		protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
		{
			int y = e.Item.Height / 2;
			using Pen pen = new Pen(_border);
			e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
		}
	}

	private sealed class StudioColorTable : ProfessionalColorTable
	{
		private readonly Color _surface;
		private readonly Color _raised;
		private readonly Color _border;

		public StudioColorTable(Color surface, Color raised, Color border)
		{
			_surface = surface;
			_raised = raised;
			_border = border;
			UseSystemColors = false;
		}

		public override Color ToolStripDropDownBackground => _surface;
		public override Color MenuBorder => _border;
		public override Color MenuItemBorder => _raised;
		public override Color MenuItemSelected => _raised;
		public override Color MenuItemSelectedGradientBegin => _raised;
		public override Color MenuItemSelectedGradientEnd => _raised;
		public override Color ImageMarginGradientBegin => _surface;
		public override Color ImageMarginGradientMiddle => _surface;
		public override Color ImageMarginGradientEnd => _surface;
		public override Color SeparatorDark => _border;
		public override Color SeparatorLight => _border;
	}
}
