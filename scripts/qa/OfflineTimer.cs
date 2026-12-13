using System;

internal sealed class OfflineTimer : IDisposable
{
    internal int Interval { get; set; }
    internal event EventHandler Tick { add { } remove { } }
    internal void Start() { }
    internal void Stop() { }
    public void Dispose() { }
}
