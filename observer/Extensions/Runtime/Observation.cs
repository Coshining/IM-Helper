using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using IMHelper.Extensions.V1;

namespace IMHelper.Extensions
{
    internal sealed class Observation
    {
        internal readonly WindowInfo Window;
        internal readonly Chat Chat;
        internal readonly VerifiedFrame Proof;
        internal Observation(WindowInfo window, Chat chat, VerifiedFrame proof = null)
        {
            Preview.Validate(chat);
            if (window.binding.window != chat.binding.window || window.binding.generation != chat.binding.generation)
                throw new InvalidDataException("result.binding");
            Window = window; Chat = chat; Proof = proof;
        }
    }

    internal interface IObservationSource : IDisposable
    {
        Observation[] Read(CancellationToken stop);
    }

    internal sealed class StandardControls : IObservationSource
    {
        private readonly Package package;
        private readonly ControlDriver driver;
        private volatile bool disposed;

        internal StandardControls(Package package)
        {
            this.package = package;
            driver = new ControlDriver(package.Rules);
        }

        private List<ControlText> Extract(AutomationElement window, CancellationToken stop)
        {
            var nodes = new List<ControlText>();
            var controls = window.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            foreach (AutomationElement element in controls)
            {
                stop.ThrowIfCancellationRequested();
                if (disposed) throw new ObjectDisposedException("plugin");
                var state = element.Current;
                if (state.IsPassword || state.IsOffscreen || String.IsNullOrEmpty(state.AutomationId)) continue;
                var id = state.AutomationId;
                string value = "";
                if (id == package.Rules.Input)
                {
                    object pattern;
                    value = !element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) ? null :
                        String.IsNullOrEmpty(((ValuePattern)pattern).Current.Value) ? "" : "*";
                }
                else if (id.StartsWith(package.Rules.Peer, StringComparison.Ordinal) ||
                    id.StartsWith(package.Rules.Self, StringComparison.Ordinal) || id.StartsWith(package.Rules.Other, StringComparison.Ordinal) ||
                    id.StartsWith(package.Rules.SystemLine, StringComparison.Ordinal) || id.StartsWith(package.Rules.Unknown, StringComparison.Ordinal))
                    value = state.Name;
                nodes.Add(new ControlText(id, value));
            }
            return nodes;
        }

        public Observation[] Read(CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            if (disposed) throw new ObjectDisposedException("plugin");
            var found = new List<Observation>();
            foreach (var process in Process.GetProcessesByName(package.Target))
            using (process)
            {
                var info = process.MainModule.FileVersionInfo;
                var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
                if (version < package.Lowest || version > package.Highest) continue;
                var match = new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id),
                    new PropertyCondition(AutomationElement.NameProperty, package.Rules.Window));
                foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children, match))
                {
                    stop.ThrowIfCancellationRequested();
                    var state = window.Current;
                    if (state.IsOffscreen || state.NativeWindowHandle == 0 || state.ProcessId != process.Id) continue;
                    var handle = process.Id + ":" + state.NativeWindowHandle;
                    var chat = driver.Match(handle, state.Name, Extract(window, stop));
                    var check = driver.Match(handle, window.Current.Name, Extract(window, stop));
                    if (chat.binding.generation != check.binding.generation || chat.tail != check.tail || window.Current.IsOffscreen)
                        throw new InvalidDataException("result.binding");
                    var bounds = window.Current.BoundingRectangle;
                    found.Add(new Observation(new WindowInfo { binding = chat.binding, visible = true,
                        x = (int)bounds.Left, y = (int)bounds.Top, width = (int)bounds.Width, height = (int)bounds.Height }, chat));
                }
            }
            driver.Retain(found.Select(item => item.Chat.binding.window));
            return found.ToArray();
        }

        public void Dispose() { disposed = true; }
    }

    internal static class ObservationFactory
    {
        internal static IObservationSource Start(Package reviewed, string approvedDigest, string[] permissions, CancellationToken stop,
            Publisher trusted = null)
        {
            stop.ThrowIfCancellationRequested();
            var package = new Package(reviewed.Folder);
            if (trusted != null && (trusted.Digest != package.Digest || !package.Capabilities.Contains("attest")))
                throw new InvalidDataException("attest.package");
            var policy = trusted == null ? new[] { "observe" } : new[] { "observe", "attest" };
            var grants = package.Grant(approvedDigest, permissions, package.Capabilities, policy);
            if (package.Digest != reviewed.Digest || !grants.Contains("observe") || package.Permissions.Except(new[] { "read" }).Any())
                throw new InvalidDataException("policy.readOnly");
            if (package.IsProgram) return new ProcessSource(package, grants, stop, trusted);
            return new StandardControls(package);
        }
    }
}
