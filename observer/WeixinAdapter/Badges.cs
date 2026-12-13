#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Drawing;

namespace IMHelper.WeixinDevice
{
    internal static class Badges
    {
        internal static int Preview(Target target)
        {
            var bounds = Desktop.Bounds(target.Handle);
            int dpi = Desktop.GetDpiForWindow(target.Handle);
            if (dpi < 96 || dpi > 192 || bounds.Width < 850 * dpi / 96 || !Desktop.Clear(target, bounds)) return 0;
            int offset = 76 * dpi / 96;
            if (bounds.Height <= offset) return 0;
            using (var strip = new Bitmap(55 * dpi / 96, bounds.Height - offset))
            {
                using (var graphics = Graphics.FromImage(strip))
                    graphics.CopyFromScreen(bounds.Left + 90 * dpi / 96, bounds.Top + offset, 0, 0, strip.Size);
                return Desktop.Clear(target, bounds) && Desktop.GetDpiForWindow(target.Handle) == dpi ? Count(strip, dpi) : 0;
            }
        }

        internal static int Count(Bitmap strip, int dpi)
        {
            int width = strip.Width, height = strip.Height, hits = 0;
            var red = new bool[width + 2, height + 2];
            for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
            {
                var color = strip.GetPixel(column, row);
                red[column + 1, row + 1] = Math.Abs(color.R - 250) <= 5 && Math.Abs(color.G - 81) <= 5 && Math.Abs(color.B - 81) <= 5;
            }
            var pending = new Queue<Point>();
            for (int row = 1; row <= height; row++)
            for (int column = 1; column <= width; column++)
            {
                if (!red[column, row]) continue;
                int area = 0;
                pending.Enqueue(new Point(column, row));
                red[column, row] = false;
                while (pending.Count > 0)
                {
                    Point point = pending.Dequeue();
                    area++;
                    for (int left = point.X - 1; left <= point.X + 1; left++)
                    for (int top = point.Y - 1; top <= point.Y + 1; top++)
                    {
                        if (!red[left, top]) continue;
                        red[left, top] = false;
                        pending.Enqueue(new Point(left, top));
                    }
                }
                double scaled = area * Math.Pow(96.0 / dpi, 2);
                if (scaled >= 60 && scaled <= 1000) hits++;
            }
            return hits;
        }
    }
}
#endif
