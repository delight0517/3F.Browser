using System;
using System.Drawing;

namespace _3F.Browser.Modules.Appearance;

internal static class AccessibleColor
{
	public static Color ForegroundFor(Color background)
	{
		double num = ContrastRatio(Color.White, background);
		if (!(ContrastRatio(Color.Black, background) >= num))
		{
			return Color.White;
		}
		return Color.Black;
	}

	public static Color EnsureContrastOn(Color foreground, Color background, double minimumRatio = 4.5)
	{
		if (ContrastRatio(foreground, background) >= minimumRatio)
		{
			return foreground;
		}
		Color color = ((ContrastRatio(Color.Black, background) >= ContrastRatio(Color.White, background)) ? Color.Black : Color.White);
		double num = 0.0;
		double num2 = 1.0;
		for (int i = 0; i < 24; i++)
		{
			double num3 = (num + num2) / 2.0;
			if (ContrastRatio(Color.FromArgb(foreground.A, (int)Math.Round((double)(int)foreground.R + (double)(color.R - foreground.R) * num3), (int)Math.Round((double)(int)foreground.G + (double)(color.G - foreground.G) * num3), (int)Math.Round((double)(int)foreground.B + (double)(color.B - foreground.B) * num3)), background) >= minimumRatio)
			{
				num2 = num3;
			}
			else
			{
				num = num3;
			}
		}
		return Color.FromArgb(foreground.A, (int)Math.Round((double)(int)foreground.R + (double)(color.R - foreground.R) * num2), (int)Math.Round((double)(int)foreground.G + (double)(color.G - foreground.G) * num2), (int)Math.Round((double)(int)foreground.B + (double)(color.B - foreground.B) * num2));
	}

	public static double ContrastRatio(Color first, Color second)
	{
		double val = 0.2126 * Linear(first.R) + 0.7152 * Linear(first.G) + 0.0722 * Linear(first.B);
		double val2 = 0.2126 * Linear(second.R) + 0.7152 * Linear(second.G) + 0.0722 * Linear(second.B);
		return (Math.Max(val, val2) + 0.05) / (Math.Min(val, val2) + 0.05);
	}

	private static double Linear(int channel)
	{
		double num = (double)channel / 255.0;
		if (!(num <= 0.04045))
		{
			return Math.Pow((num + 0.055) / 1.055, 2.4);
		}
		return num / 12.92;
	}
}
