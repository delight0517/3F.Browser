using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using _3F.Browser.Modules.Appearance;
using _3F.Browser.Modules.BrowserShell;

namespace _3F.Browser.Modules.Extensions;

internal sealed class ExtensionManagerDialog : Form
{
	private readonly string _dataRoot;

	private readonly ListView _list = new ListView();

	private readonly Label _message = new Label();

	public ExtensionManagerDialog(string dataRoot)
	{
		_dataRoot = dataRoot;
		Text = "3F 확장 프로그램";
		base.StartPosition = FormStartPosition.CenterParent;
		base.Size = new Size(740, 520);
		MinimumSize = new Size(620, 420);
		BackColor = BrowserDesignTokens.Current.Canvas;
		ForeColor = BrowserDesignTokens.Current.Text;
		Font = new Font(BrowserDesignTokens.Current.FontFamily, BrowserDesignTokens.Current.FontSize);
		Label control = new Label
		{
			Text = "확장 프로그램",
			Dock = DockStyle.Top,
			Height = 46,
			Font = new Font(BrowserDesignTokens.Current.FontFamily, 19f, FontStyle.Bold),
			ForeColor = BrowserDesignTokens.Current.Text
		};
		_message.Text = "확장을 등록하면 다음 3F 실행 때 불러오기를 시도합니다. 등록만으로 모든 기능의 호환성을 보장하지 않습니다. Chrome Web Store 직접 설치는 지원하지 않습니다.";
		_message.Dock = DockStyle.Top;
		_message.Height = 58;
		_message.ForeColor = BrowserDesignTokens.Current.Muted;
		_list.Dock = DockStyle.Fill;
		_list.View = View.Details;
		_list.FullRowSelect = true;
		_list.BorderStyle = BorderStyle.FixedSingle;
		_list.BackColor = BrowserDesignTokens.Current.Raised;
		_list.ForeColor = BrowserDesignTokens.Current.Text;
		_list.Columns.Add("이름", 240);
		_list.Columns.Add("버전", 100);
		_list.Columns.Add("Manifest", 95);
		_list.Columns.Add("상태", 200);
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			Dock = DockStyle.Bottom,
			Height = 56,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Padding(0, 8, 0, 0),
			BackColor = BrowserDesignTokens.Current.Canvas
		};
		Button button = MakeButton("닫기", BrowserDesignTokens.Current.Raised, accent: false);
		Button button2 = MakeButton("선택 제거", Color.FromArgb(255, 235, 241), accent: false);
		Button button3 = MakeButton("압축 해제된 확장 불러오기", BrowserDesignTokens.Current.Accent, accent: true);
		button.Click += delegate
		{
			Close();
		};
		button2.Click += delegate
		{
			RemoveSelected();
		};
		button3.Click += delegate
		{
			AddFromFolder();
		};
		flowLayoutPanel.Controls.Add(button);
		flowLayoutPanel.Controls.Add(button2);
		flowLayoutPanel.Controls.Add(button3);
		TableLayoutPanel tableLayoutPanel = new TableLayoutPanel
		{
			Dock = DockStyle.Fill,
			ColumnCount = 1,
			RowCount = 4,
			Padding = new Padding(20),
			BackColor = BrowserDesignTokens.Current.Canvas
		};
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 60f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
		tableLayoutPanel.Controls.Add(control, 0, 0);
		tableLayoutPanel.Controls.Add(_message, 0, 1);
		tableLayoutPanel.Controls.Add(_list, 0, 2);
		tableLayoutPanel.Controls.Add(flowLayoutPanel, 0, 3);
		base.Controls.Add(tableLayoutPanel);
		RefreshExtensions();
	}

	private void AddFromFolder()
	{
		using FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog
		{
			Description = "manifest.json이 들어 있는 확장 폴더를 선택하세요.",
			UseDescriptionForTitle = true,
			ShowNewFolderButton = false
		};
		if (folderBrowserDialog.ShowDialog(this) != DialogResult.OK)
		{
			return;
		}
		try
		{
			ExtensionCandidate item = ExtensionStore.Inspect(folderBrowserDialog.SelectedPath);
			string value = ((item.Permissions.Count == 0) ? "없음" : string.Join(", ", item.Permissions));
			string value2 = ((item.HostPermissions.Count == 0) ? "없음" : string.Join(", ", item.HostPermissions));
			if (MessageBox.Show(this, $"{item.Name} {item.Version}\nManifest v{item.ManifestVersion}\n\n권한: {value}\n사이트 접근: {value2}\n\n실행되는 경우 확장 코드는 페이지와 브라우저 데이터에 접근할 수 있습니다. 3F 목록에 등록할까요? 등록하면 다음 3F 실행 때 불러오기를 시도합니다.", "확장 출처와 권한 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation) == DialogResult.Yes)
			{
				ExtensionStore.Add(_dataRoot, folderBrowserDialog.SelectedPath, item);
				ExtensionRegistration extensionRegistration = ExtensionStore.ReadInstalled(_dataRoot).FirstOrDefault((ExtensionRegistration x) => x.Sha256 == item.SourceHash);
				_message.Text = (((object)extensionRegistration == null) ? "확장 저장 결과를 확인하지 못했습니다." : "확장을 등록했습니다. 다음 3F 실행 때 불러오기를 시도합니다.");
				RefreshExtensions();
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is JsonException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			_message.Text = "확장을 불러오지 못했습니다 · " + ex.GetType().Name;
		}
	}

	private void RemoveSelected()
	{
		if (_list.SelectedItems.Count == 0)
		{
			return;
		}
		object tag = _list.SelectedItems[0].Tag;
		string id = tag as string;
		if (id != null && MessageBox.Show(this, "확장을 3F 목록에서 제거할까요? 현재 실행 중인 확장은 3F를 다시 시작할 때까지 계속 동작할 수 있습니다.", "확장 제거", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
		{
			ExtensionStore.ReadInstalled(_dataRoot).FirstOrDefault((ExtensionRegistration x) => x.Id == id);
			ExtensionStore.Remove(_dataRoot, id);
			_message.Text = "확장을 목록에서 제거했습니다. 이미 실행 중이면 3F를 다시 시작한 뒤 적용됩니다.";
			RefreshExtensions();
		}
	}

	private void RefreshExtensions()
	{
		_list.Items.Clear();
		foreach (ExtensionRegistration item in ExtensionStore.ReadInstalled(_dataRoot))
		{
			ListViewItem listViewItem = new ListViewItem(item.Name)
			{
				Tag = item.Id
			};
			listViewItem.SubItems.Add(item.Version);
			listViewItem.SubItems.Add($"v{item.ManifestVersion}");
			listViewItem.SubItems.Add("등록됨 · 다음 실행 시도");
			_list.Items.Add(listViewItem);
		}
		if (_list.Items.Count == 0)
		{
			ListViewItem listViewItem2 = new ListViewItem("등록된 확장이 없습니다.");
			listViewItem2.SubItems.AddRange(new string[3] { "", "", "" });
			_list.Items.Add(listViewItem2);
		}
	}

	private static Button MakeButton(string text, Color background, bool accent)
	{
		Button button = new Button();
		button.Text = text;
		button.AutoSize = true;
		button.FlatStyle = FlatStyle.Flat;
		button.BackColor = background;
		button.ForeColor = (accent ? AccessibleColor.ForegroundFor(background) : BrowserDesignTokens.Current.Text);
		button.Padding = new Padding(12, 6, 12, 6);
		button.Margin = new Padding(5, 0, 0, 0);
		button.FlatAppearance.BorderSize = 1;
		button.FlatAppearance.BorderColor = BrowserDesignTokens.Current.Border;
		return button;
	}
}
