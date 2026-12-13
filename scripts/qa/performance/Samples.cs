using System;
using System.IO;
using System.Globalization;
using System.Text;

internal sealed class Samples : IDisposable
{
    private readonly StreamWriter output;
    internal Samples(string path)
    {
        output = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
        output.WriteLine("metric,round,ms,ok,limit,detail");
    }
    internal void Add(string metric, int round, double ms, bool ok, int limit, string detail)
    {
        output.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0},{1},{2:F6},{3},{4},{5}",
            metric, round, ms, ok, limit, detail.Replace(',', ';')));
    }
    public void Dispose() { output.Dispose(); }
}
