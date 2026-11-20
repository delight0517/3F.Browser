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

	private readonly ListView _items = new ListView();

	public BrowserLibraryDialog(BrowserLibraryStore store, bool history, string? currentTitle, string? currentUrl, Action<string> navigate)
	{
		_store = store;
		_history = history;
		_currentTitle = currentTitle;
		_currentUrl = currentUrl;
		_navigate = navigate;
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
			Text = "Close",
			AutoSize = true
		};
		button.Click += delegate
		{
			Close();
		};
		flowLayoutPanel.Controls.Add(button);
		Button button2 = new Button
		{
			Text = (history ? "Remove selected" : "Remove selected"),
			AutoSize = true
		};
		button2.Click += delegate
		{
			RemoveSelected();
		};
		flowLayoutPanel.Controls.Add(button2);
		if (history)
		{
			Button button3 = new Button
			{
				Text = "Clear history",
				AutoSize = true
			};
			button3.Click += delegate
			{
				_store.ClearHistory();
				RefreshItems();
			};
			flowLayoutPanel.Controls.Add(button3);
		}
		else
		{
			Button button4 = new Button
			{
				Text = "Bookmark current page",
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
		base.Controls.Add(_items);
		base.Controls.Add(flowLayoutPanel);
		RefreshItems();
	}

	private void RefreshItems()
	{
		_items.BeginUpdate();
		_items.Items.Clear();
		if (_history)
		{
			foreach (HistoryEntry item in _store.LoadHistory())
			{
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
				ListViewItem listViewItem2 = new ListViewItem(item2.Title)
				{
					Tag = item2.Url
				};
				listViewItem2.SubItems.Add(item2.Url);
				_items.Items.Add(listViewItem2);
			}
		}
		_items.EndUpdate();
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
