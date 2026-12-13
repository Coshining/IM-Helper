using System;
using System.Drawing;
using System.Linq;

internal static class VisionChecks
{
    internal static Bitmap Fixture(bool main, int count)
    {
        int offset = main ? 310 : 0;
        var image = new Bitmap(600 + offset, 641);
        using (var canvas = Graphics.FromImage(image))
        using (var font = new Font("Microsoft YaHei UI", 18, GraphicsUnit.Pixel))
        using (var own = new SolidBrush(Color.FromArgb(53, 210, 141)))
        using (var incoming = new SolidBrush(Color.FromArgb(47, 47, 48)))
        {
            canvas.Clear(Color.FromArgb(30, 30, 31));
            if (main) canvas.FillRectangle(Brushes.DimGray, 0, 0, offset, 641);
            canvas.TranslateTransform(offset, 0);
            canvas.DrawString("文件传输助手", font, Brushes.White, 22, 38);
            canvas.DrawString("12:30", font, Brushes.LightGray, 270, 87);
            for (int index = 0; index < count; index++)
            {
                bool right = index < 2;
                int left = right ? 402 : 65;
                int top = 130 + index * 60;
                canvas.FillRectangle(right ? own : incoming, left, top, 132, 40);
                canvas.DrawString("IM测试123", font, right ? Brushes.Black : Brushes.White, left + 15, top + 7);
            }
        }
        return image;
    }

    internal static void Run()
    {
        var timeline = Timeline.ForControlledSample();
        using (var reader = new Recognizer())
        foreach (int count in new[] { 0, 1, 2, 2, 3, 3 })
        {
            bool main = count == 3;
            using (var image = Fixture(main, count))
            {
                var frame = reader.Read(main ? Kind.Main : Kind.Chat, 96, Recognizer.Encode(image));
                Audit.Write("synthetic expected=" + count + " detected=" + frame.Rows.Length);
                StateChecks.Require(frame.Title == "文件传输助手", "ocr_title");
                StateChecks.Require(frame.Rows.Length == count, "ocr_count");
                StateChecks.Require(frame.Rows.All(row => row.Text == "IM测试123"), "ocr_body");
                StateChecks.Require(frame.Rows.Select((row, index) => row.Own == (index < 2)).All(match => match), "ocr_side");
                int expected = timeline.Current == null ? 0 : count - timeline.Current.Rows.Length;
                timeline.Accept(timeline.Generation, frame);
                StateChecks.Require(timeline.Added == expected, "ocr_delta");
            }
        }
        Audit.Write("synthetic frames=6 passed");
    }

    internal static void Sample()
    {
        var matches = new Weixin().Discover().Where(item => item.IsAssistant).ToArray();
        if (matches.Length != 1)
        {
            Audit.Write("sample skipped: controlled window count=" + matches.Length);
            return;
        }
        var target = matches[0];
        var area = Desktop.Bounds(target.Handle);
        if (!Desktop.Clear(target, area))
        {
            Audit.Write("sample skipped: " + (area.IsEmpty ? "hidden" : "obstructed or outside screen"));
            return;
        }
        var timeline = Timeline.ForControlledSample();
        using (var reader = new Recognizer())
        for (int index = 0; index < 3; index++)
        using (var image = Desktop.Capture(target, Desktop.Bounds(target.Handle)))
        {
            StateChecks.Require(image != null, "visibility");
            var frame = reader.Read(target.Kind, Desktop.GetDpiForWindow(target.Handle), Recognizer.Encode(image));
            StateChecks.Require(frame.Title == target.Caption && frame.Rows.Length == 2 &&
                frame.Rows.All(row => row.Own && row.Text == "IM测试123"), "controlled_pair");
            timeline.Accept(timeline.Generation, frame);
            StateChecks.Require(timeline.Added == 0, "sample_rescan");
            if (index == 2) ReplayPair(reader, image, Desktop.GetDpiForWindow(target.Handle), frame);
        }
        Audit.Write("sample frames=3 rescan=0 replay_counts=1,2,2 replay_added=0,1,0 passed");
    }

    private static void ReplayPair(Recognizer reader, Bitmap image, int dpi, Snapshot pair)
    {
        int top = 80 * dpi / 96;
        int bottom = Desktop.ReadableArea(image.Size, dpi).Bottom;
        var greenRows = Enumerable.Range(top, bottom - top).Where(row =>
            Enumerable.Range(image.Width / 2, image.Width / 2).Count(column => {
                var pixel = image.GetPixel(column, row);
                return pixel.G > 100 && pixel.G - pixel.R > 40 && pixel.G - pixel.B > 40;
            }) >= 12).ToArray();
        int gap = Array.FindIndex(greenRows, row => row > (greenRows.First() + greenRows.Last()) / 2);
        StateChecks.Require(gap > 0 && greenRows[gap] - greenRows[gap - 1] > 2, "pair_gap");
        var timeline = Timeline.ForControlledSample();
        using (var single = (Bitmap)image.Clone())
        {
            using (var canvas = Graphics.FromImage(single))
            using (var background = new SolidBrush(image.GetPixel(15, greenRows[gap])))
                canvas.FillRectangle(background, 0, greenRows[gap] - 1, image.Width, bottom - greenRows[gap] + 1);
            var first = reader.Read(Kind.Chat, dpi, Recognizer.Encode(single));
            StateChecks.Require(first.Title == pair.Title && first.Rows.SequenceEqual(pair.Rows.Take(1)), "single_control");
            timeline.Accept(0, first);
            StateChecks.Require(timeline.Added == 0, "pair_baseline");
        }
        foreach (int delta in new[] { 1, 0 })
        {
            var next = reader.Read(Kind.Chat, dpi, Recognizer.Encode(image));
            StateChecks.Require(next.Rows.SequenceEqual(pair.Rows) && timeline.Accept(0, next) &&
                timeline.Added == delta, "pair_increment");
        }
    }
}
