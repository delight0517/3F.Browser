using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace _3F.Browser.Modules.Permissions;

internal sealed class SitePermissionsDialog : Form
{
	private readonly SitePermissionStore _store;

	private readonly ListView _items = new ListView();

	private Button _removeButton;

	internal int EntryCountForQa => _items.Items.Count;

	public SitePermissionsDialog(SitePermissionStore store)
	{
		_store = store;
		Text = "사이트 권한";
		base.StartPosition = FormStartPosition.CenterParent;
		MinimumSize = new Size(680, 420);
		base.Size = new Size(760, 500);
		BackColor = Color.FromArgb(250, 247, 255);
		Font = new Font("Segoe UI", 9.5f);
		_items.Dock = DockStyle.Fill;
		_items.View = View.Details;
		_items.FullRowSelect = true;
		_items.GridLines = true;
		_items.Columns.Add("사이트", 300);
		_items.Columns.Add("권한", 210);
		_items.Columns.Add("결정", 90);
		_items.Columns.Add("변경일", 130);
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			Dock = DockStyle.Bottom,
			Height = 54,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Padding(12)
		};
		Button button = new Button
		{
			Text = "닫기",
			AutoSize = true,
			DialogResult = DialogResult.Cancel
		};
		Button button2 = new Button
		{
			Text = "모두 지우기",
			AutoSize = true
		};
		Button button3 = (_removeButton = new Button
		{
			Text = "선택 삭제",
			AutoSize = true,
			Name = "site-permission-remove"
		});
		button.Click += delegate
		{
			Close();
		};
		button2.Click += delegate
		{
			if (MessageBox.Show(this, "저장된 사이트 권한 결정을 모두 지울까요?", "사이트 권한", MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation) == DialogResult.Yes)
			{
				if (!_store.Clear())
				{
					MessageBox.Show(this, "권한 설정 파일을 쓸 수 없습니다.", "사이트 권한", MessageBoxButtons.OK, MessageBoxIcon.Hand);
				}
				RefreshItems();
			}
		};
		button3.Click += delegate
		{
			foreach (ListViewItem selectedItem in _items.SelectedItems)
			{
				_store.Remove((string)selectedItem.Tag, selectedItem.SubItems[1].Text);
			}
			RefreshItems();
		};
		flowLayoutPanel.Controls.Add(button);
		flowLayoutPanel.Controls.Add(button2);
		flowLayoutPanel.Controls.Add(button3);
		base.Controls.Add(_items);
		base.Controls.Add(flowLayoutPanel);
		base.CancelButton = button;
		base.Shown += delegate
		{
			RefreshItems();
		};
	}

	internal bool RemoveEntryForQa(string origin, string permission)
	{
		string origin2 = origin;
		string permission2 = permission;
		ListViewItem listViewItem = _items.Items.Cast<ListViewItem>().FirstOrDefault((ListViewItem row) => string.Equals(row.Tag as string, origin2, StringComparison.Ordinal) && string.Equals(row.SubItems[1].Text, permission2, StringComparison.Ordinal));
		if (listViewItem == null)
		{
			return false;
		}
		listViewItem.Selected = true;
		_removeButton.PerformClick();
		return _items.Items.Cast<ListViewItem>().All((ListViewItem row) => !string.Equals(row.Tag as string, origin2, StringComparison.Ordinal) || !string.Equals(row.SubItems[1].Text, permission2, StringComparison.Ordinal));
	}

	private void RefreshItems()
	{
		_items.BeginUpdate();
		try
		{
			_items.Items.Clear();
			foreach (SitePermissionEntry item in _store.List())
			{
				ListViewItem listViewItem = new ListViewItem(item.Origin)
				{
					Tag = item.Origin
				};
				listViewItem.SubItems.Add(item.Permission);
				listViewItem.SubItems.Add((item.Choice == SitePermissionChoice.Allow) ? "허용" : "차단");
				listViewItem.SubItems.Add(item.UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
				_items.Items.Add(listViewItem);
			}
		}
		finally
		{
			_items.EndUpdate();
		}
	}
}
