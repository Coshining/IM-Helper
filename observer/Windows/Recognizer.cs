using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;

internal sealed class Recognizer : IDisposable
{
    private readonly Process process;

    internal Recognizer()
    {
        process = Process.Start(new ProcessStartInfo {
            FileName = Environment.GetEnvironmentVariable("IMHELPER_UV"),
            Arguments = @"run --offline --no-project --python .venv\Scripts\python.exe -- python -B plugins\weixin\reader.py",
            WorkingDirectory = Audit.Root,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        });
        process.BeginErrorReadLine();
        try
        {
            if (Receive() != "READY") throw new InvalidDataException();
        }
        catch { Dispose(); throw; }
    }

    private string Receive()
    {
        var pending = process.StandardOutput.ReadLineAsync();
        if (!pending.Wait(15000)) throw new TimeoutException();
        if (pending.Result == null) throw new EndOfStreamException();
        return pending.Result;
    }

    internal static byte[] Encode(Bitmap image)
    {
        using (var buffer = new MemoryStream())
        {
            image.Save(buffer, ImageFormat.Png);
            return buffer.ToArray();
        }
    }

    private static string Decode(string field)
    {
        return Encoding.UTF8.GetString(Convert.FromBase64String(field));
    }

    internal Snapshot Read(Kind kind, int dpi, byte[] png)
    {
        process.StandardInput.WriteLine(kind + "\t" + dpi + "\t" + Convert.ToBase64String(png));
        var parts = Receive().Split('\t');
        if (parts.Length < 2 || parts[0] != "OK") throw new InvalidDataException();
        var rows = parts.Skip(2).Select(field => {
            if (field.Length < 2 || (field[0] != 'R' && field[0] != 'L')) throw new InvalidDataException();
            return new Bubble(field[0] == 'R', Decode(field.Substring(1)));
        });
        return new Snapshot(Decode(parts[1]), rows.ToArray());
    }

    public void Dispose()
    {
        process.StandardInput.Close();
        if (!process.WaitForExit(3000)) process.Kill();
        process.Dispose();
    }
}
