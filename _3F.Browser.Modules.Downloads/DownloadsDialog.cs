using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace _3F.Browser.Modules.Downloads;

internal sealed class DownloadsDialog : Form
{
	private readonly string _fallbackDirectory;

	private string _directory;

	private readonly Label _locationLabel = new Label
	{
		AutoEllipsis = true,
		Dock = DockStyle.Fill,
		TextAlign = ContentAlignment.MiddleLeft
	};

	private readonly Action<string> _openFile;

	private readonly Func<IReadOnlyList<BrowserDownloadHandler.ActiveDownloadSnapshot>> _activeDownloads;

	private readonly Func<int, Task<bool>> _cancelDownload;

	private readonly ListView _files = new ListView
	{
		Dock = DockStyle.Fill,
		View = View.Details,
		FullRowSelect = true
	};

	private readonly Button _cancel = new Button
	{
		Text = "Cancel download",
		Width = 140,
		Height = 30,
		Enabled = false
	};

	private readonly Button _pauseResume = new Button
	{
		Text = "Pause",
		Width = 90,
		Height = 30,
		Enabled = false
	};

	private readonly Timer _refreshTimer = new Timer
	{
		Interval = 400
	};

	internal int ListedFileCount => _files.Items.Cast<ListViewItem>().Count((ListViewItem item) => item.Tag is string);

	internal int ListedActiveDownloadCount => _files.Items.Cast<ListViewItem>().Count((ListViewItem item) => item.Tag is BrowserDownloadHandler.ActiveDownloadSnapshot);

	internal (string Status, string Size)? ActiveRowForQa(int id)
	{
		ListViewItem listViewItem = _files.Items.Cast<ListViewItem>().FirstOrDefault((ListViewItem candidate) => candidate.Tag is BrowserDownloadHandler.ActiveDownloadSnapshot activeDownloadSnapshot && activeDownloadSnapshot.Id == id);
		if (listViewItem != null)
		{
			return (listViewItem.SubItems[1].Text, listViewItem.SubItems[2].Text);
		}
		return null;
	}

	internal void RefreshFilesForQa()
	{
		RefreshFiles();
	}

	internal bool OpenFileForQa(string name)
	{
		string name2 = name;
		ListViewItem listViewItem = _files.Items.Cast<ListViewItem>().FirstOrDefault((ListViewItem candidate) => candidate.Tag is string && string.Equals(candidate.Text, name2, StringComparison.OrdinalIgnoreCase));
		if (listViewItem != null)
		{
			return OpenPath(listViewItem.Tag as string);
		}
		return false;
	}

	internal async Task<bool> CancelDownloadForQa(int id)
	{
		BrowserDownloadHandler.ActiveDownloadSnapshot activeDownloadSnapshot = _files.Items.Cast<ListViewItem>().FirstOrDefault((ListViewItem candidate) => candidate.Tag is BrowserDownloadHandler.ActiveDownloadSnapshot activeDownloadSnapshot2 && activeDownloadSnapshot2.Id == id)?.Tag as BrowserDownloadHandler.ActiveDownloadSnapshot;
		bool flag = (object)activeDownloadSnapshot != null;
		if (flag)
		{
			flag = await DispatchCancelAsync(activeDownloadSnapshot);
		}
		return flag;
	}

	internal bool ResumeDownloadForQa(int id)
	{
		ListViewItem listViewItem = _files.Items.Cast<ListViewItem>().FirstOrDefault((ListViewItem candidate) => candidate.Tag is BrowserDownloadHandler.ActiveDownloadSnapshot activeDownloadSnapshot && activeDownloadSnapshot.Id == id);
		if (!(listViewItem?.Tag is BrowserDownloadHandler.ActiveDownloadSnapshot))
		{
			return false;
		}
		_files.SelectedIndices.Clear();
		listViewItem.Selected = true;
		listViewItem.Focused = true;
		UpdateActions();
		if (!_pauseResume.Enabled || _pauseResume.Text != "Resume")
		{
			return false;
		}
		_pauseResume.PerformClick();
		return !_pauseResume.Enabled;
	}

	public DownloadsDialog(string directory, Action<string>? openFile = null, Func<IReadOnlyList<BrowserDownloadHandler.ActiveDownloadSnapshot>>? activeDownloads = null, Func<int, Task<bool>>? cancelDownload = null)
	{
		_fallbackDirectory = Path.GetFullPath(directory);
		_directory = DownloadLocationSettings.GetDirectory(_fallbackDirectory);
		_openFile = openFile ?? ((Action<string>)delegate(string path)
		{
			Process.Start(new ProcessStartInfo(path)
			{
				UseShellExecute = true
			});
		});
		_activeDownloads = activeDownloads ?? new Func<IReadOnlyList<BrowserDownloadHandler.ActiveDownloadSnapshot>>(BrowserDownloadHandler.GetActiveDownloads);
		_cancelDownload = cancelDownload ?? new Func<int, Task<bool>>(BrowserDownloadHandler.CancelActiveDownloadAsync);
		Text = "Downloads · 3F";
		base.StartPosition = FormStartPosition.CenterParent;
		MinimumSize = new Size(640, 360);
		base.Size = new Size(780, 480);
		_files.Columns.Add("File", 360);
		_files.Columns.Add("Status", 130);
		_files.Columns.Add("Size", 100);
		_files.Columns.Add("Modified", 180);
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			Dock = DockStyle.Bottom,
			Height = 44,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Padding(6),
			WrapContents = false
		};
		Button button = new Button
		{
			Text = "Open file",
			Width = 110,
			Height = 30
		};
		Button button2 = new Button
		{
			Text = "Refresh",
			Width = 100,
			Height = 30
		};
		Button button3 = new Button
		{
			Text = "Change folder…",
			Width = 120,
			Height = 30
		};
		Button button4 = new Button
		{
			Text = "Windows Downloads",
			Width = 150,
			Height = 30
		};
		button.Click += delegate
		{
			OpenSelected();
		};
		button2.Click += delegate
		{
			RefreshFiles();
		};
		button3.Click += delegate
		{
			ChooseDownloadFolder();
		};
		button4.Click += delegate
		{
			DownloadLocationSettings.ResetToWindowsDownloads(_fallbackDirectory);
			UpdateLocation();
		};
		_cancel.Click += async delegate
		{
			await CancelSelectedAsync();
		};
		_pauseResume.Click += async delegate
		{
			await TogglePauseSelectedAsync();
		};
		_files.SelectedIndexChanged += delegate
		{
			UpdateActions();
		};
		_files.DoubleClick += delegate
		{
			OpenSelected();
		};
		flowLayoutPanel.Controls.Add(button);
		flowLayoutPanel.Controls.Add(button2);
		flowLayoutPanel.Controls.Add(_pauseResume);
		flowLayoutPanel.Controls.Add(_cancel);
		TableLayoutPanel tableLayoutPanel = new TableLayoutPanel
		{
			Dock = DockStyle.Top,
			Height = 38,
			ColumnCount = 3,
			RowCount = 1,
			Padding = new Padding(8, 3, 8, 3),
			BackColor = SystemColors.Control
		};
		tableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		tableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		tableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		tableLayoutPanel.Controls.Add(_locationLabel, 0, 0);
		tableLayoutPanel.Controls.Add(button3, 1, 0);
		tableLayoutPanel.Controls.Add(button4, 2, 0);
		base.Controls.Add(_files);
		base.Controls.Add(tableLayoutPanel);
		base.Controls.Add(flowLayoutPanel);
		_refreshTimer.Tick += delegate
		{
			RefreshFiles();
		};
		_refreshTimer.Start();
		base.FormClosed += delegate
		{
			_refreshTimer.Stop();
		};
		UpdateLocation();
	}

	private void ChooseDownloadFolder()
	{
		using FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog
		{
			Description = "Choose where new downloads will be saved.",
			SelectedPath = (Directory.Exists(_directory) ? _directory : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
			ShowNewFolderButton = true
		};
		if (folderBrowserDialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(folderBrowserDialog.SelectedPath))
		{
			DownloadLocationSettings.SetCustomDirectory(_fallbackDirectory, folderBrowserDialog.SelectedPath);
			UpdateLocation();
		}
	}

	private void UpdateLocation()
	{
		_directory = DownloadLocationSettings.GetDirectory(_fallbackDirectory);
		_locationLabel.Text = "Save new downloads to: " + _directory;
		_locationLabel.AccessibleName = _directory;
		RefreshFiles();
	}

	private void RefreshFiles()
	{
		if (base.IsDisposed)
		{
			return;
		}
		int? num = ((_files.SelectedItems.Count > 0 && _files.SelectedItems[0].Tag is BrowserDownloadHandler.ActiveDownloadSnapshot activeDownloadSnapshot) ? new int?(activeDownloadSnapshot.Id) : null);
		_files.BeginUpdate();
		_files.Items.Clear();
		foreach (BrowserDownloadHandler.ActiveDownloadSnapshot item in from item in _activeDownloads()
			orderby item.Id
			select item)
		{
			ListViewItem listViewItem = new ListViewItem(Path.GetFileName(item.Path))
			{
				Tag = item
			};
			long num2 = Math.Max(item.ReceivedBytes, GetActiveFileBytes(item.Path));
			int value = ((item.TotalBytes > 0) ? Math.Max(item.PercentComplete, (int)Math.Clamp((double)num2 * 100.0 / (double)item.TotalBytes, 0.0, 100.0)) : item.PercentComplete);
			ListViewItem.ListViewSubItemCollection subItems = listViewItem.SubItems;
			bool flag;
			switch (item.State)
			{
			case "Cancelling":
			case "Pausing":
			case "Resuming":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			subItems.Add(flag ? (item.State + "…") : ((item.State == "Interrupted") ? $"Interrupted · {value}%" : ((item.State == "Paused") ? $"Paused · {value}%" : $"Downloading · {value}%")));
			listViewItem.SubItems.Add((num2 > 0) ? FormatSize(num2) : "—");
			listViewItem.SubItems.Add(string.Empty);
			_files.Items.Add(listViewItem);
			if (num == item.Id)
			{
				listViewItem.Selected = true;
			}
		}
		Directory.CreateDirectory(_directory);
		foreach (string item2 in (from path in Directory.EnumerateFiles(_directory)
			where !path.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase)
			select path).OrderByDescending(File.GetLastWriteTimeUtc))
		{
			FileInfo fileInfo = new FileInfo(item2);
			ListViewItem listViewItem2 = new ListViewItem(fileInfo.Name)
			{
				Tag = item2
			};
			listViewItem2.SubItems.Add("Complete");
			listViewItem2.SubItems.Add(FormatSize(fileInfo.Length));
			listViewItem2.SubItems.Add(fileInfo.LastWriteTime.ToString("g"));
			_files.Items.Add(listViewItem2);
		}
		_files.EndUpdate();
		UpdateActions();
	}

	private static long GetActiveFileBytes(string path)
	{
		try
		{
			long val = (File.Exists(path) ? new FileInfo(path).Length : 0);
			long val2 = (File.Exists(path + ".crdownload") ? new FileInfo(path + ".crdownload").Length : 0);
			return Math.Max(val, val2);
		}
		catch (IOException)
		{
			return 0L;
		}
		catch (UnauthorizedAccessException)
		{
			return 0L;
		}
	}

	private void UpdateActions()
	{
		_cancel.Enabled = _files.SelectedItems.Count > 0 && _files.SelectedItems[0].Tag is BrowserDownloadHandler.ActiveDownloadSnapshot activeDownloadSnapshot && activeDownloadSnapshot.State != "Cancelling";
		Button pauseResume = _pauseResume;
		BrowserDownloadHandler.ActiveDownloadSnapshot activeDownloadSnapshot2 = default(BrowserDownloadHandler.ActiveDownloadSnapshot);
		int num;
		if (_files.SelectedItems.Count > 0)
		{
			activeDownloadSnapshot2 = _files.SelectedItems[0].Tag as BrowserDownloadHandler.ActiveDownloadSnapshot;
			num = (((object)activeDownloadSnapshot2 != null) ? 1 : 0);
		}
		else
		{
			num = 0;
		}
		bool flag = (byte)num != 0;
		if (flag)
		{
			bool flag2;
			switch (activeDownloadSnapshot2.State)
			{
			case "Cancelling":
			case "Pausing":
			case "Resuming":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = !flag2;
		}
		pauseResume.Enabled = flag;
		pauseResume = _pauseResume;
		BrowserDownloadHandler.ActiveDownloadSnapshot activeDownloadSnapshot3 = default(BrowserDownloadHandler.ActiveDownloadSnapshot);
		int num2;
		if (_files.SelectedItems.Count > 0)
		{
			activeDownloadSnapshot3 = _files.SelectedItems[0].Tag as BrowserDownloadHandler.ActiveDownloadSnapshot;
			num2 = (((object)activeDownloadSnapshot3 != null) ? 1 : 0);
		}
		else
		{
			num2 = 0;
		}
		flag = (byte)num2 != 0;
		if (flag)
		{
			string state = activeDownloadSnapshot3.State;
			bool flag2 = ((state == "Paused" || state == "Interrupted") ? true : false);
			flag = flag2;
		}
		pauseResume.Text = (flag ? "Resume" : "Pause");
	}

	private async Task TogglePauseSelectedAsync()
	{
		if (_files.SelectedItems.Count != 0 && _files.SelectedItems[0].Tag is BrowserDownloadHandler.ActiveDownloadSnapshot activeDownloadSnapshot)
		{
			_pauseResume.Enabled = false;
			string state = activeDownloadSnapshot.State;
			if ((!(state == "Paused") && !(state == "Interrupted")) || 1 == 0)
			{
				await BrowserDownloadHandler.PauseActiveDownloadAsync(activeDownloadSnapshot.Id);
			}
			else
			{
				await BrowserDownloadHandler.ResumeActiveDownloadAsync(activeDownloadSnapshot.Id);
			}
			if (!base.IsDisposed)
			{
				RefreshFiles();
			}
		}
	}

	private async Task<bool> CancelSelectedAsync()
	{
		if (_files.SelectedItems.Count == 0 || !(_files.SelectedItems[0].Tag is BrowserDownloadHandler.ActiveDownloadSnapshot active))
		{
			return false;
		}
		return await DispatchCancelAsync(active);
	}

	private async Task<bool> DispatchCancelAsync(BrowserDownloadHandler.ActiveDownloadSnapshot active)
	{
		_cancel.Enabled = false;
		bool result = await _cancelDownload(active.Id);
		if (!base.IsDisposed)
		{
			RefreshFiles();
		}
		return result;
	}

	private void OpenSelected()
	{
		if (_files.SelectedItems.Count != 0)
		{
			OpenPath(_files.SelectedItems[0].Tag as string);
		}
	}

	private bool OpenPath(string? path)
	{
		if (path == null || !File.Exists(path))
		{
			return false;
		}
		_openFile(path);
		return true;
	}

	private static string FormatSize(long bytes)
	{
		if (bytes >= 1000000)
		{
			if (bytes >= 1000000000)
			{
				return $"{(double)bytes / 1000000000.0:0.0} GB";
			}
			return $"{(double)bytes / 1000000.0:0.0} MB";
		}
		if (bytes >= 1000)
		{
			return $"{(double)bytes / 1000.0:0.0} KB";
		}
		return $"{bytes} B";
	}
}
