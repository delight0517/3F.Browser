using System.Windows.Forms;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class BufferedTableLayoutPanel : TableLayoutPanel
{
	public BufferedTableLayoutPanel()
	{
		SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, value: true);
		UpdateStyles();
	}
}
