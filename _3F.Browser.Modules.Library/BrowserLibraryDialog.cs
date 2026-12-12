using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using _3F.Browser.Modules.BrowserShell;

namespace _3F.Browser.Modules.Library;

internal sealed class BrowserLibraryDialog : Form
{
	private readonly BrowserLibraryStore _store;

	private readonly bool _history;

	private readonly string? _currentTitle;

	private readonly string? _currentUrl;

	private readonly Action<string> _navigate;

	private readonly Func<HistoryEntry, bool>? _historyFilter;

	private readonly ListView _items = new ListView();

	private readonly TextBox _searchBox = new TextBox();

	private readonly Label _countLabel = new Label();

	private Button? _removeFilteredButton;

	internal int ListedItemCountForQa => _items.Items.Count;

	public BrowserLibraryDialog(BrowserLibraryStore store, bool history, string? currentTitle, string? currentUrl, Action<string> navigate, Func<HistoryEntry, bool>? historyFilter = null)
	{
		_store = store;
		_history = history;
		_currentTitle = currentTitle;
		_currentUrl = currentUrl;
		_navigate = navigate;
		_historyFilter = historyFilter;
		Text = (history ? "3F 방문 기록" : "3F 즐겨찾기");
		base.StartPosition = FormStartPosition.CenterParent;
		MinimumSize = new Size(680, 420);
		base.Size = new Size(900, 580);
		BackColor = BrowserDesignTokens.Current.Canvas;
		ForeColor = BrowserDesignTokens.Current.Text;
		Font = new Font(BrowserDesignTokens.Current.FontFamily, BrowserDesignTokens.Current.FontSize);
		_items.Dock = DockStyle.Fill;
		_items.View = View.Details;
		_items.FullRowSelect = true;
		_items.HideSelection = false;
		_items.Columns.Add("Title", 280);
		_items.Columns.Add("Address", 380);
		if (history)
		{
			_items.Columns.Add("Visited", 150);
		}
		_items.DoubleClick += delegate
		{
			OpenSelected();
		};
		_items.KeyDown += delegate(object? _, KeyEventArgs e)
		{
			if (e.KeyCode == Keys.Delete)
			{
				RemoveSelected();
				e.Handled = true;
			}
			else if (e.KeyCode == Keys.Return)
			{
				OpenSelected();
				e.Handled = true;
			}
		};
		ContextMenuStrip contextMenu = new ContextMenuStrip();
		contextMenu.Items.Add("열기", null, delegate
		{
			OpenSelected();
		});
		contextMenu.Items.Add("선택 삭제 (Del)", null, delegate
		{
			RemoveSelected();
		});
		if (history)
		{
			contextMenu.Items.Add(new ToolStripSeparator());
			contextMenu.Items.Add("전체 기록 삭제", null, delegate
			{
				ConfirmAndClearHistory();
			});
		}
		_items.ContextMenuStrip = contextMenu;
		BrowserDesignTokens.ApplyMenuTheme(contextMenu);

		Panel searchBar = new Panel
		{
			Dock = DockStyle.Top,
			Height = 44,
			Padding = new Padding(10, 8, 10, 6),
			BackColor = BrowserDesignTokens.Current.Surface
		};
		_searchBox.Dock = DockStyle.Fill;
		_searchBox.Font = new Font(BrowserDesignTokens.Current.FontFamily, 10f);
		_searchBox.PlaceholderText = history ? "방문 기록 검색 (제목 · URL)..." : "즐겨찾기 검색 (제목 · URL)...";
		_searchBox.TextChanged += delegate
		{
			RefreshItems();
		};
		Button clearSearchBtn = new Button
		{
			Text = "✕",
			Dock = DockStyle.Right,
			Width = 34,
			FlatStyle = FlatStyle.Flat
		};
		clearSearchBtn.FlatAppearance.BorderSize = 0;
		clearSearchBtn.Click += delegate
		{
			_searchBox.Clear();
			_searchBox.Focus();
		};
		_countLabel.Dock = DockStyle.Right;
		_countLabel.Width = 76;
		_countLabel.TextAlign = ContentAlignment.MiddleRight;
		_countLabel.ForeColor = BrowserDesignTokens.Current.Muted;
		searchBar.Controls.Add(_searchBox);
		searchBar.Controls.Add(clearSearchBtn);
		searchBar.Controls.Add(_countLabel);

		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			Dock = DockStyle.Bottom,
			Height = 50,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Padding(8),
			WrapContents = false
		};
		Button button = new Button
		{
			Text = "닫기",
			AutoSize = true
		};
		button.Click += delegate
		{
			Close();
		};
		flowLayoutPanel.Controls.Add(button);
		Button button2 = new Button
		{
			Text = "선택 삭제",
			AutoSize = true
		};
		button2.Click += delegate
		{
			RemoveSelected();
		};
		flowLayoutPanel.Controls.Add(button2);
		if (history)
		{
			_removeFilteredButton = new Button
			{
				Text = "검색 결과 삭제",
				AutoSize = true,
				Visible = false
			};
			_removeFilteredButton.Click += delegate
			{
				RemoveListedItems();
			};
			flowLayoutPanel.Controls.Add(_removeFilteredButton);

			Button button3 = new Button
			{
				Text = "전체 기록 삭제",
				AutoSize = true
			};
			button3.Click += delegate
			{
				ConfirmAndClearHistory();
			};
			flowLayoutPanel.Controls.Add(button3);
		}
		else
		{
			Button button4 = new Button
			{
				Text = "현재 페이지 즐겨찾기",
				AutoSize = true,
				Enabled = IsWebUrl(_currentUrl)
			};
			button4.Click += delegate
			{
				_store.AddBookmark(_currentTitle, _currentUrl);
				RefreshItems();
			};
			flowLayoutPanel.Controls.Add(button4);
		}
		base.KeyPreview = true;
		base.KeyDown += delegate(object? _, KeyEventArgs e)
		{
			if (e.Control && e.KeyCode == Keys.F)
			{
				_searchBox.Focus();
				_searchBox.SelectAll();
				e.Handled = true;
			}
			else if (e.KeyCode == Keys.Escape)
			{
				Close();
				e.Handled = true;
			}
		};
		base.Controls.Add(_items);
		base.Controls.Add(searchBar);
		base.Controls.Add(flowLayoutPanel);
		RefreshItems();
	}

	private void ConfirmAndClearHistory()
	{
		if (MessageBox.Show(this, "모든 방문 기록을 삭제하시겠습니까?", "3F 방문 기록 삭제", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
		{
			_store.ClearHistory();
			RefreshItems();
		}
	}

	private void RemoveListedItems()
	{
		string[] urls = (from ListViewItem item in _items.Items
			select item.Tag as string into url
			where !string.IsNullOrWhiteSpace(url)
			select url).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
		if (urls.Length == 0)
		{
			return;
		}
		if (MessageBox.Show(this, $"검색된 방문 기록 {urls.Length}건을 삭제하시겠습니까?", "검색 결과 삭제", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
		{
			foreach (string url in urls)
			{
				_store.RemoveHistory(url);
			}
			RefreshItems();
		}
	}

	private static bool MatchesSearch(string? title, string? url, string query)
	{
		if (string.IsNullOrWhiteSpace(query))
		{
			return true;
		}
		return (title != null && title.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
			(url != null && url.Contains(query, StringComparison.OrdinalIgnoreCase));
	}

	private void RefreshItems()
	{
		string query = _searchBox.Text.Trim();
		_items.BeginUpdate();
		_items.Items.Clear();
		if (_history)
		{
			foreach (HistoryEntry item in _store.LoadHistory())
			{
				if (_historyFilter != null && !_historyFilter(item))
				{
					continue;
				}
				if (!MatchesSearch(item.Title, item.Url, query))
				{
					continue;
				}
				ListViewItem listViewItem = new ListViewItem(item.Title)
				{
					Tag = item.Url
				};
				listViewItem.SubItems.Add(item.Url);
				listViewItem.SubItems.Add(item.VisitedAt.ToLocalTime().ToString("g"));
				_items.Items.Add(listViewItem);
			}
		}
		else
		{
			foreach (BookmarkEntry item2 in _store.LoadBookmarks())
			{
				if (!MatchesSearch(item2.Title, item2.Url, query))
				{
					continue;
				}
				ListViewItem listViewItem2 = new ListViewItem(item2.Title)
				{
					Tag = item2.Url
				};
				listViewItem2.SubItems.Add(item2.Url);
				_items.Items.Add(listViewItem2);
			}
		}
		_items.EndUpdate();
		_countLabel.Text = $"{_items.Items.Count}건";
		if (_removeFilteredButton != null)
		{
			_removeFilteredButton.Visible = _history && !string.IsNullOrWhiteSpace(query) && _items.Items.Count > 0;
		}
	}

	private void OpenSelected()
	{
		if (_items.SelectedItems.Count != 0 && _items.SelectedItems[0].Tag is string obj)
		{
			_navigate(obj);
		}
	}

	private void RemoveSelected()
	{
		string[] array = (from ListViewItem item in _items.SelectedItems
			select item.Tag as string into url
			where !string.IsNullOrWhiteSpace(url)
			select url).Cast<string>().Distinct<string>(StringComparer.OrdinalIgnoreCase).ToArray();
		foreach (string url2 in array)
		{
			if (_history)
			{
				_store.RemoveHistory(url2);
			}
			else
			{
				_store.RemoveBookmark(url2);
			}
		}
		RefreshItems();
	}

	private static bool IsWebUrl(string? value)
	{
		Uri result;
		bool flag = Uri.TryCreate(value, UriKind.Absolute, out result);
		if (flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = flag2;
		}
		return flag;
	}
}
