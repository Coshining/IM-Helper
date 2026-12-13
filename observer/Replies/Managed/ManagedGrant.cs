#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using IMHelper.App;

namespace IMHelper.Replies
{
    internal sealed class ManagedGrant : IDisposable
    {
        internal readonly DesktopScope Scope;
        internal readonly ReplyOwner Owner;
        private readonly string plugin;
        private readonly IntPtr window;
        private readonly long binding;
        private readonly Stopwatch age = Stopwatch.StartNew();
        private readonly Queue<TimeSpan> recent = new Queue<TimeSpan>();
        private readonly CancellationTokenSource lifetime;
        private long round, revision;
        private int attempts;
        internal readonly CancellationToken Stop;
        internal readonly Guid Configuration;
        internal readonly string Evidence;
        internal readonly CloudReplyService Service;
        internal bool Busy { get; set; }
        internal string Receipt { get; set; }

        internal ManagedGrant(DesktopTurn turn, Guid configuration, string evidence, CloudReplyService service,
            TimeSpan duration)
        {
            Scope = turn.Scope;
            Owner = new ReplyOwner(turn.Identity);
            window = turn.Window;
            plugin = turn.Identity.Plugin;
            binding = turn.Identity.Binding;
            round = turn.Identity.Round;
            revision = turn.Identity.Revision;
            Configuration = configuration;
            Evidence = evidence;
            Service = service;
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(Scope.Stop, Scope.PrivacyToken(plugin));
            lifetime.CancelAfter(duration);
            Stop = lifetime.Token;
        }

        internal static bool Verified(DesktopTurn turn)
        {
            return turn != null && turn.Scope != null && !turn.Scope.Synthetic &&
                turn.Stop.CanBeCanceled && turn.Scope.Stop.CanBeCanceled && turn.Verified &&
                (!turn.Scope.Group || (turn.Scope.VerifiedPlugin == turn.Identity.Plugin &&
                    !string.IsNullOrWhiteSpace(turn.Identity.Speaker) && turn.Identity.Speaker.Length <= 128 &&
                    !Regex.IsMatch(turn.Identity.Speaker, @"[\p{C}\p{Zl}\p{Zp}]"))) &&
                new[] { turn.Identity.Plugin, turn.Scope.Account, turn.Scope.Contact }.All(value =>
                    !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && !Regex.IsMatch(value, @"[\p{C}\p{Zl}\p{Zp}]")) &&
                turn.View != null && turn.View.Rows != null && turn.View.Rows.Length != 0;
        }

        internal bool Matches(DesktopTurn turn)
        {
            return !Stop.IsCancellationRequested && age.Elapsed < TimeSpan.FromMinutes(30) && turn != null &&
                turn.Scope == Scope && turn.Window == window && Verified(turn) && turn.Identity.Plugin == plugin &&
                turn.Identity.Binding == binding;
        }

        internal bool Start(DesktopTurn turn)
        {
            if (Busy || attempts >= 10 || turn.Identity.Round <= round || turn.Identity.Revision <= revision) return false;
            var elapsed = age.Elapsed;
            while (recent.Count > 0 && elapsed - recent.Peek() >= TimeSpan.FromMinutes(1)) recent.Dequeue();
            if (recent.Count >= 2) return false;
            recent.Enqueue(elapsed);
            attempts++;
            round = turn.Identity.Round;
            revision = turn.Identity.Revision;
            Receipt = null;
            Busy = true;
            return true;
        }

        internal bool SameRound(DesktopTurn turn)
        {
            return Matches(turn) && turn.Identity.Round == round && turn.Identity.Revision == revision;
        }

        internal static bool Allowed(string text)
        {
            return text != null && text.Length <= 16 && Regex.IsMatch(text,
                @"\A(?:你好|您好|早上好|谢谢|感谢)[呀啊]?[！!。～~ ]{0,3}\z");
        }

        internal static string Fingerprint(ReplyContext context)
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer, Encoding.UTF8))
            using (var hash = SHA256.Create())
            {
                var evidence = context.Evidence ?? new ReplyEvidence[0];
                if (evidence.Length > 5) throw new InvalidDataException();
                var fields = new[] { context.Profile, context.Skill, context.Style }.Concat(evidence.SelectMany(item =>
                    new[] { item.Name, item.Version, item.Location, item.Quote }));
                foreach (string value in fields)
                {
                    if (value != null && (value.Length > 4096 || Redactor.UnsafeOutput(value))) throw new InvalidDataException();
                    writer.Write(value ?? "");
                }
                writer.Flush();
                return Convert.ToBase64String(hash.ComputeHash(buffer.ToArray()));
            }
        }

        public void Dispose() { lifetime.Cancel(); lifetime.Dispose(); }
    }
}
#endif
