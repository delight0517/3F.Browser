using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using _3F.Browser.Modules.Search;

namespace _3F.Browser.Modules.Appearance;

internal sealed class AppearanceDialog : Form
{
	private static readonly Color Canvas = Color.FromArgb(250, 247, 255);

	private static readonly Color Surface = Color.White;

	private static readonly Color Ink = Color.FromArgb(40, 29, 67);

	private static readonly Color Muted = Color.FromArgb(111, 101, 131);

	private static readonly Color DefaultAccent = Color.FromArgb(121, 80, 217);

	private readonly string _dataRoot;

	private readonly BrowserAppearance _current;

	private readonly Label _imageName = new Label();

	private readonly PictureBox _preview = new PictureBox();

	private readonly CheckBox _useWallpaper = new CheckBox();

	private readonly CheckBox _showShortcuts = new CheckBox();

	private readonly CheckBox _showWidgets = new CheckBox();

	private readonly CheckBox _scanSearchResults = new CheckBox();

	private readonly CheckBox _scanYoutubeFeed = new CheckBox();

	private readonly CheckBox _hideYoutubeResultsWhenBudgetExceeded = new CheckBox();

	private readonly CheckBox _nightMode = new CheckBox();

	private readonly ComboBox _font = new ComboBox();

	private readonly ComboBox _searchProvider = new ComboBox();

	private readonly NumericUpDown _fontSize = new NumericUpDown();

	private readonly Button _accentButton = new Button();

	private string? _selectedSource;

	private Color _accent = DefaultAccent;

	public BrowserAppearance? Result { get; private set; }

	public AppearanceDialog(string dataRoot, BrowserAppearance current)
	{
		_dataRoot = dataRoot;
		_current = current;
		Text = "3F 꾸미기";
		base.StartPosition = FormStartPosition.CenterParent;
		base.FormBorderStyle = FormBorderStyle.FixedDialog;
		base.MaximizeBox = false;
		base.MinimizeBox = false;
		base.ShowInTaskbar = false;
		base.ClientSize = new Size(700, 650);
		BackColor = Canvas;
		ForeColor = Ink;
		Font = new Font("Segoe UI", 9.5f);
		BuildLayout();
		LoadValues(current);
	}

	private void BuildLayout()
	{
		TableLayoutPanel tableLayoutPanel = new TableLayoutPanel
		{
			Dock = DockStyle.Fill,
			Padding = new Padding(24, 20, 24, 18),
			ColumnCount = 1,
			RowCount = 4,
			BackColor = Canvas
		};
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 66f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
		Panel panel = new Panel
		{
			Dock = DockStyle.Fill,
			BackColor = Canvas
		};
		panel.Controls.Add(new Label
		{
			Text = "3F를 내 취향대로",
			Font = new Font("Segoe UI", 20f, FontStyle.Bold),
			ForeColor = Ink,
			AutoSize = true,
			Location = new Point(0, 0)
		});
		panel.Controls.Add(new Label
		{
			Text = "배경, 색, 글꼴과 주소창 검색 엔진을 바꿔보세요.",
			Font = new Font("Segoe UI", 9.5f),
			ForeColor = Muted,
			AutoSize = true,
			Location = new Point(2, 36)
		});
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			Dock = DockStyle.Fill,
			FlowDirection = FlowDirection.TopDown,
			WrapContents = false,
			AutoScroll = true,
			BackColor = Canvas,
			Padding = new Padding(0, 4, 0, 10)
		};
		flowLayoutPanel.Controls.Add(BuildWallpaperCard());
		flowLayoutPanel.Controls.Add(BuildStyleCard());
		flowLayoutPanel.Controls.Add(BuildSearchCard());
		flowLayoutPanel.Controls.Add(BuildLayoutCard());
		Label control = new Label
		{
			Text = "검색 엔진은 주소창과 새 탭에서 사용됩니다. FocusFense 정책은 계속 적용됩니다.",
			Dock = DockStyle.Fill,
			TextAlign = ContentAlignment.MiddleLeft,
			ForeColor = Muted,
			Font = new Font("Segoe UI", 8.5f)
		};
		FlowLayoutPanel flowLayoutPanel2 = new FlowLayoutPanel
		{
			Dock = DockStyle.Fill,
			FlowDirection = FlowDirection.RightToLeft,
			BackColor = Canvas,
			Padding = new Padding(0, 8, 0, 0)
		};
		Button button = MakeButton("적용", DefaultAccent, emphasized: true);
		button.Click += Apply;
		Button button2 = MakeButton("취소", Surface, emphasized: false);
		button2.DialogResult = DialogResult.Cancel;
		flowLayoutPanel2.Controls.Add(button);
		flowLayoutPanel2.Controls.Add(button2);
		base.AcceptButton = button;
		base.CancelButton = button2;
		tableLayoutPanel.Controls.Add(panel, 0, 0);
		tableLayoutPanel.Controls.Add(flowLayoutPanel, 0, 1);
		tableLayoutPanel.Controls.Add(control, 0, 2);
		tableLayoutPanel.Controls.Add(flowLayoutPanel2, 0, 3);
		base.Controls.Add(tableLayoutPanel);
	}

	private Control BuildWallpaperCard()
	{
		Panel panel = Card(620, 184);
		panel.Controls.Add(SectionTitle("배경 이미지", 18));
		_preview.Location = new Point(18, 58);
		_preview.Size = new Size(190, 106);
		_preview.SizeMode = PictureBoxSizeMode.Zoom;
		_preview.BackColor = Color.FromArgb(241, 237, 250);
		_preview.BorderStyle = BorderStyle.FixedSingle;
		panel.Controls.Add(_preview);
		_imageName.Location = new Point(228, 62);
		_imageName.Size = new Size(365, 36);
		_imageName.Text = "선택된 이미지 없음";
		_imageName.ForeColor = Muted;
		_imageName.AutoEllipsis = true;
		panel.Controls.Add(_imageName);
		Button button = MakeButton("이미지 고르기", DefaultAccent, emphasized: true);
		button.Location = new Point(228, 103);
		button.Click += ChooseImage;
		panel.Controls.Add(button);
		Button button2 = MakeButton("기본 배경", Surface, emphasized: false);
		button2.Location = new Point(365, 103);
		button2.Click += delegate
		{
			_selectedSource = null;
			_useWallpaper.Checked = false;
			_imageName.Text = "선택된 이미지 없음";
			_preview.Image = null;
		};
		panel.Controls.Add(button2);
		_useWallpaper.Text = "새 탭에 이미지 배경 표시";
		_useWallpaper.AutoSize = true;
		_useWallpaper.Location = new Point(228, 146);
		_useWallpaper.ForeColor = Ink;
		panel.Controls.Add(_useWallpaper);
		return panel;
	}

	private Control BuildStyleCard()
	{
		Panel panel = Card(620, 132);
		panel.Controls.Add(SectionTitle("색과 글꼴", 18));
		panel.Controls.Add(FieldLabel("포인트 색", 18, 62));
		_accentButton.Text = "\u3000색 선택\u3000";
		_accentButton.Location = new Point(18, 83);
		_accentButton.Size = new Size(130, 34);
		_accentButton.FlatStyle = FlatStyle.Flat;
		_accentButton.FlatAppearance.BorderSize = 1;
		_accentButton.FlatAppearance.BorderColor = Color.FromArgb(220, 214, 233);
		_accentButton.Click += ChooseAccent;
		panel.Controls.Add(_accentButton);
		panel.Controls.Add(FieldLabel("글꼴", 178, 62));
		_font.DropDownStyle = ComboBoxStyle.DropDownList;
		_font.Location = new Point(178, 83);
		_font.Size = new Size(258, 32);
		ComboBox.ObjectCollection items = _font.Items;
		object[] items2 = (from n in FontFamily.Families.Select((FontFamily f) => f.Name).Distinct<string>(StringComparer.OrdinalIgnoreCase)
			orderby n
			select n).ToArray();
		items.AddRange(items2);
		panel.Controls.Add(_font);
		panel.Controls.Add(FieldLabel("크기", 465, 62));
		_fontSize.Location = new Point(465, 83);
		_fontSize.Size = new Size(92, 32);
		_fontSize.Minimum = 8m;
		_fontSize.Maximum = 16m;
		_fontSize.DecimalPlaces = 1;
		_fontSize.Increment = 0.5m;
		panel.Controls.Add(_fontSize);
		return panel;
	}

	private Control BuildLayoutCard()
	{
		Panel panel = Card(620, 204);
		panel.Controls.Add(SectionTitle("새 탭 구성", 18));
		_showShortcuts.Text = "바로가기 타일";
		_showShortcuts.Location = new Point(18, 54);
		_showShortcuts.AutoSize = true;
		_showShortcuts.ForeColor = Ink;
		panel.Controls.Add(_showShortcuts);
		_showWidgets.Text = "위젯 카드";
		_showWidgets.Location = new Point(230, 54);
		_showWidgets.AutoSize = true;
		_showWidgets.ForeColor = Ink;
		panel.Controls.Add(_showWidgets);
		_scanSearchResults.Text = "검색결과의 차단 도메인·키워드 검사";
		_scanSearchResults.Location = new Point(18, 88);
		_scanSearchResults.AutoSize = true;
		_scanSearchResults.ForeColor = Ink;
		_scanYoutubeFeed.Text = "YouTube 홈·검색 카드 검사";
		_scanYoutubeFeed.Location = new Point(230, 88);
		_scanYoutubeFeed.AutoSize = true;
		_scanYoutubeFeed.ForeColor = Ink;
		_hideYoutubeResultsWhenBudgetExceeded.Text = "공유 YouTube 시청 한도 소진 시 검색 영상 숨기기 (통계 제외 영상은 계속 표시)";
		_hideYoutubeResultsWhenBudgetExceeded.Location = new Point(18, 118);
		_hideYoutubeResultsWhenBudgetExceeded.AutoSize = true;
		_hideYoutubeResultsWhenBudgetExceeded.ForeColor = Ink;
		Label value = new Label
		{
			Text = "한도 초과 후 결과 카드만 숨깁니다. FocusFense 차단 규칙은 그대로 적용되며, 이 표시 옵션은 3F에 저장됩니다.",
			Location = new Point(18, 148),
			Size = new Size(580, 38),
			ForeColor = Muted
		};
		panel.Controls.Add(_scanSearchResults);
		panel.Controls.Add(_scanYoutubeFeed);
		panel.Controls.Add(_hideYoutubeResultsWhenBudgetExceeded);
		panel.Controls.Add(value);
		return panel;
	}

	private Control BuildSearchCard()
	{
		Panel panel = Card(620, 154);
		panel.Controls.Add(SectionTitle("주소창 검색 엔진 및 밤 모드", 18));
		_searchProvider.DropDownStyle = ComboBoxStyle.DropDownList;
		_searchProvider.Location = new Point(18, 60);
		_searchProvider.Size = new Size(230, 32);
		_searchProvider.DisplayMember = "Name";
		_searchProvider.ValueMember = "Id";
		_searchProvider.DataSource = SearchProviderCatalog.Options.ToList();
		panel.Controls.Add(_searchProvider);
		Label value = new Label
		{
			Text = "검색어는 선택한 엔진으로 이동하고,\n웹 주소는 입력한 사이트로 바로 이동합니다.",
			Location = new Point(270, 56),
			Size = new Size(320, 42),
			ForeColor = Muted
		};
		panel.Controls.Add(value);
		_nightMode.Text = "밤 모드 켜기 (Google 등 자체 다크 모드 우선 · 이미지/아이콘/포인트 컬러 보존)";
		_nightMode.Location = new Point(18, 108);
		_nightMode.AutoSize = true;
		_nightMode.ForeColor = Ink;
		panel.Controls.Add(_nightMode);
		return panel;
	}

	private void LoadValues(BrowserAppearance appearance)
	{
		BrowserAppearance appearance2 = appearance;
		_accent = ColorTranslator.FromHtml(appearance2.AccentHex);
		_accentButton.BackColor = _accent;
		_accentButton.ForeColor = AccessibleColor.ForegroundFor(_accent);
		_font.SelectedItem = _font.Items.Cast<string>().FirstOrDefault((string x) => string.Equals(x, appearance2.FontFamily, StringComparison.OrdinalIgnoreCase)) ?? "Segoe UI";
		_fontSize.Value = Math.Clamp((decimal)appearance2.FontSize, _fontSize.Minimum, _fontSize.Maximum);
		_searchProvider.SelectedValue = SearchProviderCatalog.Resolve(appearance2.SearchProvider).Id;
		_showShortcuts.Checked = appearance2.ShowShortcuts;
		_showWidgets.Checked = appearance2.ShowWidgets;
		_scanSearchResults.Checked = appearance2.EnableSearchResultScanning;
		_scanYoutubeFeed.Checked = appearance2.EnableYoutubeFeedScanning;
		_hideYoutubeResultsWhenBudgetExceeded.Checked = appearance2.HideYoutubeResultsWhenBudgetExceeded;
		_nightMode.Checked = appearance2.NightMode;
		_selectedSource = appearance2.BackgroundImagePath;
		_useWallpaper.Checked = !string.IsNullOrWhiteSpace(_selectedSource) && File.Exists(_selectedSource);
		if (_useWallpaper.Checked)
		{
			SetPreview(_selectedSource);
		}
		else
		{
			_imageName.Text = "선택된 이미지 없음";
		}
	}

	private void ChooseImage(object? sender, EventArgs e)
	{
		using OpenFileDialog openFileDialog = new OpenFileDialog
		{
			Title = "새 탭 배경 이미지 선택",
			Filter = "이미지 파일|*.png;*.jpg;*.jpeg;*.bmp|PNG|*.png|JPEG|*.jpg;*.jpeg|Bitmap|*.bmp",
			CheckFileExists = true,
			Multiselect = false
		};
		if (openFileDialog.ShowDialog(this) != DialogResult.OK)
		{
			return;
		}
		try
		{
			FileInfo fileInfo = new FileInfo(openFileDialog.FileName);
			if (fileInfo.Length <= 0 || fileInfo.Length > 15728640)
			{
				throw new InvalidDataException("Wallpaper images must be between 1 byte and 15 MB.");
			}
			using FileStream stream = File.OpenRead(openFileDialog.FileName);
			using Image image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
			if (image.Width > 12000 || image.Height > 12000 || (long)image.Width * (long)image.Height > 70000000)
			{
				throw new InvalidDataException("Image dimensions must be at most 12,000 px and 70 megapixels.");
			}
			_selectedSource = openFileDialog.FileName;
			_useWallpaper.Checked = true;
			SetPreview(openFileDialog.FileName);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidDataException || ex is OutOfMemoryException) ? 1 : 0) != 0)
		{
			MessageBox.Show(this, ex.Message, "이미지를 불러오지 못했어요", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
		}
	}

	private void SetPreview(string path)
	{
		try
		{
			using MemoryStream stream = new MemoryStream(File.ReadAllBytes(path));
			using Image original = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
			_preview.Image?.Dispose();
			_preview.Image = new Bitmap(original);
			_imageName.Text = Path.GetFileName(path);
			_imageName.ForeColor = Ink;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is OutOfMemoryException) ? 1 : 0) != 0)
		{
			_imageName.Text = "미리보기를 열 수 없는 이미지";
		}
	}

	private void ChooseAccent(object? sender, EventArgs e)
	{
		using ColorDialog colorDialog = new ColorDialog
		{
			Color = _accent,
			FullOpen = true,
			AnyColor = true
		};
		if (colorDialog.ShowDialog(this) == DialogResult.OK)
		{
			_accent = colorDialog.Color;
			_accentButton.BackColor = _accent;
			_accentButton.ForeColor = AccessibleColor.ForegroundFor(_accent);
		}
	}

	private void Apply(object? sender, EventArgs e)
	{
		try
		{
			string backgroundImagePath = null;
			if (_useWallpaper.Checked && !string.IsNullOrWhiteSpace(_selectedSource))
			{
				backgroundImagePath = AppearanceSettingsStore.CopyBackgroundImage(_dataRoot, _selectedSource);
			}
			Result = new BrowserAppearance(ColorTranslator.ToHtml(_accent), _font.SelectedItem?.ToString() ?? "Segoe UI", (float)_fontSize.Value, backgroundImagePath, _showShortcuts.Checked, _showWidgets.Checked, _searchProvider.SelectedValue?.ToString() ?? "google", _scanSearchResults.Checked || _scanYoutubeFeed.Checked, _scanSearchResults.Checked, _scanYoutubeFeed.Checked, _hideYoutubeResultsWhenBudgetExceeded.Checked, _nightMode.Checked);
			AppearanceSettingsStore.Save(_dataRoot, Result);
			base.DialogResult = DialogResult.OK;
			Close();
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidDataException || ex is OutOfMemoryException) ? 1 : 0) != 0)
		{
			MessageBox.Show(this, ex.Message, "설정을 저장하지 못했어요", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
	}

	protected override void OnFormClosed(FormClosedEventArgs e)
	{
		_preview.Image?.Dispose();
		base.OnFormClosed(e);
	}

	private static Panel Card(int width, int height)
	{
		Panel card = new Panel
		{
			Width = width,
			Height = height,
			BackColor = Surface,
			Margin = new Padding(0, 0, 0, 12)
		};
		card.Paint += delegate(object? _, PaintEventArgs e)
		{
			using Pen pen = new Pen(Color.FromArgb(227, 221, 239), 1f);
			using GraphicsPath path = RoundedRectangle(new Rectangle(0, 0, card.Width - 1, card.Height - 1), 12);
			e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
			e.Graphics.DrawPath(pen, path);
		};
		return card;
	}

	private static Label SectionTitle(string text, int top)
	{
		return new Label
		{
			Text = text,
			Location = new Point(18, top),
			AutoSize = true,
			Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
			ForeColor = Ink
		};
	}

	private static Label FieldLabel(string text, int left, int top)
	{
		return new Label
		{
			Text = text,
			Location = new Point(left, top),
			AutoSize = true,
			ForeColor = Muted
		};
	}

	private static Button MakeButton(string text, Color background, bool emphasized)
	{
		Button button = new Button();
		button.Text = text;
		button.AutoSize = true;
		button.FlatStyle = FlatStyle.Flat;
		button.BackColor = background;
		button.ForeColor = (emphasized ? Color.White : Ink);
		button.Font = new Font("Segoe UI", 9f, emphasized ? FontStyle.Bold : FontStyle.Regular);
		button.Padding = new Padding(14, 7, 14, 7);
		button.Margin = new Padding(6, 0, 0, 0);
		button.FlatAppearance.BorderSize = 1;
		button.FlatAppearance.BorderColor = Color.FromArgb(221, 215, 235);
		return button;
	}

	private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
	{
		GraphicsPath graphicsPath = new GraphicsPath();
		int num = radius * 2;
		graphicsPath.AddArc(bounds.Left, bounds.Top, num, num, 180f, 90f);
		graphicsPath.AddArc(bounds.Right - num, bounds.Top, num, num, 270f, 90f);
		graphicsPath.AddArc(bounds.Right - num, bounds.Bottom - num, num, num, 0f, 90f);
		graphicsPath.AddArc(bounds.Left, bounds.Bottom - num, num, num, 90f, 90f);
		graphicsPath.CloseFigure();
		return graphicsPath;
	}
}
