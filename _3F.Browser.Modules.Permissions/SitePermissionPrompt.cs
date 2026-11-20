using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace _3F.Browser.Modules.Permissions;

internal sealed class SitePermissionPrompt : Form
{
	private static readonly Color Canvas = Color.FromArgb(250, 247, 255);

	private static readonly Color Ink = Color.FromArgb(40, 29, 67);

	private static readonly Color Muted = Color.FromArgb(111, 101, 131);

	private static readonly Color Accent = Color.FromArgb(121, 80, 217);

	private readonly Func<SitePermissionChoice, bool, bool> _decide;

	private readonly CheckBox _remember;

	private readonly Label _error;

	private bool _completed;

	internal bool IsCompleted => _completed;

	public SitePermissionPrompt(string origin, IReadOnlyList<string> permissions, bool privateBrowsing, Func<SitePermissionChoice, bool, bool> decide)
	{
		_decide = decide;
		Text = (privateBrowsing ? "비공개 창 권한 요청" : "사이트 권한 요청");
		base.StartPosition = FormStartPosition.CenterParent;
		base.FormBorderStyle = FormBorderStyle.FixedDialog;
		base.MaximizeBox = false;
		base.MinimizeBox = false;
		base.ShowInTaskbar = false;
		base.ClientSize = new Size(440, 296);
		BackColor = Canvas;
		ForeColor = Ink;
		Font = new Font("Segoe UI", 9.5f);
		TableLayoutPanel tableLayoutPanel = new TableLayoutPanel
		{
			Dock = DockStyle.Fill,
			Padding = new Padding(22, 18, 22, 16),
			ColumnCount = 1,
			RowCount = 6,
			BackColor = Canvas
		};
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
		tableLayoutPanel.Controls.Add(new Label
		{
			Text = "이 사이트가 권한을 요청합니다",
			Dock = DockStyle.Fill,
			Font = new Font("Segoe UI", 14f, FontStyle.Bold),
			ForeColor = Ink,
			TextAlign = ContentAlignment.MiddleLeft
		}, 0, 0);
		tableLayoutPanel.Controls.Add(new Label
		{
			Text = origin,
			Dock = DockStyle.Fill,
			Font = new Font("Segoe UI", 10f, FontStyle.Bold),
			ForeColor = Accent,
			AutoEllipsis = true,
			TextAlign = ContentAlignment.MiddleLeft
		}, 0, 1);
		ListBox listBox = new ListBox
		{
			Dock = DockStyle.Fill,
			BorderStyle = BorderStyle.FixedSingle,
			BackColor = Color.White,
			ForeColor = Ink,
			IntegralHeight = false,
			SelectionMode = SelectionMode.None
		};
		foreach (string permission in permissions)
		{
			listBox.Items.Add("•  " + permission);
		}
		tableLayoutPanel.Controls.Add(listBox, 0, 2);
		_error = new Label
		{
			Text = (privateBrowsing ? "이 창에서는 저장 권한이 유지되지 않습니다." : "한 번만 허용하거나, 이 사이트의 선택을 기억할 수 있습니다."),
			Dock = DockStyle.Fill,
			ForeColor = Muted,
			AutoEllipsis = true,
			TextAlign = ContentAlignment.MiddleLeft
		};
		tableLayoutPanel.Controls.Add(_error, 0, 3);
		_remember = new CheckBox
		{
			Text = "이 사이트에서 이 선택 기억",
			Dock = DockStyle.Fill,
			ForeColor = Ink,
			BackColor = Canvas,
			Checked = false,
			Visible = !privateBrowsing
		};
		tableLayoutPanel.Controls.Add(_remember, 0, 4);
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			Dock = DockStyle.Fill,
			FlowDirection = FlowDirection.RightToLeft,
			WrapContents = false,
			BackColor = Canvas,
			Padding = new Padding(0, 6, 0, 0)
		};
		Button button = CreateButton("차단", primary: false);
		button.Click += delegate
		{
			Choose(SitePermissionChoice.Block);
		};
		Button button2 = CreateButton("허용", primary: true);
		button2.Click += delegate
		{
			Choose(SitePermissionChoice.Allow);
		};
		flowLayoutPanel.Controls.Add(button);
		flowLayoutPanel.Controls.Add(button2);
		tableLayoutPanel.Controls.Add(flowLayoutPanel, 0, 5);
		base.Controls.Add(tableLayoutPanel);
		base.CancelButton = button;
	}

	internal void Complete(SitePermissionChoice choice, bool remember = false)
	{
		Choose(choice, remember);
	}

	internal void DismissWithoutDecision()
	{
		_completed = true;
		if (!base.IsDisposed)
		{
			Close();
		}
	}

	protected override void OnFormClosing(FormClosingEventArgs e)
	{
		if (!_completed)
		{
			_completed = true;
			_decide(SitePermissionChoice.Block, arg2: false);
		}
		base.OnFormClosing(e);
	}

	private void Choose(SitePermissionChoice choice, bool? rememberOverride = null)
	{
		if (!_completed)
		{
			bool arg = rememberOverride ?? _remember.Checked;
			if (!_decide(choice, arg))
			{
				_error.Text = "저장하지 못했습니다. 다시 시도하거나 기억 옵션을 해제하세요.";
				_error.ForeColor = Color.Firebrick;
			}
			else
			{
				_completed = true;
				Close();
			}
		}
	}

	private static Button CreateButton(string label, bool primary)
	{
		return new Button
		{
			Text = label,
			Width = 116,
			Height = 34,
			FlatStyle = FlatStyle.Flat,
			BackColor = (primary ? Accent : Color.White),
			ForeColor = (primary ? Color.White : Ink),
			Font = new Font("Segoe UI", 9f, FontStyle.Bold),
			Margin = new Padding(8, 0, 0, 0),
			DialogResult = DialogResult.None
		};
	}
}
