using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.Extensions.V1;

namespace IMHelper.Extensions
{
    internal sealed class EventOrder
    {
        internal readonly string Instance = Guid.NewGuid().ToString("N");
        private int sequence;
        internal bool Dirty, Recovery;

        internal void Accept(Stamp stamp)
        {
            if (stamp.instance != Instance || stamp.sequence <= sequence) return;
            if (stamp.sequence != sequence + 1) Recovery = true;
            sequence = stamp.sequence;
            Dirty = true;
        }
    }

    internal sealed class ProcessSource : IObservationSource
    {
        private readonly Process child = new Process();
        private readonly EventOrder order = new EventOrder();
        private readonly Dictionary<string, Chat> baseline = new Dictionary<string, Chat>();
        private readonly StreamWriter input;
        private readonly StreamReader output;
        private readonly CancellationTokenRegistration cancellation;
        private int counter, closed;
        private readonly FrameVerifier verifier;
        private readonly CancellationTokenSource disconnected = new CancellationTokenSource();

        internal ProcessSource(Package package, string[] grants, CancellationToken stop, Publisher trusted)
        {
            child.StartInfo = new ProcessStartInfo(package.Executable) { WorkingDirectory = package.Folder,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true };
            try
            {
                using (var locked = File.Open(package.Executable, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (new Package(package.Folder).Digest != package.Digest) throw new InvalidDataException("approval.digest");
                    stop.ThrowIfCancellationRequested();
                    child.Start();
                }
                cancellation = stop.Register(Abort);
                child.Exited += delegate { disconnected.Cancel(); };
                child.EnableRaisingEvents = true;
                child.StandardError.BaseStream.CopyToAsync(Stream.Null);
                input = new StreamWriter(child.StandardInput.BaseStream, Codec.Utf8) { AutoFlush = true, NewLine = "\n" };
                output = new StreamReader(child.StandardOutput.BaseStream, Codec.Utf8, false);
                var ready = (Ready)Call("initialize", new Hello { protocol = 1, instance = order.Instance, grants = grants });
                Version target;
                if (ready.reason != "" || !ready.capabilities.Contains("observe") || !Version.TryParse(ready.targetVersion, out target) ||
                    target < package.Lowest || target > package.Highest) throw new InvalidDataException("initialize.compatibility");
                if (trusted != null)
                {
                    if (!grants.Contains("attest") || !ready.capabilities.Contains("attest")) throw new InvalidDataException("attest.grant");
                    verifier = new FrameVerifier(trusted, order.Instance, disconnected.Token);
                }
            }
            catch { Abort(); Dispose(); throw; }
        }

        private object Call(string method, object request)
        {
            if (Volatile.Read(ref closed) != 0) throw new InvalidDataException("rpc.disconnected");
            using (var timer = new Timer(unused => Abort(), null, 3000, Timeout.Infinite))
            try
            {
                input.WriteLine(Rpc.Frame(++counter, method, request));
                for (int index = 0; index < 64; index++)
                {
                    var frame = Rpc.Parse(Rpc.Read(output), method);
                    if (frame.Id == 0)
                    {
                        if (frame.Payload is ChatEvent) order.Accept(((ChatEvent)frame.Payload).stamp);
                        else if (frame.Payload is WindowEvent) order.Accept(((WindowEvent)frame.Payload).stamp);
                        else throw new InvalidDataException("rpc.permission");
                        continue;
                    }
                    if (frame.Id != counter) throw new InvalidDataException("rpc.id");
                    if (frame.Payload is Fault) throw new InvalidDataException("rpc.error." + ((Fault)frame.Payload).code);
                    return frame.Payload;
                }
                throw new InvalidDataException("rpc.overflow");
            }
            catch { Abort(); throw; }
        }

        public Observation[] Read(CancellationToken stop)
        {
            using (stop.Register(Abort))
            try
            {
                for (int retry = 0; retry < 3; retry++)
                {
                    order.Dirty = false;
                    var windows = (WindowList)Call("windows.list", new Empty());
                    if (windows.items.Length > 32 || windows.items.Select(item => item.binding.window).Distinct().Count() != windows.items.Length)
                        throw new InvalidDataException("result.items");
                    var items = new List<Observation>();
                    foreach (var window in windows.items.Where(item => item.visible))
                    {
                        if (order.Dirty) break;
                        var proof = verifier == null ? null : verifier.Read(window.binding,
                            challenge => (Attestation)Call("chat.attest", challenge));
                        var chat = proof == null ? (Chat)Call("chat.snapshot", window.binding) : proof.Chat;
                        Chat previous;
                        if (baseline.TryGetValue(window.binding.window, out previous))
                        {
                            if (chat.binding.generation < previous.binding.generation || (chat.binding.generation == previous.binding.generation &&
                                (chat.account != previous.account || chat.conversation != previous.conversation || chat.group != previous.group)))
                                throw new InvalidDataException("result.binding.generation");
                            if (chat.binding.generation != previous.binding.generation) chat.phase = "initial";
                        }
                        else chat.phase = "initial";
                        if (order.Recovery) chat.phase = "recovery";
                        items.Add(new Observation(window, chat, proof));
                    }
                    if (order.Dirty) continue;
                    stop.ThrowIfCancellationRequested();
                    baseline.Clear();
                    foreach (var item in items) baseline.Add(item.Chat.binding.window, item.Chat);
                    order.Recovery = false;
                    return items.ToArray();
                }
                throw new InvalidDataException("rpc.unstable");
            }
            catch { Abort(); throw; }
        }

        private void Abort()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            disconnected.Cancel();
            try { if (!child.HasExited) child.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public void Dispose()
        {
            try
            {
                if (Volatile.Read(ref closed) == 0) { Call("shutdown", new Empty()); child.WaitForExit(300); }
            }
            catch (Exception) { Abort(); }
            finally { Abort(); cancellation.Dispose(); child.Dispose(); }
        }
    }
}
