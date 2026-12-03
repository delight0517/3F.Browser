using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class CaptionDragPanel : Panel
{
	private const string NativeDll = "threef_drag_host.dll";
	private const uint WmNcLButtonDown = 0x00A1u;
	private static readonly IntPtr HtCaption = new IntPtr(2);

	[DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
	private static extern uint threef_drag_host_version();

	[DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
	private static extern int threef_begin_caption_drag(IntPtr hwnd);

	[DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
	private static extern int threef_toggle_maximize_restore(IntPtr hwnd);

	[DllImport("user32.dll")]
	private static extern bool ReleaseCapture();

	[DllImport("user32.dll", CharSet = CharSet.Auto)]
	private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

	public CaptionDragPanel()
	{
		AttachDragSurface(this);
	}

	public static uint NativeDragVersion()
	{
		return threef_drag_host_version();
	}

	public static bool BeginCaptionDrag(IntPtr hwnd)
	{
		if (hwnd == IntPtr.Zero)
		{
			return false;
		}
		try
		{
			return threef_begin_caption_drag(hwnd) != 0;
		}
		catch (DllNotFoundException)
		{
			ReleaseCapture();
			SendMessage(hwnd, WmNcLButtonDown, HtCaption, IntPtr.Zero);
			return true;
		}
		catch (EntryPointNotFoundException)
		{
			ReleaseCapture();
			SendMessage(hwnd, WmNcLButtonDown, HtCaption, IntPtr.Zero);
			return true;
		}
	}

	public static void ToggleMaximizeOrRestore(Form form)
	{
		if (form == null || form.IsDisposed || !form.IsHandleCreated)
		{
			return;
		}
		try
		{
			if (threef_toggle_maximize_restore(form.Handle) != 0)
			{
				return;
			}
		}
		catch (DllNotFoundException)
		{
		}
		catch (EntryPointNotFoundException)
		{
		}
		form.WindowState = form.WindowState == FormWindowState.Maximized
			? FormWindowState.Normal
			: FormWindowState.Maximized;
	}

	public static void AttachDragSurface(Control control, Func<Form?>? resolveForm = null)
	{
		if (control == null)
		{
			return;
		}
		control.MouseDown += delegate(object? _, MouseEventArgs e)
		{
			if (e.Button != MouseButtons.Left)
			{
				return;
			}
			Form? form = resolveForm?.Invoke() ?? control.FindForm();
			if (form == null || form.IsDisposed || !form.IsHandleCreated)
			{
				return;
			}
			if (e.Clicks >= 2)
			{
				ToggleMaximizeOrRestore(form);
			}
			else if (e.Clicks == 1)
			{
				BeginCaptionDrag(form.Handle);
			}
		};
	}
}
