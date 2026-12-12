using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using _3F.Browser.Modules.Appearance;
using _3F.Browser.Modules.FocusFense;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class WildcardBlockDialog : Form
{
	private readonly TextBox _currentUrlBox = new TextBox();
	private readonly TextBox _patternBox = new TextBox();
	private readonly TextBox _wildcardSearchBox = new TextBox();
	private readonly Label _activeRuleCountLabel = new Label();
	private IReadOnlyList<WildcardBlockRule> _allActiveRules = Array.Empty<WildcardBlockRule>();
	private readonly CheckBox _matchTitleCheckBox = new CheckBox();
	private readonly CheckBox _matchUrlCheckBox = new CheckBox();
	private readonly Label _validationLabel = new Label();
	private readonly ListView _activeRulesList = new ListView();
	private readonly Button _editSelectedRuleButton = new Button();
	private readonly Button _confirmButton = new Button();
	private readonly Button _cancelButton = new Button();
	private readonly CancellationTokenSource _dialogCts = new CancellationTokenSource();

	private bool _saving;
	private WildcardBlockRule? _ruleBeingEdited;

	internal IReadOnlyList<WildcardBlockRule> CreatedRules { get; private set; } = Array.Empty<WildcardBlockRule>();

	internal WildcardBlockRule? CreatedRule => CreatedRules.Count > 0 ? CreatedRules[0] : null;

	internal WildcardBlockRule? ReplacedRule { get; private set; }

	internal string PatternTextForQa { get => _patternBox.Text; set => _patternBox.Text = value; }

	internal bool MatchTitleCheckedForQa { get => _matchTitleCheckBox.Checked; set => _matchTitleCheckBox.Checked = value; }

	internal bool MatchUrlCheckedForQa { get => _matchUrlCheckBox.Checked; set => _matchUrlCheckBox.Checked = value; }

	internal bool ConfirmEnabledForQa => _confirmButton.Enabled;

	internal int ActiveRuleCountForQa => _allActiveRules.Count;

	internal int VisibleRuleCountForQa => _activeRulesList.Items.Count;

	internal string SearchTextForQa { get => _wildcardSearchBox.Text; set => _wildcardSearchBox.Text = value; }

	public WildcardBlockDialog(string? currentUrl, string? initialPattern, IReadOnlyList<WildcardBlockRule> activeRules)
	{
		BrowserDesignTokens tokens = BrowserDesignTokens.Current;
		Text = "FF 와일드카드 규칙 검색 · 추가";
		StartPosition = FormStartPosition.CenterParent;
		FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = false;
		MinimizeBox = false;
		ShowInTaskbar = false;
		ClientSize = new Size(560, 540);
		BackColor = tokens.Canvas;
		ForeColor = tokens.Text;
		Font = new Font(tokens.FontFamily, tokens.FontSize);

		TableLayoutPanel root = new TableLayoutPanel
		{
			Dock = DockStyle.Fill,
			ColumnCount = 1,
			RowCount = 9,
			Padding = new Padding(16),
			BackColor = Color.Transparent
		};
		root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		for (int i = 0; i < 6; i++)
		{
			root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		}
		root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

		Label introLabel = new Label
		{
			Text = "현재 사이트 URL 일부 또는 키워드를 입력해 개인 계정에서 숨김·차단합니다.",
			AutoSize = true,
			MaximumSize = new Size(524, 0),
			Margin = new Padding(0, 0, 0, 10),
			ForeColor = tokens.Muted
		};
		root.Controls.Add(introLabel, 0, 0);

		TableLayoutPanel currentUrlPanel = new TableLayoutPanel
		{
			Dock = DockStyle.Top,
			AutoSize = true,
			ColumnCount = 1,
			RowCount = 2,
			Margin = new Padding(0, 0, 0, 8)
		};
		currentUrlPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		currentUrlPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		currentUrlPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		currentUrlPanel.Controls.Add(new Label
		{
			Text = "현재 접속 사이트 URL",
			AutoSize = true,
			Margin = new Padding(0, 0, 0, 4)
		}, 0, 0);
		_currentUrlBox.ReadOnly = true;
		_currentUrlBox.Dock = DockStyle.Top;
		_currentUrlBox.BackColor = tokens.Surface;
		_currentUrlBox.ForeColor = tokens.Muted;
		_currentUrlBox.BorderStyle = BorderStyle.FixedSingle;
		_currentUrlBox.Text = string.IsNullOrWhiteSpace(currentUrl) ? "(열린 웹페이지 없음)" : currentUrl;
		currentUrlPanel.Controls.Add(_currentUrlBox, 0, 1);
		root.Controls.Add(currentUrlPanel, 0, 1);

		TableLayoutPanel patternPanel = new TableLayoutPanel
		{
			Dock = DockStyle.Top,
			AutoSize = true,
			ColumnCount = 1,
			RowCount = 2,
			Margin = new Padding(0, 0, 0, 10)
		};
		patternPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		patternPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		patternPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		patternPanel.Controls.Add(new Label
		{
			Text = "와일드카드 URL 또는 키워드 (줄바꿈·쉼표로 여러 개 입력 가능)",
			AutoSize = true,
			Margin = new Padding(0, 0, 0, 4)
		}, 0, 0);
		_patternBox.Dock = DockStyle.Top;
		_patternBox.Multiline = true;
		_patternBox.AcceptsReturn = true;
		_patternBox.ScrollBars = ScrollBars.Vertical;
		_patternBox.Height = 76;
		_patternBox.BackColor = tokens.Raised;
		_patternBox.ForeColor = tokens.Text;
		_patternBox.PlaceholderText = "예: yandong 또는 여러 줄 붙여넣기\r\nhttps://boards.4chan.org/aco/\r\nhttps://boards.4chan.org/y/";
		string? seed = !string.IsNullOrWhiteSpace(initialPattern)
			? initialPattern.Trim()
			: WildcardBlockRule.SuggestPatternFromUrl(currentUrl);
		_patternBox.Text = seed ?? string.Empty;
		_patternBox.TextChanged += delegate
		{
			UpdateValidationState();
		};
		patternPanel.Controls.Add(_patternBox, 0, 1);
		root.Controls.Add(patternPanel, 0, 2);

		GroupBox optionsGroup = new GroupBox
		{
			Text = "차단 및 숨김 옵션 (체크박스 1개 이상 선택)",
			Dock = DockStyle.Top,
			AutoSize = true,
			Padding = new Padding(12, 8, 12, 10),
			Margin = new Padding(0, 0, 0, 8),
			ForeColor = tokens.Text,
			BackColor = tokens.Surface
		};
		FlowLayoutPanel optionsFlow = new FlowLayoutPanel
		{
			Dock = DockStyle.Fill,
			AutoSize = true,
			FlowDirection = FlowDirection.TopDown,
			WrapContents = false
		};
		_matchTitleCheckBox.Text = "1. Title에 포함 시 검색 기록에서 숨기기";
		_matchTitleCheckBox.AutoSize = true;
		_matchTitleCheckBox.Checked = true;
		_matchTitleCheckBox.Margin = new Padding(0, 2, 0, 6);
		_matchTitleCheckBox.CheckedChanged += delegate
		{
			UpdateValidationState();
		};

		_matchUrlCheckBox.Text = "2. URL에 포함 시 차단 및 숨기기";
		_matchUrlCheckBox.AutoSize = true;
		_matchUrlCheckBox.Checked = true;
		_matchUrlCheckBox.Margin = new Padding(0, 0, 0, 2);
		_matchUrlCheckBox.CheckedChanged += delegate
		{
			UpdateValidationState();
		};

		optionsFlow.Controls.Add(_matchTitleCheckBox);
		optionsFlow.Controls.Add(_matchUrlCheckBox);
		optionsGroup.Controls.Add(optionsFlow);
		root.Controls.Add(optionsGroup, 0, 3);

		_validationLabel.AutoSize = true;
		_validationLabel.MaximumSize = new Size(524, 0);
		_validationLabel.Margin = new Padding(0, 0, 0, 8);
		_validationLabel.ForeColor = tokens.Warning;
		root.Controls.Add(_validationLabel, 0, 4);

		_activeRuleCountLabel.AutoSize = true;
		_activeRuleCountLabel.Margin = new Padding(0, 2, 0, 4);
		_activeRuleCountLabel.Text = $"FF 와일드카드 규칙 검색 · {activeRules.Count}개";
		root.Controls.Add(_activeRuleCountLabel, 0, 5);

		_wildcardSearchBox.Dock = DockStyle.Fill;
		_wildcardSearchBox.BackColor = tokens.Raised;
		_wildcardSearchBox.ForeColor = tokens.Text;
		_wildcardSearchBox.PlaceholderText = "FF 규칙 검색 (예: pinterest)";
		_wildcardSearchBox.AccessibleName = "FF 와일드카드 규칙 검색";
		_wildcardSearchBox.TextChanged += delegate { RefreshActiveRulesList(); };
		root.Controls.Add(_wildcardSearchBox, 0, 6);

		_activeRulesList.Dock = DockStyle.Fill;
		_activeRulesList.View = View.Details;
		_activeRulesList.FullRowSelect = true;
		_activeRulesList.GridLines = true;
		_activeRulesList.HeaderStyle = ColumnHeaderStyle.Nonclickable;
		_activeRulesList.BackColor = tokens.Raised;
		_activeRulesList.ForeColor = tokens.Text;
		_activeRulesList.Columns.Add("와일드카드 패턴", 320);
		_activeRulesList.Columns.Add("적용 옵션", 180);
		PopulateActiveRules(activeRules);
		_activeRulesList.SelectedIndexChanged += delegate { UpdateValidationState(); };
		_activeRulesList.DoubleClick += delegate { LoadSelectedRuleForEditing(); };
		root.Controls.Add(_activeRulesList, 0, 7);

		FlowLayoutPanel buttons = new FlowLayoutPanel
		{
			Dock = DockStyle.Fill,
			AutoSize = true,
			FlowDirection = FlowDirection.RightToLeft,
			WrapContents = false,
			Margin = new Padding(0, 10, 0, 0)
		};
		_editSelectedRuleButton.Text = "선택 규칙 수정";
		_editSelectedRuleButton.AutoSize = true;
		_editSelectedRuleButton.MinimumSize = new Size(120, 34);
		_editSelectedRuleButton.FlatStyle = FlatStyle.Flat;
		_editSelectedRuleButton.BackColor = tokens.Surface;
		_editSelectedRuleButton.ForeColor = tokens.Text;
		_editSelectedRuleButton.Enabled = false;
		_editSelectedRuleButton.Click += delegate { LoadSelectedRuleForEditing(); };
		buttons.Controls.Add(_editSelectedRuleButton);

		_confirmButton.Text = "확인";
		_confirmButton.AutoSize = true;
		_confirmButton.MinimumSize = new Size(104, 34);
		_confirmButton.FlatStyle = FlatStyle.Flat;
		_confirmButton.FlatAppearance.BorderSize = 0;
		_confirmButton.BackColor = tokens.Accent;
		_confirmButton.ForeColor = AccessibleColor.ForegroundFor(tokens.Accent);
		_confirmButton.Cursor = Cursors.Hand;
		_confirmButton.Margin = new Padding(8, 0, 0, 0);
		_confirmButton.Click += OnConfirmClick;

		_cancelButton.Text = "취소";
		_cancelButton.AutoSize = true;
		_cancelButton.MinimumSize = new Size(88, 34);
		_cancelButton.DialogResult = DialogResult.Cancel;
		_cancelButton.FlatStyle = FlatStyle.Flat;
		_cancelButton.BackColor = tokens.Surface;
		_cancelButton.ForeColor = tokens.Text;
		_cancelButton.Cursor = Cursors.Hand;

		buttons.Controls.Add(_confirmButton);
		buttons.Controls.Add(_cancelButton);
		root.Controls.Add(buttons, 0, 8);

		Controls.Add(root);
		AcceptButton = _confirmButton;
		CancelButton = _cancelButton;

		UpdateValidationState();
	}

	private void PopulateActiveRules(IReadOnlyList<WildcardBlockRule> activeRules)
	{
		_allActiveRules = activeRules.ToArray();
		RefreshActiveRulesList();
	}

	private void RefreshActiveRulesList()
	{
		string query = _wildcardSearchBox.Text.Normalize(NormalizationForm.FormKC).Trim();
		WildcardBlockRule[] matches = _allActiveRules
			.Where(rule => query.Length == 0
				|| rule.Pattern.Contains(query, StringComparison.OrdinalIgnoreCase)
				|| rule.ScopeLabel.Contains(query, StringComparison.OrdinalIgnoreCase))
			.ToArray();

		_activeRuleCountLabel.Text = query.Length == 0
			? $"FF 와일드카드 규칙 검색 · {_allActiveRules.Count}개"
			: $"검색 결과 {matches.Length} / {_allActiveRules.Count}개 · 검색어: {query}";

		_activeRulesList.BeginUpdate();
		_activeRulesList.Items.Clear();
		foreach (WildcardBlockRule rule in matches)
		{
			ListViewItem item = new ListViewItem(rule.Pattern) { Tag = rule };
			item.SubItems.Add(rule.ScopeLabel);
			_activeRulesList.Items.Add(item);
		}
		if (matches.Length == 0)
		{
			ListViewItem empty = new ListViewItem(query.Length == 0 ? "등록된 와일드카드 규칙이 없습니다." : "일치하는 FF 와일드카드 규칙이 없습니다. 규칙이 없다는 뜻이지, Pinterest가 차단됐다는 뜻은 아닙니다.");
			empty.SubItems.Add("새 규칙은 위 입력란에 적어 추가할 수 있습니다.");
			empty.ForeColor = BrowserDesignTokens.Current.Muted;
			_activeRulesList.Items.Add(empty);
		}
		_activeRulesList.EndUpdate();
	}

	private void LoadSelectedRuleForEditing()
	{
		if (_activeRulesList.SelectedItems.Count != 1 || _activeRulesList.SelectedItems[0].Tag is not WildcardBlockRule rule || _saving) return;
		_ruleBeingEdited = rule;
		_patternBox.Text = rule.Pattern;
		_matchTitleCheckBox.Checked = rule.MatchTitle;
		_matchUrlCheckBox.Checked = rule.MatchUrl;
		_validationLabel.ForeColor = BrowserDesignTokens.Current.Muted;
		_validationLabel.Text = $"선택한 규칙을 수정합니다. 저장 전에 기존 FF 보호 일정이 유지되는지 확인합니다: {rule.ScopeLabel}";
		UpdateValidationState();
	}

	private void UpdateValidationState()
	{
		if (_saving)
		{
			_confirmButton.Enabled = false;
			_cancelButton.Enabled = false;
			_editSelectedRuleButton.Enabled = false;
			_patternBox.Enabled = false;
			_matchTitleCheckBox.Enabled = false;
			_matchUrlCheckBox.Enabled = false;
			return;
		}
		_cancelButton.Enabled = true;
		_editSelectedRuleButton.Enabled = _ruleBeingEdited == null && _activeRulesList.SelectedItems.Count == 1 && _activeRulesList.SelectedItems[0].Tag is WildcardBlockRule;
		_confirmButton.Text = _ruleBeingEdited == null ? "추가" : "수정 예약";
		_patternBox.Enabled = true;
		_matchTitleCheckBox.Enabled = true;
		_matchUrlCheckBox.Enabled = true;

		IReadOnlyList<WildcardBlockRule> parsedRules = Array.Empty<WildcardBlockRule>();
		string? error;
		bool valid = _ruleBeingEdited != null
			? WildcardBlockRule.TryCreate(_patternBox.Text, _matchTitleCheckBox.Checked, _matchUrlCheckBox.Checked, out _, out error)
			: WildcardBlockRule.TryCreateMany(_patternBox.Text, _matchTitleCheckBox.Checked, _matchUrlCheckBox.Checked, out parsedRules, out error);
		_confirmButton.Enabled = valid;
		if (_ruleBeingEdited == null && valid && parsedRules.Count > 1)
		{
			_confirmButton.Text = $"{parsedRules.Count}개 추가";
			_validationLabel.ForeColor = BrowserDesignTokens.Current.Accent;
			_validationLabel.Text = $"{parsedRules.Count}개의 와일드카드 URL/키워드가 한 번에 추가됩니다.";
			return;
		}
		_validationLabel.ForeColor = BrowserDesignTokens.Current.Warning;
		_validationLabel.Text = valid ? string.Empty : (error ?? string.Empty);
	}

	private async void OnConfirmClick(object? sender, EventArgs e)
	{
		if (_saving)
		{
			return;
		}
		if (_ruleBeingEdited is WildcardBlockRule oldRule)
		{
			if (!WildcardBlockRule.TryCreate(
				_patternBox.Text,
				_matchTitleCheckBox.Checked,
				_matchUrlCheckBox.Checked,
				out WildcardBlockRule? singleRule,
				out string? singleError) || singleRule == null)
			{
				_validationLabel.ForeColor = BrowserDesignTokens.Current.Warning;
				_validationLabel.Text = singleError ?? "입력값을 확인해 주세요.";
				return;
			}
			_saving = true;
			_validationLabel.ForeColor = BrowserDesignTokens.Current.Muted;
			_validationLabel.Text = "기존 규칙은 유지하고 FF의 3시간 뒤 수정 예약을 등록하는 중...";
			UpdateValidationState();
			try
			{
				(bool ok, string message) = await FocusFenseWildcardBlockClient.ReplaceRuleAsync(oldRule, singleRule, _dialogCts.Token).ConfigureAwait(true);
				if (ok)
				{
					ReplacedRule = oldRule;
					CreatedRules = new[] { singleRule };
					DialogResult = DialogResult.OK;
					Close();
					return;
				}
				_saving = false;
				UpdateValidationState();
				_validationLabel.ForeColor = BrowserDesignTokens.Current.Warning;
				_validationLabel.Text = message;
			}
			catch (OperationCanceledException)
			{
			}
			return;
		}

		if (!WildcardBlockRule.TryCreateMany(
			_patternBox.Text,
			_matchTitleCheckBox.Checked,
			_matchUrlCheckBox.Checked,
			out IReadOnlyList<WildcardBlockRule> rules,
			out string? error) || rules.Count == 0)
		{
			_validationLabel.ForeColor = BrowserDesignTokens.Current.Warning;
			_validationLabel.Text = error ?? "입력값을 확인해 주세요.";
			return;
		}
		_saving = true;
		_validationLabel.ForeColor = BrowserDesignTokens.Current.Muted;
		_validationLabel.Text = rules.Count == 1
			? "새 FF 와일드카드 규칙을 저장하는 중..."
			: $"새 FF 와일드카드 규칙 {rules.Count}개를 순서대로 저장하는 중...";
		UpdateValidationState();
		try
		{
			List<WildcardBlockRule> added = new List<WildcardBlockRule>();
			string? lastError = null;
			for (int i = 0; i < rules.Count; i++)
			{
				WildcardBlockRule item = rules[i];
				if (rules.Count > 1)
				{
					_validationLabel.Text = $"저장 중 ({i + 1}/{rules.Count}): {item.Pattern}";
				}
				(bool ok, string message) = await FocusFenseWildcardBlockClient.AddRuleAsync(item, _dialogCts.Token).ConfigureAwait(true);
				if (ok)
				{
					added.Add(item);
				}
				else
				{
					lastError = $"{item.Pattern}: {message}";
				}
			}
			if (added.Count > 0 && lastError == null)
			{
				ReplacedRule = null;
				CreatedRules = added;
				DialogResult = DialogResult.OK;
				Close();
				return;
			}
			if (added.Count > 0)
			{
				ReplacedRule = null;
				CreatedRules = added;
				DialogResult = DialogResult.OK;
				Close();
				return;
			}
			_saving = false;
			UpdateValidationState();
			_validationLabel.ForeColor = BrowserDesignTokens.Current.Warning;
			_validationLabel.Text = lastError ?? "규칙을 저장하지 못했습니다.";
		}
		catch (OperationCanceledException)
		{
		}
	}

	protected override void OnFormClosed(FormClosedEventArgs e)
	{
		_dialogCts.Cancel();
		_dialogCts.Dispose();
		base.OnFormClosed(e);
	}
}


