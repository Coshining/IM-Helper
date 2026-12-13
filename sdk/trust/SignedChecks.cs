#if SDK_TRUST
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using IMHelper.Extensions;
using IMHelper.Extensions.V1;
using IMHelper.App;

namespace IMHelper.Sdk
{
    internal sealed class SignedChecks : IApplicationAuthority
    {
        private readonly Binding binding = new Binding { window = "71", generation = 1 };
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly RSACryptoServiceProvider authority = new RSACryptoServiceProvider(2048) { PersistKeyInCsp = false };
        private AttestedPlugin plugin;
        private FrameVerifier verifier;
        private bool installed = true, validWindow = true;
        private Action<SourceFrame> mutate;
        private Attestation saved;

        private static void Require(bool ok, string field)
        {
            if (!ok) throw new InvalidOperationException(field);
        }

        private static void Reject(Action action, string field)
        {
            try { action(); }
            catch (InvalidDataException error) { Require(error.Message == field, error.Message); return; }
            throw new InvalidOperationException(field);
        }

        public Attestation ReadCurrentAndSign(Challenge challenge)
        {
            var frame = new SourceFrame {
                application = "TestIM", image = new string('b', 64), handle = "71", pid = 123, start = "456",
                positions = new[] { "41", "42" },
                chat = new Chat { binding = binding, account = "account-one", conversation = "peer-one", title = "同名",
                    evidence = "untrusted", tail = "b", bottom = true, phase = "live", input = "empty", button = true,
                    messages = new[] { new Message { anchor = "a", text = "合成问候", direction = "self" },
                        new Message { anchor = "b", text = "合成回复", direction = "other" } } }
            };
            if (mutate != null) mutate(frame);
            return SourceSignature.Sign(challenge, frame, authority);
        }

        private Attestation Request(Challenge request)
        {
            var call = Rpc.Parse(Rpc.Frame(2, "chat.attest", request));
            var reply = plugin.Handle(call);
            return (Attestation)Rpc.Parse(Rpc.Frame(2, "chat.attest", reply, true), "chat.attest").Payload;
        }

        private void Invalid(Action<SourceFrame> change, string field)
        {
            mutate = change;
            Reject(() => verifier.Read(binding, Request), field);
            mutate = null;
        }

        private void Run()
        {
            var pin = Publisher.Fixture(authority.ExportParameters(false).Modulus, () => installed,
                frame => validWindow && frame.pid == 123 && frame.handle == "71" && frame.start == "456");
            verifier = new FrameVerifier(pin, "run", stop.Token);
            plugin = new AttestedPlugin(this, call => new Ready { reason = "", protocol = 1,
                targetVersion = "1.0", capabilities = ((Hello)call.Payload).grants });
            var hello = new Hello { protocol = 1, instance = "run", grants = new[] { "observe" } };
            plugin.Handle(Rpc.Parse(Rpc.Frame(1, "initialize", hello)));
            Reject(() => verifier.Read(binding, request => {
                var result = plugin.Handle(Rpc.Parse(Rpc.Frame(2, "chat.attest", request)));
                Require(result is Fault && ((Fault)result).code == -32006, "preview");
                throw new InvalidDataException("denied");
            }), "denied");
            hello.grants = new[] { "observe", "attest" };
            plugin.Handle(Rpc.Parse(Rpc.Frame(1, "initialize", hello)));
            var first = verifier.Read(binding, challenge => saved = Request(challenge));
            Require(first.Position == 42 && first.Handle.ToInt64() == 71 && first.Speaker == "peer-one", "source");
            var guard = new ReadOnlyTurns(null);
            var identity = guard.Issue(pin.Plugin, first, 1, stop.Token, () => !stop.IsCancellationRequested);
            var scope = new DesktopScope(first.Chat.account, first.Chat.conversation, false, false, stop.Token);
            var view = new Snapshot(first.Chat.title, new Bubble(false, first.Chat.messages[1].text));
            var turn = new DesktopTurn(scope, first.Handle, 1, view, stop.Token, false) { Identity = identity };
            Require(turn.Verified && guard.Resolve(turn, null).Value == first.Chat.title, "memory.title");
            Require(!identity.Valid(new DesktopScope(scope.Account, scope.Contact, false, true, stop.Token)), "synthetic");
            Require(!identity.Valid(new DesktopScope(scope.Account, "peer-two", false, false, stop.Token)), "contact");
            foreach (DesktopAction action in Enum.GetValues(typeof(DesktopAction)))
                Require(guard.BlockReason(turn, action) != "" && guard.ExecuteAsync(turn, action, "", () => true).Result != "", "actions");
            Reject(() => verifier.Read(binding, unused => saved), "attest.source");
            Reject(() => verifier.Read(binding, challenge => {
                var proof = Request(challenge); proof.frame.chat.messages[1].text = "被改写"; return proof;
            }), "attest.source");
            Reject(() => verifier.Read(binding, challenge => {
                var another = (Challenge)Rpc.Parse(Rpc.Frame(2, "chat.attest", challenge)).Payload;
                another.version = "9.0"; return Request(another);
            }), "attest.source");
            installed = false; Reject(() => verifier.Read(binding, Request), "attest.source"); installed = true;
            validWindow = false; Reject(() => verifier.Read(binding, Request), "attest.source"); validWindow = true;
            Invalid(frame => frame.application = "SelfReported", "attest.source");
            Invalid(frame => frame.pid++, "attest.source");
            Invalid(frame => frame.chat.conversation = "peer-two", "attest.binding");
            Invalid(frame => frame.chat.account = "account-two", "attest.binding");
            Invalid(frame => frame.chat.messages[0].direction = "unknown", "attest.chat");
            Invalid(frame => frame.chat.messages[1].text = "同位置不同内容", "attest.conflict");
            Invalid(frame => frame.positions = new[] { "42", "41" }, "attest.order");
            Invalid(frame => frame.positions = new[] { "39", "40" }, "attest.rollback");
            Invalid(frame => frame.positions = new[] { "70", "71" }, "attest.gap");
            mutate = frame => {
                frame.positions = new[] { "42", "43" }; frame.chat.messages[0] = frame.chat.messages[1];
                frame.chat.messages[1] = new Message { anchor = "c", direction = "other", text = "合成回复" }; frame.chat.tail = "c";
            };
            var advanced = verifier.Read(binding, Request);
            Require(advanced.Position == 43, "advance");
            var window = new WindowInfo { binding = binding, visible = true };
            var sample = new IMHelper.Extensions.Observation(window, first.Chat, first);
            using (var sidebar = new SidebarObserver(scope, guard, pin))
            {
                sidebar.Replay(sample);
                var accepted = sidebar.Current;
                Require(accepted.Identity.Valid(scope) && accepted.Window == first.Handle && accepted.Baseline, "sidebar.initial");
                sidebar.Replay(sample);
                Require(sidebar.Current == accepted, "sidebar.repeat");
                sidebar.Replay(new IMHelper.Extensions.Observation(window, advanced.Chat, advanced));
                Require(!sidebar.Current.Baseline && sidebar.Current.Identity.SourcePosition == 43 &&
                    !accepted.Identity.Valid(scope) && !sidebar.Recheck(accepted), "sidebar.advance");
            }
            using (var preview = new SidebarObserver(scope, guard, null))
            {
                preview.Replay(sample);
                Require(preview.Current.Identity == null && preview.Current.Window == IntPtr.Zero, "sidebar.preview");
            }
            using (var drill = new SidebarObserver(new DesktopScope(scope.Account, scope.Contact, false, true, stop.Token), guard, pin))
            {
                drill.Replay(sample);
                Require(drill.Current.Identity == null, "sidebar.drill");
            }
            stop.Cancel(); Require(first.Lost.IsCancellationRequested && !turn.Verified && guard.Resolve(turn, null) == null, "disconnect");
            try { verifier.Read(binding, Request); throw new InvalidOperationException("revoke"); }
            catch (OperationCanceledException) { }
            Console.WriteLine("T13/T14 合成签名帧：单独授权、挑战、来源、窗口、同名切换、顺序、同文推进和断连通过");
        }

        private static int Main()
        {
            var checks = new SignedChecks();
            try { checks.Run(); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error.GetType().Name + " " + error.Message); return 1; }
            finally { checks.authority.Dispose(); checks.stop.Dispose(); }
        }
    }
}
#endif
