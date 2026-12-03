using System.Windows.Forms;

namespace _3F.Browser.Modules.BrowserShell;

internal static class BrowserShortcutRouter
{
	internal static bool TryGetZoomDelta(Keys keyData, out double delta)
	{
		delta = 0.0;
		if ((keyData & Keys.Control) == 0 || (keyData & Keys.Alt) != 0)
		{
			return false;
		}
		Keys key = keyData & Keys.KeyCode;
		switch (key)
		{
		case Keys.Add:
		case Keys.Oemplus:
			delta = 0.1;
			return true;
		case Keys.Subtract:
		case Keys.OemMinus:
			delta = -0.1;
			return true;
		default:
			return false;
		}
	}

	internal static bool IsRouted(Keys keyData)
	{
		if (TryGetZoomDelta(keyData, out _))
		{
			return true;
		}
		Keys keys = keyData & Keys.KeyCode;
		bool flag = (keyData & Keys.Control) != 0;
		bool flag2 = (keyData & Keys.Shift) != 0;
		bool flag3 = (keyData & Keys.Alt) != 0;
		switch (keyData)
		{
		case Keys.Escape:
		case Keys.F5:
		case Keys.F11:
			return true;
		case Keys.Left | Keys.Alt:
		case Keys.Right | Keys.Alt:
			return true;
		default:
		{
			if (!flag || flag3)
			{
				return false;
			}
			bool result;
			if (flag2)
			{
				switch (keys)
				{
				case Keys.Tab:
				case Keys.A:
				case Keys.N:
				case Keys.Q:
				case Keys.R:
				case Keys.T:
				case Keys.W:
				case Keys.Add:
				case Keys.Subtract:
				case Keys.Oemplus:
				case Keys.OemMinus:
					result = true;
					break;
				default:
					result = false;
					break;
				}
				return result;
			}
			switch (keys)
			{
			case Keys.Tab:
			case Keys.D0:
			case Keys.D1:
			case Keys.D2:
			case Keys.D3:
			case Keys.D4:
			case Keys.D5:
			case Keys.D6:
			case Keys.D7:
			case Keys.D8:
			case Keys.D9:
			case Keys.D:
			case Keys.E:
			case Keys.F:
			case Keys.H:
			case Keys.J:
			case Keys.L:
			case Keys.N:
			case Keys.P:
			case Keys.R:
			case Keys.T:
			case Keys.W:
			case Keys.Y:
			case Keys.NumPad0:
			case Keys.NumPad1:
			case Keys.NumPad2:
			case Keys.NumPad3:
			case Keys.NumPad4:
			case Keys.NumPad5:
			case Keys.NumPad6:
			case Keys.NumPad7:
			case Keys.NumPad8:
			case Keys.NumPad9:
			case Keys.Add:
			case Keys.Subtract:
			case Keys.F6:
			case Keys.Oemplus:
			case Keys.OemMinus:
				result = true;
				break;
			default:
				result = false;
				break;
			}
			return result;
		}
		}
	}
}

