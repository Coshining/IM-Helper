#if SINGLE_OFFLINE
using System;
using System.Threading;
using Device = IMHelper.WeixinDevice.SingleTest.SyntheticSingleTestDevice;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal static partial class SingleTestSuite
    {
        private static void Refusals()
        {
            using (var device = new Device())
            {
                var machine = new SingleTestMachine(device, device.Sandbox);
                Check(machine.Issue(Guid.Empty, device.Select()) == null);
                Check(machine.Issue(Guid.NewGuid(), device.Select("其他")) == null);
                Check(machine.Issue(Guid.NewGuid(), device.Select(group: true)) == null);
                Check(machine.Issue(Guid.NewGuid(), device.Select(confirmed: false)) == null);
                Check(machine.Issue(Guid.NewGuid(), device.Select(seconds: -1)) == null);
                device.Window = Device.Binding(handle: 0);
                Check(machine.Issue(Guid.NewGuid(), device.Select()) == null);
                Check(device.Foregrounds == 0);
            }
            Deny(device => device.Foreground = false, noBinding: true, noIdentity: true, noRead: true);
            foreach (var binding in new[] { Device.Binding(2), Device.Binding(pid: 8), Device.Binding(thread: 8),
                Device.Binding(start: 8), Device.Binding(lifetime: 8), Device.Binding(focus: 8) })
                Deny(device => device.Window = binding, noIdentity: true, noRead: true);
            Deny(device => device.Identity = null, noRead: true);
            Deny(device => device.Identity = new IdentityProof(IdentitySource.Unknown, device.Identity.AccountKey,
                device.Identity.SessionKey, device.Identity.ConversationKey), noRead: true);
            Deny(device => device.Identity = new IdentityProof(IdentitySource.IndependentAssistant, Guid.NewGuid(),
                device.Identity.SessionKey, device.Identity.ConversationKey), noRead: true);
            Deny(device => device.Identity = new IdentityProof(IdentitySource.IndependentAssistant,
                device.Identity.AccountKey, Guid.NewGuid(), device.Identity.ConversationKey), noRead: true);
            Deny(device => device.Identity = new IdentityProof(IdentitySource.IndependentAssistant,
                device.Identity.AccountKey, device.Identity.SessionKey, Guid.NewGuid()), noRead: true);
            Deny(device => device.Draft = " ");
            Deny(device => device.Draft = null);
            Deny(device => device.Draft = SingleTestMachine.FixedBody);
            Deny(device => device.Unique = false);
            Deny(device => device.Focused = false);
            Deny(device => device.ClearIme = false);
            Deny(device => device.Uninterrupted = false);
            Deny(device => device.Exclusive = false);
            Deny(device => device.NoDialog = false);
            Deny(device => device.Anchor = Guid.Empty);
            Deny(device => device.BeforeFill = () => device.Draft = " ");
            Deny(device => device.BeforeFill = () => device.Window = Device.Binding(focus: 99));
            Deny(device => device.BeforeFill = () => device.Stop.Cancel());
            Deny(device => device.AfterFill = () => device.Draft += " ", 1);
            Deny(device => device.AfterFill = () => device.Tail++, 1);
            Deny(device => device.AfterFill = () => { throw new InvalidOperationException(); }, 1);
            DenyCommit(device => device.Draft += " ");
            DenyCommit(device => device.Pair = Guid.NewGuid());
            DenyCommit(device => device.Anchor = Guid.NewGuid());
            DenyCommit(device => device.Stop.Cancel());
            DenyCommit(device => device.BeforeInvoke = () => device.ClearIme = false);
            DenyCommit(device => device.BeforeInvoke = () => device.Uninterrupted = false);
            DenyCommit(device => device.BeforeInvoke = () => device.Identity = null);
            DenyCommit(device => device.BeforeInvoke = () => device.Foreground = false);
        }

        private static void Deny(Action<Device> change, int fills = 0, bool noBinding = false,
            bool noIdentity = false, bool noRead = false)
        {
            using (var device = new Device())
            {
                var machine = new SingleTestMachine(device, device.Sandbox);
                var grant = machine.Issue(Guid.NewGuid(), device.Select());
                Check(grant != null);
                change(device);
                Check(machine.Prepare(grant) != SingleTestState.Prepared);
                Check(!noBinding || device.Bindings == 0);
                Check(!noIdentity || device.Identities == 0);
                Check(!noRead || device.Reads == 0);
                Check(machine.Prepare(grant) == SingleTestState.Rejected);
                Check(machine.CommitAsync(grant).Result == SingleTestState.Rejected);
                Check(device.Fills == fills && device.Invokes == 0);
            }
        }

        private static void DenyCommit(Action<Device> change)
        {
            using (var device = new Device())
            {
                var machine = new SingleTestMachine(device, device.Sandbox);
                var grant = machine.Issue(Guid.NewGuid(), device.Select());
                Check(machine.Prepare(grant) == SingleTestState.Prepared);
                change(device);
                Check(machine.CommitAsync(grant).Result != SingleTestState.Succeeded);
                Check(machine.CommitAsync(grant).Result == SingleTestState.Rejected);
                Check(device.Invokes == 0 && device.Observes == 0);
            }
        }

        private static void Echoes()
        {
            Observe(device => device.Result(position: 10));
            Observe(device => device.Result(added: 2));
            Observe(device => device.Result(self: false));
            Observe(device => device.Result(continuous: false));
            Observe(device => device.Result(uninterrupted: false));
            Observe(device => device.Result(body: SingleTestMachine.FixedBody + " "));
            Observe(device => device.Result(anchor: Guid.NewGuid()));
            Observe(device => device.Result(window: Device.Binding(lifetime: 8)));
            Observe(device => device.Result(identity: new IdentityProof(IdentitySource.IndependentAssistant,
                Guid.NewGuid(), device.Identity.SessionKey, device.Identity.ConversationKey)));
            Observe(device => device.Result(Delivery.Unknown));
            Observe(device => device.Result(Delivery.FailureMarker), SingleTestState.Failed);
            Observe(device => null);
            Observe(device => { device.Foreground = false; return device.Result(); });
            Observe(device => { throw new InvalidOperationException(); });
            Observe(device => { Thread.Sleep(80); return device.Result(); }, timeout: 40);
            Observe(device => device.Result(Delivery.Pending, 0, 10), timeout: 40);
            Observe(device => device.Observes == 1 ? device.Result(Delivery.Pending, 0, 10) : device.Result(),
                SingleTestState.Succeeded);
            Observe(device => device.Result(), throwOnInvoke: true);
        }

        private static void Observe(Func<Device, EchoProof> observed, SingleTestState expected = SingleTestState.Unknown,
            int timeout = 10000, bool throwOnInvoke = false)
        {
            using (var device = new Device())
            {
                var machine = new SingleTestMachine(device, device.Sandbox, timeout);
                var grant = machine.Issue(Guid.NewGuid(), device.Select());
                Check(machine.Prepare(grant) == SingleTestState.Prepared);
                device.Echo = () => observed(device);
                if (throwOnInvoke) device.AfterInvoke = () => { throw new InvalidOperationException(); };
                Check(machine.CommitAsync(grant).Result == expected);
                Check(machine.CommitAsync(grant).Result == SingleTestState.Rejected);
                Check(device.Invokes == 1 && device.Observes == (throwOnInvoke ? 0 : expected == SingleTestState.Succeeded ? 2 : 1));
                Check(new SingleTestMachine(device, device.Sandbox).Issue(Guid.NewGuid(), device.Select()) == null);
            }
        }
    }
}
#endif
