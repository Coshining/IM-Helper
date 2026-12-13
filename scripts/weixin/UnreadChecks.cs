using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IMHelper.App;
using IMHelper.WeixinDevice;

internal static partial class Checks
{
    private sealed class ListDevice : IInboxDevice
    {
        internal int Scans, Opens;
        internal int Count = 3;
        internal Action Before;

        private Unread Item()
        {
            return new Unread { Chat = "group", Batch = "b", Count = Count, Group = true, Muted = true, Verified = true };
        }

        public IEnumerable<InboxPage> Pages(bool scroll, Func<bool> valid)
        {
            Scans++;
            yield return new InboxPage { Account = "acct", Rows = new[] { Item(),
                new Unread { Chat = "pin", Pinned = true, Batch = "a", Verified = true },
                new Unread { Chat = "excluded", Batch = "c", Verified = true } } };
            if (scroll && valid()) yield return new InboxPage { Account = "acct", Last = true, Rows = new[] { Item() } };
        }

        public bool Open(string account, Unread item, Func<bool> valid)
        {
            if (Before != null) Before();
            if (account != "acct" || !item.Matches(Item()) || !valid()) return false;
            Opens++;
            return true;
        }
    }

    private static void Discovery()
    {
        using (var stop = new CancellationTokenSource())
        {
            uint input = unchecked((uint)Environment.TickCount - 60000);
            var gate = new DesktopGate(() => input);
            var scope = new DesktopScope("acct", "group", true, false, stop.Token);
            var device = new ListDevice();
            var inbox = new Inbox(scope, gate, device);
            var exclude = new[] { "excluded" };
            var allow = new[] { "group", "excluded" };
            inbox.Scan(); Check(device.Scans == 0, "follow");
            inbox.Configure(true, false, exclude, allow);
            inbox.Scan(); Check(inbox.Gap != null && device.Opens == 0, "partial");
            inbox.Configure(true, true, exclude, allow);
            inbox.Scan(); Check(inbox.Gap == null && inbox.Rows.Length == 2, "pages");
            var old = inbox.Rows.Single(row => row.Group);
            device.Count++;
            inbox.Scan();
            var pin = inbox.Rows.Single(row => row.Pinned);
            var group = inbox.Rows.Single(row => row.Group);
            Check(pin.Count == null && !inbox.Open(pin, true) && !inbox.Open(old, true), "allowlist");
            Check(group.Count == 4 && group.Muted && inbox.Open(group, true) && !inbox.Open(group, true), "batch");
            device.Count = 0;
            inbox.Scan(); Check(inbox.Rows.Length == 1 && device.Opens == 1, "read");
            foreach (var fault in new[] { "read", "input", "cancel" })
            {
                inbox = new Inbox(scope, gate, device);
                device.Count = 1;
                inbox.Configure(true, true, exclude, allow);
                inbox.Scan();
                device.Before = () => { if (fault == "input") input++; else if (fault == "cancel") inbox.Stop();
                    else device.Count = 0; };
                Check(!inbox.Open(inbox.Rows.Single(row => row.Group), true) && device.Opens == 1, fault);
            }
        }
        Console.WriteLine("synthetic unread pages + consent + interruption pass");
    }
}
