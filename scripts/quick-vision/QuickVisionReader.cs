using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal sealed class QuickVisionReader : IDisposable
{
    private const int TimeoutMs = 15000;
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private readonly object gate = new object();
    private readonly SafeFileHandle job;
    private Process process;
    private string title;

    internal QuickVisionReader()
    {
        const string python = @".venv\Scripts\python.exe";
        const string reader = @"plugins\weixin\reader.py";
        if (!String.Equals(Path.GetFileName(QuickPaths.Uv), "uv.exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(QuickPaths.Uv) || !File.Exists(Path.Combine(QuickPaths.Root, python)) ||
            !File.Exists(Path.Combine(QuickPaths.Root, reader))) throw new FileNotFoundException();

        var start = new ProcessStartInfo {
            FileName = QuickPaths.Uv, WorkingDirectory = QuickPaths.Root,
            Arguments = "run --offline --no-project --no-python-downloads --python " + python +
                " -- " + python + " -I -B " + reader,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.ASCII
        };
        start.EnvironmentVariables["UV_OFFLINE"] = "1";
        job = CreateJobObject(IntPtr.Zero, null);
        try
        {
            if (job.IsInvalid) throw new Win32Exception();
            process = Process.Start(start);
            if (process == null) throw new InvalidOperationException();
            if (!AssignProcessToJobObject(job, process.Handle)) throw new Win32Exception();
            process.BeginErrorReadLine();
            if (Receive() != "READY") throw new InvalidDataException();
        }
        catch { Dispose(); throw; }
    }

    internal string Read(Bitmap frame, int dpi)
    {
        lock (gate)
        {
            if (process == null || frame == null || dpi < 72 || dpi > 384 ||
                (long)frame.Width * frame.Height > 16000000) return null;
            try
            {
                using (var buffer = new MemoryStream())
                {
                    frame.Save(buffer, ImageFormat.Png);
                    string request = "Chat\t" + dpi.ToString(CultureInfo.InvariantCulture) + "\t" +
                        Convert.ToBase64String(buffer.GetBuffer(), 0, (int)buffer.Length);
                    if (!process.StandardInput.WriteLineAsync(request).Wait(TimeoutMs)) throw new TimeoutException();
                }
                return Parse(Receive());
            }
            catch { Dispose(); throw; }
        }
    }

    private string Receive()
    {
        var pending = process.StandardOutput.ReadLineAsync();
        if (!pending.Wait(TimeoutMs)) throw new TimeoutException();
        if (pending.Result == null) throw new EndOfStreamException();
        return pending.Result;
    }

    private static string Decode(string field)
    {
        return Utf8.GetString(Convert.FromBase64String(field));
    }

    private string Parse(string response)
    {
        if (response == "ERROR") return null;
        var fields = response.Split('\t');
        if (fields.Length < 2 || fields[0] != "OK") throw new InvalidDataException();
        string current = Decode(fields[1]);
        if (String.IsNullOrWhiteSpace(current))
        {
            if (title != null) Dispose();
            return null;
        }
        if (title == null) title = current;
        else if (!String.Equals(title, current, StringComparison.Ordinal))
        {
            Dispose();
            return null;
        }

        string last = null;
        for (int index = 2; index < fields.Length; index++)
        {
            string field = fields[index];
            if (field.Length < 2 || (field[0] != 'L' && field[0] != 'R')) throw new InvalidDataException();
            string body = Decode(field.Substring(1));
            if (String.IsNullOrWhiteSpace(body)) return null;
            last = field[0] == 'L' ? body : null;
        }
        return last;
    }

    public void Dispose()
    {
        lock (gate)
        {
            var child = process;
            process = null;
            title = null;
            using (job)
            using (child)
            {
                if (child == null) return;
                try { child.StandardInput.BaseStream.Close(); }
                catch (IOException) { }
                catch (InvalidOperationException) { }
                bool exited = child.WaitForExit(1000);
                TerminateJobObject(job, 1);
                if (!exited)
                {
                    try { if (!child.WaitForExit(500)) child.Kill(); }
                    catch (InvalidOperationException) { }
                }
                child.StandardOutput.Dispose();
            }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
}
