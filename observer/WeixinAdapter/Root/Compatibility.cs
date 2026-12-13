#if IMHELPER_APP
using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Automation;
using IMHelper.App;

namespace IMHelper.WeixinDevice
{
    internal enum RootResult { Unknown, Mismatch, Match }

    internal interface IRootProperties
    {
        bool? Owner(WindowProof proof);
        long Started { get; }
        string Executable { get; }
        string Version { get; }
        bool Attach(IntPtr original);
        int ProcessId { get; }
        IntPtr Handle { get; }
        string ClassName { get; }
        bool? IsWindow { get; }
    }

    internal sealed class WindowsRoot : IRootProperties
    {
        private int pid;
        private AutomationElement root;

        public bool? Owner(WindowProof proof)
        {
            int thread = Desktop.GetWindowThreadProcessId(proof.Handle, out pid);
            if (thread == 0 || pid <= 0) return null;
            return thread == proof.ThreadId && pid == proof.Pid;
        }

        public long Started
        {
            get { using (var process = Process.GetProcessById(pid)) return process.StartTime.ToUniversalTime().Ticks; }
        }

        public string Executable
        {
            get { using (var process = Process.GetProcessById(pid)) return process.ProcessName; }
        }

        public string Version
        {
            get { using (var process = Process.GetProcessById(pid)) return process.MainModule.FileVersionInfo.FileVersion; }
        }

        public bool Attach(IntPtr original)
        {
            var request = new CacheRequest { TreeScope = TreeScope.Element, TreeFilter = Automation.RawViewCondition };
            using (request.Activate()) root = AutomationElement.FromHandle(original);
            return root != null;
        }

        public int ProcessId { get { return root.Current.ProcessId; } }
        public IntPtr Handle { get { return new IntPtr(root.Current.NativeWindowHandle); } }
        public string ClassName { get { return root.Current.ClassName; } }
        public bool? IsWindow
        {
            get
            {
                var type = root.GetCurrentPropertyValue(AutomationElement.ControlTypeProperty, true);
                if (!(type is ControlType)) return null;
                return (ControlType)type == ControlType.Window;
            }
        }
    }

    internal sealed class RootCompatibility
    {
        private sealed class Attempt { internal int Used; }
        private readonly ConditionalWeakTable<WindowProof, Attempt> attempts = new ConditionalWeakTable<WindowProof, Attempt>();
        private readonly Func<IRootProperties> create;
        internal RootCompatibility(Func<IRootProperties> create) { this.create = create; }

        private static RootResult Compare<T>(Func<bool> valid, Func<T> read, T expected, T unavailable)
        {
            if (!valid()) return RootResult.Unknown;
            T value = read();
            if (!valid() || Object.ReferenceEquals(value, null) || Object.Equals(value, unavailable)) return RootResult.Unknown;
            return Object.Equals(expected, value) ? RootResult.Match : RootResult.Mismatch;
        }

        internal RootResult Once(DesktopScope scope, WindowGrant grant)
        {
            if (scope == null || scope.SelectedWindow == null || grant == null) return RootResult.Unknown;
            var proof = scope.SelectedWindow;
            var attempt = attempts.GetValue(proof, unused => new Attempt());
            if (Interlocked.Exchange(ref attempt.Used, 1) != 0) return RootResult.Unknown;
            try
            {
                Func<bool> valid = () => grant.CurrentFor(scope);
                if (!valid()) return RootResult.Unknown;
                var source = create();
                var steps = new Func<RootResult>[] {
                    () => Compare<bool?>(valid, () => source.Owner(proof), true, null),
                    () => Compare(valid, () => source.Started, proof.ProcessStart, 0L),
                    () => Compare(valid, () => source.Executable, "Weixin", String.Empty),
                    () => Compare(valid, () => source.Version, "4.2.1.11", String.Empty),
                    () => Compare(valid, () => source.Attach(proof.Handle), true, false),
                    () => Compare(valid, () => source.ProcessId, proof.Pid, 0),
                    () => Compare(valid, () => source.Handle, proof.Handle, IntPtr.Zero),
                    () => Compare(valid, () => source.ClassName, "mmui::ChatSingleWindow", String.Empty),
                    () => Compare<bool?>(valid, () => source.IsWindow, true, null)
                };
                foreach (var step in steps)
                {
                    RootResult result = step();
                    if (result != RootResult.Match) return result;
                }
                return valid() ? RootResult.Match : RootResult.Unknown;
            }
            catch (Exception) { return RootResult.Unknown; }
        }
    }

    internal sealed class RootCheckEntry
    {
        internal const string Mode = "普通微信 · 仅检查根控件";
        private readonly RootCompatibility compatibility;
        private readonly Preflight preflight;
        private readonly ConditionalWeakTable<DesktopScope, Report> reports = new ConditionalWeakTable<DesktopScope, Report>();

        internal sealed class Report
        {
            internal Action<RootResult> Changed { get; set; }
            internal RootResult Result { get; private set; }
            internal void Publish(RootResult result)
            {
                Result = result;
                if (Changed != null) Changed(result);
            }
        }

        internal RootCheckEntry(Preflight preflight, Func<IRootProperties> create)
        {
            this.preflight = preflight;
            compatibility = new RootCompatibility(create);
        }

        internal Report For(DesktopScope scope)
        {
            return reports.GetValue(scope, unused => new Report());
        }

        internal IDesktopObserver Run(DesktopScope scope)
        {
            if (scope != null && scope.SelectedWindow != null && WindowGrant.Restricted(scope))
                For(scope).Publish(compatibility.Once(scope, preflight.Grant(scope)));
            return new NoChat();
        }

        private sealed class NoChat : IDesktopObserver
        {
            public ObservedChat Current { get { return null; } }
            public bool Recheck(ObservedChat chat) { return false; }
            public void Dispose() { }
        }
    }
}
#endif
