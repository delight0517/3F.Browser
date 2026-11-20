using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class AddressBarFrame : Panel
{
	private Color _borderColor = Color.MediumSlateBlue;

	public Color BorderColor
	{
		get
		{
			return _borderColor;
		}
		set
		{
			if (!(_borderColor == value))
			{
				_borderColor = value;
				Invalidate();
			}
		}
	}

	public AddressBarFrame()
	{
		BackColor = Color.White;
		SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, value: true);
		UpdateStyles();
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		base.OnPaint(e);
		int width = base.ClientSize.Width;
		int height = base.ClientSize.Height;
		if (width < 4 || height < 4)
		{
			return;
		}
		float num = 1f;
		RectangleF rectangleF = new RectangleF(num, num, (float)width - 2f - 1f, (float)height - 2f - 1f);
		float num2 = Math.Min(17f, Math.Min(rectangleF.Width, rectangleF.Height) / 2f);
		if (num2 < 1f)
		{
			return;
		}
		float num3 = num2 * 2f;
		using GraphicsPath graphicsPath = new GraphicsPath();
		graphicsPath.AddArc(rectangleF.Left, rectangleF.Top, num3, num3, 180f, 90f);
		graphicsPath.AddArc(rectangleF.Right - num3, rectangleF.Top, num3, num3, 270f, 90f);
		graphicsPath.AddArc(rectangleF.Right - num3, rectangleF.Bottom - num3, num3, num3, 0f, 90f);
		graphicsPath.AddArc(rectangleF.Left, rectangleF.Bottom - num3, num3, num3, 90f, 90f);
		graphicsPath.CloseFigure();
		e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
		using Pen pen = new Pen(BorderColor, 2f);
		e.Graphics.DrawPath(pen, graphicsPath);
	}
}
