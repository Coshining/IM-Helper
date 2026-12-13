using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal sealed class WindowWorkspaces : IDisposable
    {
        internal sealed class Workspace : IDisposable
        {
            internal readonly ReplyPane Pane;
            internal readonly TabPage Page = new TabPage { BackColor = System.Drawing.Color.White };
            internal readonly Button Disable = Ui.Button("停用此窗");
            internal readonly FollowWindow Follow;
            internal ObservedChat Frame;

            internal Workspace(ConsoleWindow console, DesktopModules modules, bool testing)
            {
                Pane = new ReplyPane(modules) { Dock = DockStyle.Fill };
                var header = Ui.Row(Disable, Ui.Label("仅停止此窗。全部暂停将停止整个授权范围。", 480));
                header.Dock = DockStyle.Top;
                var home = new Panel { Dock = DockStyle.Fill };
                home.Controls.Add(Pane); Page.Controls.Add(home); Page.Controls.Add(header);
                if (!testing) Follow = new FollowWindow(console, Pane, home);
            }

            public void Dispose()
            {
                Frame = null;
                if (Follow != null) { Follow.Embed(); Follow.Dispose(); }
                Pane.Reset(false); Page.Dispose();
            }
        }

        private readonly Dictionary<IntPtr, Workspace> windows = new Dictionary<IntPtr, Workspace>();
        private readonly Dictionary<IntPtr, VerifiedIdentity> blocked = new Dictionary<IntPtr, VerifiedIdentity>();
        private readonly HashSet<IntPtr> disabled = new HashSet<IntPtr>();
        private readonly ConsoleWindow console;
        private readonly DesktopModules modules;
        private readonly IDesktopWindowSource source;
        private readonly DesktopScope scope;
        private readonly Func<bool> enabled;
        private readonly Action pause;
        private readonly bool testing;
        private bool disposed;
        internal readonly TabControl Tabs = new TabControl { Dock = DockStyle.Fill };
        internal DesktopTurn Selected
        {
            get
            {
                var item = windows.Values.FirstOrDefault(value => value.Page == Tabs.SelectedTab);
                return item == null ? null : item.Pane.Current;
            }
        }
        internal bool Current(DesktopTurn turn)
        {
            Workspace item;
            return turn != null && turn == Selected && windows.TryGetValue(turn.Window, out item) &&
                item.Frame != null && item.Frame.Identity == turn.Identity && Valid(item.Frame);
        }
        internal int Count { get { return windows.Count; } }
        internal Workspace this[IntPtr handle] { get { return windows[handle]; } }

        internal WindowWorkspaces(ConsoleWindow console, DesktopModules modules, IDesktopWindowSource source,
            DesktopScope scope, bool testing, Func<bool> enabled, Action pause, Control surface = null)
        {
            this.console = console; this.modules = modules; this.source = source; this.scope = scope;
            this.testing = testing; this.enabled = enabled; this.pause = pause;
            (surface ?? console.Session).Controls.Add(Tabs); Tabs.BringToFront();
        }

        private bool Valid(ObservedChat frame)
        {
            VerifiedIdentity old;
            if (disposed || !enabled() || scope.Stop.IsCancellationRequested || disabled.Contains(frame.Window) ||
                frame.Identity == null || !frame.Identity.Valid(scope) || frame.Generation <= 0 || frame.View == null ||
                frame.View.Rows == null || String.IsNullOrWhiteSpace(frame.View.Title)) return false;
            if (blocked.TryGetValue(frame.Window, out old) && frame.Identity.Plugin == old.Plugin &&
                frame.Identity.Binding == old.Binding && frame.Identity.Round <= old.Round && frame.Identity.Revision <= old.Revision)
                return false;
            return source.Recheck(frame) && !disposed && enabled() && !scope.Stop.IsCancellationRequested;
        }

        private void Remove(IntPtr handle)
        {
            Workspace item;
            if (!windows.TryGetValue(handle, out item)) return;
            windows.Remove(handle);
            Tabs.TabPages.Remove(item.Page); item.Dispose();
        }

        private Workspace Add(IntPtr handle)
        {
            var item = new Workspace(console, modules, testing);
            windows.Add(handle, item);
            item.Pane.Pause.Click += delegate { pause(); };
            item.Disable.Click += delegate {
                if (disposed) return;
                disabled.Add(handle);
                try { Remove(handle); source.DisableWindow(handle); }
                catch (Exception) { pause(); }
            };
            Tabs.TabPages.Add(item.Page);
            return item;
        }

        internal Action Prepare(HashSet<IntPtr> handles, HashSet<Snapshot> views)
        {
            var frames = (source.Windows ?? new ObservedChat[0]).ToArray();
            var valid = new Dictionary<IntPtr, ObservedChat>();
            foreach (var frame in frames)
            {
                if (frame == null || frame.Window == IntPtr.Zero || !handles.Add(frame.Window) ||
                    frame.View == null || !views.Add(frame.View)) throw new InvalidOperationException();
                valid.Add(frame.Window, frame);
            }
            return () => Update(frames, valid);
        }

        private void Update(ObservedChat[] frames, Dictionary<IntPtr, ObservedChat> valid)
        {
            if (disposed) return;
            foreach (var handle in windows.Keys.ToArray())
            {
                ObservedChat frame;
                if (!valid.TryGetValue(handle, out frame) || !Valid(frame)) Remove(handle);
            }
            foreach (var frame in frames)
            {
                if (!Valid(frame)) continue;
                Workspace item;
                if (!windows.TryGetValue(frame.Window, out item)) item = Add(frame.Window);
                if (item.Follow != null && !item.Follow.Follow(frame.Window)) { Remove(frame.Window); continue; }
                var previous = item.Frame;
                if (previous == frame && item.Pane.Current != null && !item.Pane.Current.Stop.IsCancellationRequested) continue;
                if (previous != null && (previous.Generation > frame.Generation ||
                    (previous.Identity.Binding != frame.Identity.Binding && frame.Generation == previous.Generation)))
                    throw new InvalidOperationException();
                bool successor = previous != null && !frame.Baseline && previous.Generation == frame.Generation &&
                    previous.Identity.Binding == frame.Identity.Binding && previous.Identity.Round < frame.Identity.Round;
                item.Frame = frame;
                item.Page.Text = scope.Account + " · " + frame.View.Title.Replace("&", "&&") + " · " + frame.Generation;
                item.Pane.Bind(scope, frame, () => item.Frame == frame && Valid(frame), successor);
                if (item.Pane.Current == null) Remove(frame.Window);
            }
        }

        internal void Invalidate()
        {
            foreach (var pair in windows.ToArray())
            {
                if (pair.Value.Frame != null) blocked[pair.Key] = pair.Value.Frame.Identity;
                Remove(pair.Key);
            }
        }

        public void Dispose()
        {
            disposed = true; Invalidate(); Tabs.Dispose(); blocked.Clear(); disabled.Clear();
        }
    }
}
