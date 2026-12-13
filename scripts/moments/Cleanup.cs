using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;
using IMHelper.Moments;
using IMHelper.Privacy;

static partial class Checks
{
    static CleanupExecutionContext Ticket(CleanupInventory snapshot, params OwnedArtifact[] subset)
    {
        if (subset.Length > 0) snapshot = new CleanupInventory(snapshot.Target, snapshot.Module, snapshot.Revision, subset, snapshot.Cloud);
        return new CleanupExecutionContext(snapshot, Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None);
    }

    static void RejectCleanup(Action clean, string label)
    {
        try { clean(); }
        catch (InvalidDataException) { Check(true, label); return; }
        throw new Exception(label);
    }

    static void Cleanup(string root)
    {
        var modules = new DesktopModules();
        var registry = new PrivacyRegistry();
        modules.BindPrivacy(registry);
        foreach (PrivacyModule module in Enum.GetValues(typeof(PrivacyModule)))
            if (module != PrivacyModule.Moments) modules.RegisterPrivacyDrain(module, ignored => true);
        var pair = registry.Find(PrivacyModule.Moments);
        var account = PrivacyTarget.ForAccount("weixin", "合成甲");
        var other = PrivacyTarget.ForAccount("weixin", "合成乙");
        Check(pair != null && pair.Supports(PrivacyModule.Moments, account) && pair.Cleaner != (object)pair.Inventory, "独立注册");
        var cleaner = new MomentsCleaner(() => root);
        var inventory = new MomentsInventory(() => root);
        Check(!cleaner.Supports(PrivacyTarget.ForSession("weixin", account.Account, "甲")) &&
            !cleaner.Supports(PrivacyTarget.ForAccount("else", account.Account)), "会话及其他插件不清理账号");
        var empty = inventory.Read(account);
        Check(empty.Revision != Guid.Empty && empty.Revision == inventory.Read(account).Revision && !empty.Artifacts.Any(), "空库稳定版本");
        var book = Seed();
        var round = new Round(book, Start);
        round.Page(new[] { new Entry(Start, "林", "新店", "刚刚"), new Entry(Start, "陈", "收银", "刚刚"),
            new Entry(Start, "林", "旧动态", "2分钟前") });
        round.Apply(book);
        book.Editions.Add(new Edition { From = Start.AddDays(-1), End = Start });
        using (var store = new Vault(root, account.Account)) store.Write(book);
        Check(inventory.Read(account) == null, "未核实账号不能盘点");
        RejectCleanup(() => cleaner.Clean(Ticket(empty)), "缺证拒删");
        book.RecordOwner(account.Account);
        using (var store = new Vault(root, account.Account)) store.Write(book);
        var snapshot = inventory.Read(account);
        Check(snapshot.Artifacts.Count == 2 && snapshot.Artifacts.All(item => item.Kind == ArtifactKind.Cache &&
            account.SameAs(item.Owner) && !Object.ReferenceEquals(account, item.Owner)), "从盘上核对归属");
        var first = snapshot.Artifacts.First();
        RejectCleanup(() => cleaner.Clean(Ticket(snapshot, new OwnedArtifact(other, first.Kind, first.Id))), "错账号");
        RejectCleanup(() => cleaner.Clean(Ticket(snapshot, new OwnedArtifact(account, ArtifactKind.Summary, first.Id))), "禁止删日报");
        RejectCleanup(() => cleaner.Clean(Ticket(snapshot, first, first)), "重复清单");
        RejectCleanup(() => cleaner.Clean(Ticket(snapshot, new OwnedArtifact(account, first.Kind, Guid.NewGuid()))), "未知记录");
        cleaner.Clean(Ticket(snapshot, first));
        RejectCleanup(() => cleaner.Clean(Ticket(snapshot)), "过时版本");
        var after = inventory.Read(account);
        Check(after.Artifacts.Single().Id == snapshot.Artifacts.Last().Id, "只按清单清理");
        cleaner.Clean(Ticket(after));
        using (var store = new Vault(root, account.Account))
        {
            var kept = store.Snapshot();
            Check(kept.Posts.Count == 2 && kept.Posts.All(post => post.Reason == null) && kept.Anchor == book.Anchor &&
                kept.Marks.Count == book.Marks.Count && kept.Editions.Single().Items(kept).Length == 2, "保留动态、日报、去重");
        }
        Check(inventory.Read(account).Artifacts.Count == 0 && inventory.Read(other).Artifacts.Count == 0, "核销及隔离");
        using (var session = new CancellationTokenSource())
        using (var left = new MomentsPanel(account.Account, "甲", false, true, session.Token, modules.Gate))
        using (var right = new MomentsPanel(account.Account, "乙", false, true, session.Token, modules.Gate))
        {
            var one = left.LinkSample(modules, book);
            var two = right.LinkSample(modules, book);
            Check(modules.RevokeMomentsPrivacy(PrivacyTarget.ForGroup("weixin", account.Account, "甲")) &&
                modules.RevokeMomentsPrivacy(PrivacyTarget.ForDrill("weixin", account.Account, "甲")) &&
                modules.RevokeMomentsPrivacy(PrivacyTarget.ForSession("other", account.Account, "甲")) &&
                modules.RevokeMomentsPrivacy(PrivacyTarget.ForSession("weixin", other.Account, "甲")) &&
                !one.IsCancellationRequested && !two.IsCancellationRequested, "群、演练、插件、账号隔离");
            var target = PrivacyTarget.ForSession("weixin", account.Account, "甲");
            Check(Task.Run(() => modules.DrainPrivacy(target)).Result && one.IsCancellationRequested && !two.IsCancellationRequested,
                "撤销回执核对会话范围");
            Application.DoEvents();
            Check(left.NoDraft && !right.NoDraft, "会话撤销且保留其他联系人");
            Check(modules.RevokeMomentsPrivacy(target) && !modules.MomentsAllowed(account.Account, "甲") &&
                modules.MomentsAllowed(account.Account, "乙") && modules.MomentsAllowed(account.Account, null), "拒绝重新关联");
            Check(book.Posts.Count == 2 && book.Editions.Single().Items(book).Length == 2, "会话撤销不影响动态和日报");
            var held = right.Access.Open(root);
            Check(Task.Run(() => modules.DrainPrivacy(account)).Result && two.IsCancellationRequested &&
                !modules.MomentsAllowed(account.Account, null), "账号同步撤销");
            Application.DoEvents();
            Check(right.NoDraft && inventory.Read(account).Revision == held.Revision, "释放库锁且不回填");
            try { right.Access.Write(held); throw new Exception("撤销后仍可写入"); }
            catch (OperationCanceledException) { Check(true, "阻止撤销后写盘"); }
        }
    }
}

namespace IMHelper.Moments
{
    internal sealed partial class MomentsPanel
    {
        internal bool NoDraft { get { return suggestion == null && draft.Text == "" && !draft.CanUndo && !verified.Checked; } }

        internal CancellationToken LinkSample(DesktopModules modules, Book sample)
        {
            modules.TrackMoments(this);
            var scope = new DesktopScope(account, contact, false, false, stop);
            var turn = new DesktopTurn(scope, IntPtr.Zero, 1, new Snapshot(contact, new Bubble(false, "模拟")), stop, false);
            turn.Identity = new VerifiedIdentity("weixin", account, contact, false, "", 1, 1, 1, stop, () => true);
            book = sample;
            var post = book.Posts.First();
            var previous = post.First;
            post.First = DateTime.Now;
            RefreshViews();
            Attach(scope, new WeakReference<DesktopTurn>(turn), () => modules.MomentsAllowed(account, contact));
            verified.Checked = true;
            post.First = previous;
            draft.Text = "合成草稿";
            return suggestion.Stop;
        }
    }
}
