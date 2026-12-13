#requires -Version 5.1
[CmdletBinding()]
param([switch]$Desktop,[switch]$Privacy)
if ($Privacy) { $Desktop = $true }
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$logs = Join-Path $root 'logs'
$bin = Join-Path $root '.codex/memory-checks'
foreach ($dir in @($logs, $bin)) { [void][IO.Directory]::CreateDirectory($dir) }
$log = Join-Path $logs 'memory-checks.log'
$clock = [Diagnostics.Stopwatch]::StartNew()
function Write-Count([string]$state, [int]$count) {
    $line = '{0:o} memory {1} checks={2} ms={3}' -f [DateTimeOffset]::Now,$state,$count,$clock.ElapsedMilliseconds
    Add-Content -LiteralPath $log -Value $line -Encoding UTF8
    Write-Output $line
}
Write-Count 'start' 0
$checks = @'
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using IMHelper.Memory;
#if MEMORY_PRIVACY
using IMHelper.Privacy;
#endif
#if IMHELPER_APP
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;
using IMHelper.Replies;
internal static class Audit
{
    internal static void Write(string status)
    {
        if (!status.StartsWith("memory_title_rejected reason=", StringComparison.Ordinal))
            throw new InvalidOperationException("unexpected audit event");
    }
}
namespace IMHelper.App
{
    internal interface IDecisionFeed
    {
        void Incoming(DesktopTurn turn, Func<bool> recheck, Action<string> status);
    }
    internal sealed partial class DesktopModules
    {
        internal DesktopModules(MemoryBridge bridge)
        {
            WireMemory(bridge);
            MemoryTitleProvider = turn => new VerifiedChatTitle(turn.Identity,
                turn.Scope.Group ? "群" : turn.Scope.Contact == "id" ? "标题" : "合成");
        }
    }
}
#endif

static class MemoryChecks
{
    static int count;
    static void Check(bool success, string label)
    {
        if (!success) throw new Exception(label);
        count++;
    }

    static readonly ChatScope direct = new ChatScope("demo", "account-a", ChatKind.Direct);
    static readonly WindowRef first = new WindowRef("instance", "batch", 1);
    static readonly WindowRef second = new WindowRef("instance", "batch", 2);
    static void Reject(Action action, string label)
    {
        try { action(); }
        catch (InvalidOperationException) { Check(true, label); return; }
        throw new Exception(label);
    }

    static void Identity(string path)
    {
        string key;
        using (var service = new MemoryService(path, true))
        {
            var one = service.Bind(first, direct, "同名");
            var two = service.Bind(second, direct, "同名", "id-1", true);
            Check(one.NeedsConfirmation && two.NeedsConfirmation && one.Key != two.Key, "temporary");
            Reject(() => service.ExportEncrypted(one), "no transient export");
            Check(!Directory.GetFiles(path,"*.imh",SearchOption.AllDirectories).Any(), "no writes");
            var confirmed = service.Confirm(one, "id-1");
            key = confirmed.Key;
            var other = service.Confirm(two, "id-2");
            Check(!service.IsCurrent(one) && key != other.Key, "same name");
            Reject(() => service.Confirm(one,"id-2"), "late confirm");
            var account = service.Bind(new WindowRef("new", "new", 2), new ChatScope("demo","b",ChatKind.Direct),"同名","id-1");
            Check(!service.IsCurrent(other) && account.Key != key, "reuse and accounts");
            var group = service.Bind(second, new ChatScope("demo","account-a",ChatKind.Group),"同名","id-1");
            Check(group.Key != key, "group key");
            service.Delete(group);
            var bytes = service.ExportEncrypted(confirmed);
            Check(!Encoding.UTF8.GetString(bytes).Contains("同名") && !Encoding.Unicode.GetString(bytes).Contains("同名"), "encrypted");
            service.SetPersistence(false);
            Check(!service.IsCurrent(confirmed) && !service.Bind(first,direct,"同名","id-1").Persistent, "disable");
        }
        using (var service = new MemoryService(path, true))
        {
            var pending = service.Bind(first, direct, "改名", "id-1");
            Check(pending.NeedsConfirmation && !pending.Persistent, "rename");
            var renamed = service.Confirm(pending,"id-1");
            var other = service.Bind(second,direct,"改名","id-1");
            Check(renamed.Key == key && other.Key == key, "restart");
            service.Delete(renamed);
            Check(!service.IsCurrent(other) && !Directory.GetFiles(path,key+".imh",SearchOption.AllDirectories).Any(), "erase");
            Reject(() => service.ExportEncrypted(other), "stale export");
        }
    }

    static Observation Peer(string text) { return new Observation(Direction.Peer, text); }

    static void Timeline(string path)
    {
        var time = DateTimeOffset.UtcNow;
        var start = new Observation(Direction.Own,"已确认",time:time,precision:Precision.Minute);
        var yes = Peer("好");
        using (var service = new MemoryService(path,true,()=>time))
        {
            var one = service.Bind(first,direct,"窗口","timeline");
            var two = service.Bind(second,direct,"窗口","timeline");
            Check(service.Merge(one,Capture.Live,true,start,yes).NewIncoming.Length == 0,"first baseline");
            Check(service.Merge(two,Capture.Baseline,true,start,yes).Added == 0,"shared baseline");
            Guid lease = service.TakeOwnership(one);
            Check(service.Owns(one,lease),"owner");
            var next = service.Merge(one,Capture.Live,true,start,yes,yes);
            Check(next.Added == 1 && next.NewIncoming.Length == 1 && !service.Owns(one,lease),"duplicate append");
            Check(service.Merge(two,Capture.Live,true,yes,yes).NewIncoming.Length == 0,"double window");
            var takeover = service.TakeOwnership(two);
            Check(!service.Owns(one,next.Revision) && service.Owns(two,takeover),"takeover");
            var history = service.Merge(two,Capture.History,false,Peer("早先"),start,yes);
            Check(history.Added == 1 && !history.HasGap && history.NewIncoming.Length == 0,"page");
            Check(service.Merge(two,Capture.History,false,Peer("早先"),start,yes).Added == 0,"rescan");
            Check(service.Merge(two,Capture.Live,false,Peer("离底")).Added == 0,"scroll");
            Check(service.Merge(two,Capture.Resume,true,yes,yes,Peer("新")).NewIncoming.Length == 0,"resume");
            var view = service.ReadHistory(one);
            Check(view.Messages.Length == 5 && view.Messages[0].Text == "早先" && view.From == time,"coverage");
            Check(view.Messages.Count(row=>row.Text=="好") == 2,"keep two");
            var gap = service.Merge(one,Capture.Live,true,Peer("断开"));
            Check(gap.HasGap && gap.NewIncoming.Length == 0,"gap");
            Reject(()=>service.TakeOwnership(two),"pause");
            service.ConfirmCoverage(one);
            Check(service.Merge(one,Capture.Live,true,Peer("断开"),yes).NewIncoming.Length == 0,"rebaseline");
        }
        using (var service = new MemoryService(path,true,()=>time))
        {
            var one = service.Bind(first,direct,"窗口","timeline");
            Check(service.ReadHistory(one).Messages.Length == 7,"persisted");
            time = time.AddDays(30);
            Check(service.SweepExpired() == 1 && !service.ReadHistory(one).Messages.Any(),"expiry");
            var temp = service.Bind(first,direct,"窗口");
            service.Merge(temp,Capture.Baseline,true,yes);
            Check(service.Merge(temp,Capture.Live,true,yes,yes).NewIncoming.Length == 0,"no temp live");
            service.Close(temp);
            Check(!service.ReadHistory(service.Bind(first,direct,"窗口")).Messages.Any(),"close clears");
        }
    }

    static void Profile(string path)
    {
        var now = DateTimeOffset.UtcNow;
        using (var service = new MemoryService(path,true,()=>now))
        {
            var chat = service.Bind(first,direct,"合成","profile");
            var other = service.Bind(second,direct,"合成","profile-2");
            var rows = Enumerable.Range(1,30).Select(index=>Peer("合成消息"+index)).ToArray();
            service.Merge(chat,Capture.Baseline,true,rows);
            var snapshot = service.Context(chat);
            Check(snapshot.Recent.Length == 20 && snapshot.Turn.Length == 30 && snapshot.SummarySources.Length == 2,"budget");
            Guid source = snapshot.Turn[0].Id;
            Reject(()=>service.Remember(other,MemoryKind.Fact,"方式","文字",new[]{source}),"cross chat");
            Reject(()=>service.Remember(chat,MemoryKind.Inference,"方式","文字"),"requires evidence");
            var fact = service.Remember(chat,MemoryKind.Fact,"方式","文字",new[]{source});
            var guess = service.Remember(chat,MemoryKind.Inference,"方式","语音",new[]{snapshot.Turn[1].Id});
            Check(service.ReadProfile(chat).All(entry=>entry.Conflicting && entry.Quotes.Length == 1),"quotes");
            Check(!service.Context(chat,"方式").Relevant.Any(),"conflict withheld");
            service.SetEnabled(chat,guess,false);
            service.Correct(chat,fact,"本次文字");
            Check(service.Context(chat,"方式").Relevant.Single().Review == Review.Locked,"pin");
            Reject(()=>service.Remember(chat,MemoryKind.Fact,"方式","电话",new[]{source}),"locked");
            service.Forget(chat,guess);
            Guid revision = service.Context(chat).Revision;
            Guid corrected = service.CorrectSource(chat,source,"修正");
            Check(!service.IsCurrent(chat,revision) && !service.ReadProfile(chat).Any(),"invalidate");
            Reject(()=>service.Remember(chat,MemoryKind.Fact,"方式","文字",new[]{source}),"obsolete source");
            var issue = service.Remember(chat,MemoryKind.OpenIssue,"事项","待确认",new[]{corrected});
            Check(service.Context(chat).Issues.Length == 1,"open");
            service.Resolve(chat,issue);
            Check(!service.Context(chat).Issues.Any(),"resolved");
            service.Recall(chat,corrected);
            Check(!service.Context(chat).SummarySources.Any() && !service.ReadProfile(chat).Any(),"recall");
            Check(service.Merge(chat,Capture.History,false,rows).Added == 0 && service.ReadHistory(chat).Messages.Length == 29,"replay deleted");
            service.Remember(chat,MemoryKind.Fact,"来源","应删除",new[]{snapshot.Turn[1].Id,snapshot.Turn[2].Id});
            service.DeleteSource(chat,snapshot.Turn[2].Id);
            Check(!service.ReadProfile(chat).Any(),"delete evidence");
            service.Remember(chat,MemoryKind.Inference,"时段","上午",new[]{snapshot.Turn[3].Id});
            service.Remember(chat,MemoryKind.Note,"备注","独立保存");
            Check(service.ReadProfile(chat).First().Item.Expires == now.AddDays(30),"review date");
            var bytes = service.ExportEncrypted(chat);
            var exported = service.InspectExport(direct,chat.LocalId,bytes);
            Check(exported.Profile.Length == 2 && exported.History.Messages.Length == 28,"read export");
            bool denied = false;
            try { service.InspectExport(direct,other.LocalId,bytes); }
            catch (CryptographicException) { denied = true; }
            Check(denied,"export scope");
            now = now.AddDays(30);
            Check(service.InspectExport(direct,chat.LocalId,bytes).Profile.Length == 1,"expired export");
            Check(service.ReadProfile(chat).Single().Item.Kind == MemoryKind.Note,"note retained");
            var group = service.Bind(second,new ChatScope("demo","account-a",ChatKind.Group),"合成","profile");
            service.Merge(group,Capture.Baseline,true,new Observation(Direction.Peer,"询问","甲"),new Observation(Direction.Peer,"询问","乙"));
            var ids = service.ReadHistory(group).Messages.Select(row=>row.Id).ToArray();
            Reject(()=>service.Remember(group,MemoryKind.Fact,"来源","多人",ids),"group speakers");
            service.Remember(group,MemoryKind.Note,"询问","私人备注");
            service.Remember(group,MemoryKind.Fact,"询问","甲的情况",new[]{ids[0]});
            Check(!service.Context(group).Relevant.Any(),"private and group");
        }
    }

    static void NativeReplay(string path)
    {
        var old = new Observation(Direction.Peer,"改前",nativeId:"n1");
        var changed = new Observation(Direction.Peer,"改后",nativeId:"n1");
        var next = new Observation(Direction.Peer,"改后",nativeId:"n2");
        using (var service = new MemoryService(path,true))
        {
            var one = service.Bind(first,direct,"原生","native");
            var two = service.Bind(second,direct,"原生","native");
            service.Merge(one,Capture.Baseline,true,old);
            service.Merge(two,Capture.Resume,true,old);
            service.TakeOwnership(two);
            var id = service.ReadHistory(one).Messages.Single().Id;
            service.Remember(one,MemoryKind.Fact,"原生","改前",new[]{id});
            var edit = service.Merge(one,Capture.Live,true,changed,next);
            Check(edit.HasGap && !edit.NewIncoming.Any() && !service.Owns(two,edit.Revision),"pause both");
            Check(!service.ReadProfile(two).Any() && service.ReadHistory(two).Messages.All(row=>row.Text=="改后"),"native edit");
            service.ConfirmCoverage(one);
            Check(service.Merge(one,Capture.Resume,true,changed,next).Added == 0,"native replay");
            var corrected = service.ReadHistory(one).Messages.First().Id;
            service.DeleteSource(one,corrected);
            Check(service.Merge(one,Capture.History,false,changed,next).Added == 0,"tombstone");
            Check(service.ReadHistory(two).Messages.Single().NativeId == "n2","distinct ids");
        }
    }

#if IMHELPER_APP
    static void Restore(string path, bool dual)
    {
        using (var stop = new CancellationTokenSource())
        {
            var scope = new DesktopScope("a","id",false,false,stop.Token);
            var bridge = new MemoryBridge(path);
            var app = new DesktopModules(bridge);
            using (var record = new DesktopArchive(path,scope,"test","标题",true))
                record.Service.Consent(record.Chat,true,false);
            var merges = new System.Collections.Generic.List<MergeResult>();
            app.MemoryMerged += (turn,result)=>merges.Add(result);
            var sample = new Snapshot("id",new Bubble(false,"同文"));
            for (int position = 10; position <= 13; position++)
            {
                foreach (int window in dual ? new[]{11,22} : new[]{11})
                {
                    var turn = new DesktopTurn(scope,new IntPtr(window),position,sample,stop.Token,position <= 12);
                    turn.Identity = new VerifiedIdentity("test","a","id",false,null,window,position,position,
                        stop.Token,()=>true,position < 12 ? 0 : position);
                    app.Publish(turn);
                }
            }
            using (var record = new DesktopArchive(path,scope,"test","标题",false))
            {
                var rows = record.Service.ReadHistory(record.Chat).Messages;
                var tail = rows.Last();
                Check(merges.Count == (dual ? 6 : 4) && merges.Take(merges.Count-1).All(result=>!result.NewIncoming.Any()),"baseline silent");
                Check(tail.SourcePosition == 13 && merges.Last().Added == 1 && merges.Last().NewIncoming.Single() == tail.Id,
                    (dual ? "restoreSameText" : "restoreSingle") + " tail=" + tail.SourcePosition);
                Check(rows.Length == 2 && rows.First().SourcePosition == 0,"no inferred position for historical text");
            }
        }
    }

    static void CheckPositions(string path)
    {
        using (var stop = new CancellationTokenSource())
        {
            var scope = new DesktopScope("a","id",false,false,stop.Token);
            var bridge = new MemoryBridge(path);
            var app = new DesktopModules(bridge);
            using (var record = new DesktopArchive(path,scope,"test","标题",true))
                record.Service.Consent(record.Chat,true,false);
            int incoming = 0, added = 0;
            Action<DesktopTurn,MergeResult> track = (turn,result)=> { incoming += result.NewIncoming.Length; added += result.Added; };
            bridge.Merged += track;
            Func<int,int,bool,DesktopTurn> frame = (window,position,baseline)=>{
                var view = new Snapshot("标题",new Bubble(false,"相同正文"));
                var turn = new DesktopTurn(scope,new IntPtr(window),position,view,stop.Token,baseline);
                turn.Identity = new VerifiedIdentity("test","a","id",false,null,window,position+1,position+1,stop.Token,()=>true,position);
                return turn;
            };
            app.Publish(frame(11,70,true));
            app.Publish(frame(22,70,true));
            app.Publish(frame(22,71,false));
            app.Publish(frame(11,71,false));
            Check(added == 2 && incoming == 1,"distinct tail: added="+added+" incoming="+incoming);
            app.Publish(frame(11,72,false));
            Check(added == 3 && incoming == 2,"alternating windows");
            bridge.Manage(scope,"test","标题",false,record=>record.Service.Consent(record.Chat,false,false));
            app.Publish(frame(11,73,false));
            Check(added == 3 && incoming == 2,"revoked observation");
            bridge.Manage(scope,"test","标题",false,record=>record.Service.Consent(record.Chat,true,false));
            app.Publish(frame(11,74,false));
            Check(incoming == 2,"reauthorization rebaseline");
            bridge = new MemoryBridge(path);
            bridge.Merged += track;
            app = new DesktopModules(bridge);
            int saved = added;
            app.Publish(frame(11,74,true));
            Check(added == saved && incoming == 2,"restart same anchor");
            app.Publish(frame(11,75,false));
            Check(added == saved+1 && incoming == 2,"gap stays paused");
            bridge.Manage(scope,"test","标题",false,record=>record.Service.ConfirmCoverage(record.Chat));
            app.Publish(frame(11,76,true));
            app.Publish(frame(11,77,false));
            Check(incoming == 3,"fresh coverage");
            bridge.Observe(frame(11,0,false));
            Check(incoming == 3,"no live without source position");
            stop.Cancel();
            bridge.Observe(frame(11,78,false));
            Check(incoming == 3,"ended scope");
        }
    }

    static void CheckBridge(string path)
    {
        using (var stop = new CancellationTokenSource())
        {
            var scope = new DesktopScope("a","id",false,false,stop.Token);
            var bridge = new MemoryBridge(path);
            var app = new DesktopModules(bridge);
            using (var record = new DesktopArchive(path,scope,"test","标题",true))
                record.Service.Consent(record.Chat,true,false);
            var bubble = new Bubble(false,"同文");
            int incoming = 0, added = 0;
            app.MemoryMerged += (turn,result)=> { incoming += result.NewIncoming.Length; added += result.Added; };
            TitleRefusal? refusal = null;
            app.MemoryTitleRejected += (affected,reason) => refusal = reason;
            Action<int,string,Bubble[]> publish = (round,title,rows)=>{
                var turn = new DesktopTurn(scope,new IntPtr(11),round,new Snapshot(title,rows),stop.Token,round == 1);
                turn.Identity = new VerifiedIdentity("test","a","id",false,null,1,round,round,stop.Token,()=>true,100+rows.Length);
                app.Publish(turn);
            };
            publish(1,"标题",new[]{bubble});
            publish(2,"标题",new[]{bubble,bubble});
            int liveAdded = added - 1;
            publish(3,"id",new[]{bubble,bubble,bubble});
            Check(liveAdded == 1 && incoming == 2 && added == 3,
                "liveAdded="+liveAdded+" incoming="+incoming+" idTitleAdded="+(added-2));
            app.MemoryTitleProvider = null;
            publish(4,"id",new[]{bubble,bubble,bubble,bubble});
            Check(added == 3 && refusal == TitleRefusal.MissingProof,"missing title");
            app.MemoryTitleProvider = turn=>new VerifiedChatTitle(turn.Identity,"改名");
            publish(5,"id",new[]{bubble,bubble,bubble,bubble,bubble});
            Check(added == 3 && refusal == TitleRefusal.ArchiveConflict,"archive title");
            publish(6,"冲突",Enumerable.Repeat(bubble,6).ToArray());
            Check(added == 3 && refusal == TitleRefusal.ViewConflict,"visible title");
            var other = new DesktopScope("a","other",false,false,stop.Token);
            using (var record = new DesktopArchive(path,other,"test","标题",true))
                record.Service.Consent(record.Chat,true,false);
            var same = new DesktopTurn(other,new IntPtr(22),1,new Snapshot("other",bubble),stop.Token,true);
            same.Identity = new VerifiedIdentity("test","a","other",false,null,2,1,1,stop.Token,()=>true,101);
            app.MemoryTitleProvider = turn=>new VerifiedChatTitle(turn.Identity,"标题");
            app.Publish(same);
            using (var record = new DesktopArchive(path,other,"test","标题",false))
                Check(record.Service.ReadHistory(record.Chat).Messages.Length == 1,"same title separate archive");
            using (var record = new DesktopArchive(path,scope,"test","标题",false))
                Check(record.Service.ReadHistory(record.Chat).Messages.Length == 3,"original unchanged");
            app.MemoryTitleProvider = turn=>new VerifiedChatTitle(same.Identity,"标题");
            publish(7,"标题",Enumerable.Repeat(bubble,7).ToArray());
            Check(refusal == TitleRefusal.MissingProof && added == 4,"same title stale proof");
        }
    }

    sealed class DeferredReply : IDesktopReplies
    {
        internal readonly TaskCompletionSource<Suggestions> Pending = new TaskCompletionSource<Suggestions>();
        internal DesktopTurn Started;
        public Task<Suggestions> GenerateAsync(DesktopTurn turn, string tone, IWin32Window owner)
        {
            Started = turn;
            return Pending.Task;
        }
    }

    static void RevokeDuringReply(string path)
    {
        WindowsFormsSynchronizationContext.AutoInstall = false;
        var bridge = new MemoryBridge(path);
        var reply = new DeferredReply();
        var app = new DesktopModules(bridge) { Replies = reply };
        using (var stop = new CancellationTokenSource())
        using (var pane = new ReplyPane(app))
        {
            var scope = new DesktopScope("a","c",false,false,stop.Token);
            var identity = new VerifiedIdentity("test","a","c",false,null,1,1,1,stop.Token,()=>true,1);
            var sample = new Snapshot("合成",new Bubble(false,"方式"));
            using (var record = new DesktopArchive(path,scope,"test","合成",true))
                record.Service.Consent(record.Chat,true,true);
            pane.Bind(scope,new ObservedChat(sample,IntPtr.Zero,1,true,identity),()=>true,false);
            var current = pane.Current;
            int notices = 0;
            app.ContextInvalidated += affected => {
                Check(affected == scope,"affected scope");
                using (var reopened = new MemoryService(path,true)) Check(reopened != null,"lock released");
                notices++;
                pane.Reset(false);
            };
            pane.Generate.PerformClick();
            Check(reply.Started == current && !current.Stop.IsCancellationRequested,"pending reply");
            bridge.Manage(scope,"test","合成",false,record=>record.Service.ExportEncrypted(record.Chat));
            Check(notices == 0 && pane.Current == current,"export does not invalidate");
            bridge.Manage(scope,"test","合成",false,record=>record.Service.Consent(record.Chat,false,false));
            Check(notices == 1 && current.Stop.IsCancellationRequested && pane.Current == null,"cancelled before return");
            reply.Pending.SetResult(new Suggestions("过期回复","旧备选","旧依据","旧风险"));
            Check(pane.Body.Text == "" && pane.Basis.Text == "" && !pane.Copy.Enabled && !pane.Alternate.Enabled,"late reply suppressed");
            Guid source = Guid.Empty, item = Guid.Empty;
            bridge.Manage(scope,"test","合成",false,record=>{
                source = record.Service.ReadHistory(record.Chat).Messages.Single().Id;
                item = record.Service.Remember(record.Chat,MemoryKind.Fact,"方式","文字",new[]{source});
                record.Service.SetReview(record.Chat,item,Review.Confirmed);
            });
            Check(notices == 2,"one notice per edit");
            bridge.Manage(scope,"test","合成",false,record=>record.Service.Correct(record.Chat,item,"邮件"));
            bridge.Manage(scope,"test","合成",false,record=>record.Service.DeleteSource(record.Chat,source));
            bridge.Manage(scope,"test","合成",false,record=>record.Service.RenameDesktop(record.Chat,"改名"));
            bridge.Manage(scope,"test","改名",false,record=>record.Service.Delete(record.Chat));
            Check(notices == 6,"correction source rename deletion");
        }
    }

    static void Desktop(string path)
    {
        using (var stop = new CancellationTokenSource())
        {
            var scope = new DesktopScope("a","c",false,false,stop.Token);
            var bridge = new MemoryBridge(path);
            var app = new DesktopModules(bridge);
            Check(app.Pages.ContainsKey("记忆与画像") && app.ContextSources.Count == 1,"registered");
            var view = new Snapshot("合成",new Bubble(false,"方式"),new Bubble(false,"方式"));
            var turn = new DesktopTurn(scope,IntPtr.Zero,1,view,stop.Token,true);
            app.Publish(turn);
            turn.Identity = new VerifiedIdentity("test","a","c",false,null,1,1,1,stop.Token,()=>true);
            app.Publish(turn);
            Check(!Directory.Exists(path),"no implicit enrollment");
            using (var record = new DesktopArchive(path,scope,"test","合成",true))
                record.Service.Consent(record.Chat,true,false);
            app.Publish(turn);
            app.Publish(turn);
            using (var record = new DesktopArchive(path,scope,"test","合成",false))
            {
                var rows = record.Service.ReadHistory(record.Chat).Messages;
                Check(rows.Length == 2,"dual replay");
                var item = record.Service.Remember(record.Chat,MemoryKind.Fact,"方式","文字",new[]{rows[0].Id});
                record.Service.SetReview(record.Chat,item,Review.Confirmed);
                record.Service.Remember(record.Chat,MemoryKind.Note,"方式","保密");
            }
            var context = new ReplyContext();
            app.Enrich(turn,context);
            Check(context.Profile == null,"no profile permission");
            using (var record = new DesktopArchive(path,scope,"test","合成",false))
                record.Service.Consent(record.Chat,false,true);
            app.Enrich(turn,context);
            Check(context.Profile.Contains("文字") && !context.Profile.Contains("保密"),"approved only");
            using (var record = new DesktopArchive(path,scope,"test","合成",false))
                record.Service.Consent(record.Chat,false,false);
            var afterRevoke = new ReplyContext();
            app.Enrich(turn,afterRevoke);
            Check(afterRevoke.Profile == null,"revoked before next preview");
            var late = new DesktopTurn(scope,IntPtr.Zero,1,new Snapshot("合成",view.Rows[0],view.Rows[1],new Bubble(false,"后续")),stop.Token,false);
            late.Identity = turn.Identity;
            app.Publish(late);
            using (var record = new DesktopArchive(path,scope,"test","合成",false))
            {
                Check(record.Service.ReadHistory(record.Chat).Messages.Length == 2,"revoked before next observation");
                record.Service.Consent(record.Chat,false,true);
            }
            app.Enrich(turn,afterRevoke);
            Check(afterRevoke.Profile == context.Profile,"explicit renewal");
            var renamed = new DesktopTurn(scope,IntPtr.Zero,2,new Snapshot("改名",view.Rows),stop.Token,true);
            renamed.Identity = turn.Identity;
            context.Profile = null;
            app.Enrich(renamed,context);
            Check(context.Profile == null,"rename blocks");
            turn.Identity = null;
            bridge.Supply(turn,context);
            Check(context.Profile == null,"no unverified context");
            turn.Identity = renamed.Identity;
            using (var record = new DesktopArchive(path,scope,"test","合成",false))
                record.Service.RenameDesktop(record.Chat,"改名");
            app.Enrich(renamed,context);
            Check(context.Profile == null,"rename clears permission");
            using (var record = new DesktopArchive(path,scope,"test","改名",false))
            {
                Check(record.Service.ReadHistory(record.Chat).Messages.Length == 2,"rename keeps archive");
                record.Service.Delete(record.Chat);
            }
            app.Publish(turn);
            app.Enrich(turn,context);
            Check(context.Profile == null && !Directory.GetFiles(path,"*.imh",SearchOption.AllDirectories).Any(),"delete persists");
            var group = new DesktopScope("a","c",true,false,stop.Token);
            using (var record = new DesktopArchive(path,group,"test","群",true))
                record.Service.Consent(record.Chat,true,true);
            var sample = new Bubble(false,"同文");
            var firstTurn = new DesktopTurn(group,IntPtr.Zero,1,new Snapshot("群",sample),stop.Token,true);
            firstTurn.Identity = new VerifiedIdentity("test","a","c",true,"甲",1,1,1,stop.Token,()=>true,10);
            app.Publish(firstTurn);
            var secondTurn = new DesktopTurn(group,IntPtr.Zero,1,new Snapshot("群",sample,sample),stop.Token,false);
            secondTurn.Identity = new VerifiedIdentity("test","a","c",true,"乙",1,2,2,stop.Token,()=>true,11);
            app.Publish(secondTurn);
            app.Publish(secondTurn);
            using (var record = new DesktopArchive(path,group,"test","群",false))
            {
                var stored = record.Service.ReadHistory(record.Chat);
                Check(!stored.HasGap && stored.Messages.Select(row=>row.Speaker).SequenceEqual(new[]{"甲","乙"}),"group overlap");
                var fact = record.Service.Remember(record.Chat,MemoryKind.Fact,"同文","不串人",new[]{stored.Messages[0].Id});
                record.Service.SetReview(record.Chat,fact,Review.Confirmed);
            }
            app.Enrich(secondTurn,context);
            Check(context.Profile == null,"no group leak");
            stop.Cancel();
            context.Profile = null;
            bridge.Supply(turn,context);
            Check(context.Profile == null,"stopped");
        }
    }
#endif
#if MEMORY_PRIVACY
    static void Drain(string path)
    {
        var bridge = new MemoryBridge(path);
        var app = new DesktopModules(bridge);
        var registry = new PrivacyRegistry();
        app.BindPrivacy(registry);
        foreach (PrivacyModule module in Enum.GetValues(typeof(PrivacyModule)))
            if (module != PrivacyModule.Memory) app.RegisterPrivacyDrain(module,target=>true);
        var exact = PrivacyTarget.ForSession("test","a","id");
        using (var stop = new CancellationTokenSource())
        using (var privacy = new CancellationTokenSource())
        {
            var scope = new DesktopScope("a","id",false,false,stop.Token);
            scope.Protect(plugin=>plugin == "test" ? privacy.Token : new CancellationToken(true));
            Guid revision;
            using (var record = new DesktopArchive(path,scope,"test","标题",true))
            {
                record.Service.Consent(record.Chat,true,true);
                revision = record.Service.ReadHistory(record.Chat).Revision;
            }
            Check(!bridge.RequestCleanup(scope,"test",revision,()=>true),"no host no cleanup");
            Func<bool> verify = null;
            scope.RequestPrivacyCleanup = (plugin,proof)=>{Check(plugin == "test" && proof(),"confirmed owner"); verify = proof;};
            bool selected = true;
            Check(bridge.RequestCleanup(scope,"test",revision,()=>selected),"request host");
            selected = false;
            Check(!verify(),"selection changed");
            selected = true;
            using (var record = new DesktopArchive(path,scope,"test","标题",false))
            {
                Check(!verify(),"busy during confirmation");
                record.Service.Remember(record.Chat,MemoryKind.Note,"备注","独立");
            }
            Check(!verify(),"changed revision during confirmation");
            Check(app.DrainPrivacy(PrivacyTarget.ForGroup("test","a","id")),"other group");
            bridge.Manage(scope,"test","标题",false,record=>{
                Check(record.Service.Allowed(record.Chat,true),"other scope not revoked");
                Check(!app.DrainPrivacy(exact),"busy not drained");
                try { record.Service.ExportEncrypted(record.Chat); throw new Exception("late export"); }
                catch (OperationCanceledException) { Check(true,"late export blocked"); }
            });
            Check(app.DrainPrivacy(exact) && app.DrainPrivacy(exact),"drain retry");
            using (var record = new DesktopArchive(path,scope,"test","标题",false))
            {
                Check(!record.Service.Allowed(record.Chat,false) && !record.Service.Allowed(record.Chat,true),"disk consent revoked");
                privacy.Cancel();
                try { record.Service.ReadHistory(record.Chat); throw new Exception("late read"); }
                catch (OperationCanceledException) { Check(true,"token revoked"); }
            }
            Check(!verify(),"cannot renew after revoke");
        }
    }

    static void Cleanup(string path)
    {
        var bridge = new MemoryBridge(path);
        var app = new DesktopModules(bridge);
        var registry = new PrivacyRegistry();
        app.BindPrivacy(registry);
        var pair = registry.Find(PrivacyModule.Memory);
        Check(pair != null && !Directory.Exists(path),"lazy registration");
        var target = PrivacyTarget.ForSession("test","a","id");
        var group = PrivacyTarget.ForGroup("test","a","id");
        Check(pair.Cleaner.Supports(target) && pair.Cleaner.Supports(group) &&
            !pair.Cleaner.Supports(PrivacyTarget.ForAccount("test","a")) &&
            !pair.Cleaner.Supports(PrivacyTarget.ForDrill("test","a","id")),"exact scopes");
        var empty = pair.Inventory.Read(target);
        Check(empty != null && empty.Revision != Guid.Empty && empty.Artifacts.Count == 0,"empty proof");
        using (var stop = new CancellationTokenSource())
        {
            var scope = new DesktopScope("a","id",false,false,stop.Token);
            var other = new DesktopScope("a","id",true,false,stop.Token);
            using (var record = new DesktopArchive(path,other,"test","同名",true))
                record.Service.Merge(record.Chat,Capture.Baseline,true,Peer("群聊"));
            using (var record = new DesktopArchive(path,scope,"test","同名",true))
            {
                record.Service.Consent(record.Chat,true,true);
                record.Service.Merge(record.Chat,Capture.Baseline,true,Peer("证据"));
                var source = record.Service.ReadHistory(record.Chat).Messages.Single().Id;
                record.Service.Remember(record.Chat,MemoryKind.Fact,"主题","内容",new[]{source});
                record.Service.Remember(record.Chat,MemoryKind.Note,"备注","独立");
            }
            var before = pair.Inventory.Read(target);
            Check(before.Artifacts.Count == 2 && before.Artifacts.All(item=>item.Owner.SameAs(target)),"owned artifacts");
            Check(pair.Inventory.Read(PrivacyTarget.ForSession("other","a","id")).Artifacts.Count == 0 &&
                pair.Inventory.Read(PrivacyTarget.ForSession("test","b","id")).Artifacts.Count == 0 &&
                pair.Inventory.Read(PrivacyTarget.ForSession("test","a","other")).Artifacts.Count == 0,"scope isolation");
            var ticket = Guid.NewGuid();
            Func<CleanupInventory,CleanupExecutionContext> context = snapshot=>new CleanupExecutionContext(snapshot,ticket,DateTimeOffset.UtcNow,stop.Token);
            byte[] exported;
            using (var record = new DesktopArchive(path,scope,"test","同名",false))
            {
                record.Service.Remember(record.Chat,MemoryKind.Note,"第二项","独立");
                exported = record.Service.ExportEncrypted(record.Chat);
            }
            Reject(()=>pair.Cleaner.Clean(context(before)),"stale revision");
            var current = pair.Inventory.Read(target);
            Check(current.Artifacts.Select(item=>item.Id).SequenceEqual(before.Artifacts.Select(item=>item.Id)),"stable IDs");
            Reject(()=>pair.Cleaner.Clean(context(new CleanupInventory(target,PrivacyModule.Memory,current.Revision,
                current.Artifacts.Take(1),current.Cloud))),"partial list");
            Reject(()=>pair.Cleaner.Clean(context(new CleanupInventory(target,PrivacyModule.Memory,current.Revision,
                current.Artifacts.Select(item=>new OwnedArtifact(group,item.Kind,item.Id)),current.Cloud))),"wrong owner");
            pair.Cleaner.Clean(context(current));
            var after = pair.Inventory.Read(target);
            Check(after.Artifacts.Count == 0 && after.Revision != current.Revision,"reread after clean");
            pair.Cleaner.Clean(context(after));
            using (var record = new DesktopArchive(path,scope,"test",null,false))
            {
                Check(record.Service.ReadHistory(record.Chat).Messages.Length == 0 && record.Service.ReadProfile(record.Chat).Length == 2 &&
                    record.Service.ReadProfile(record.Chat).All(entry=>entry.Item.Kind == MemoryKind.Note),"notes only");
                Check(!record.Service.Allowed(record.Chat,false) && !record.Service.Allowed(record.Chat,true),"no permissions");
                Check(record.Service.InspectExport(record.Chat.Scope,"id",exported).History.Messages.Length == 1,"export unaffected");
            }
            var groupSnapshot = pair.Inventory.Read(group);
            Check(groupSnapshot.Artifacts.Count == 1,"other group retained");
            pair.Cleaner.Clean(context(groupSnapshot));
            Check(pair.Inventory.Read(group).Artifacts.Count == 0,"group cleaned");
        }
    }
#endif
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            byte[] sample = Encoding.UTF8.GetBytes("合成样本");
            byte[] encrypted = ProtectedData.Protect(sample, null, DataProtectionScope.CurrentUser);
            Check(ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser).SequenceEqual(sample), "DPAPI");
            Identity(args[0]);
            Timeline(args[0]);
            Profile(args[0]);
            NativeReplay(args[0]);
#if IMHELPER_APP
            CheckBridge(Path.Combine(args[0],"flow"));
            Restore(Path.Combine(args[0],"single"),false);
            Restore(Path.Combine(args[0],"dual"),true);
            BackfillChecks.Run(Path.Combine(args[0],"pages"),Check);
            CheckPositions(Path.Combine(args[0],"anchors"));
            Desktop(Path.Combine(args[0],"desktop"));
            RevokeDuringReply(Path.Combine(args[0],"revoke"));
#if MEMORY_PRIVACY
            Cleanup(Path.Combine(args[0],"privacy"));
            Drain(Path.Combine(args[0],"drain"));
#endif
#endif
            Console.WriteLine(count);
            return 0;
        }
        catch (Exception failure)
        {
            Console.WriteLine(failure.GetType().Name + ": " + failure.Message + "\n" + failure.StackTrace);
            return 1;
        }
    }
}
'@
try {
    $name = if ($Privacy) { 'MemoryPrivacyChecks' } elseif ($Desktop) { 'MemoryDesktopChecks' } else { 'MemoryChecks' }
    $entry = Join-Path $bin "$name.cs"
    $exe = Join-Path $bin "$name.exe"
    Set-Content -LiteralPath $entry -Value $checks -Encoding UTF8
    $source = Join-Path $root 'observer/Memory'
    $files = @($entry)
    if ($Privacy) {
        $files += '/define:MEMORY_PRIVACY'
        $files += Join-Path $root 'observer/App/Privacy/Revocation.cs'
        foreach ($file in 'DesktopRegistration','IPrivacyCleaner','PrivacyRegistry','PrivacyTarget','Bindings/Memory') {
            $files += Join-Path $root "observer/Privacy/$file.cs"
        }
    }
    if ($Desktop) {
        $files += '/define:IMHELPER_APP'
        $files += '/define:MEMORY_CHECKS'
        foreach ($file in 'App/Ports.cs','App/ConsoleWindow.cs','App/DesktopGate.cs','Timeline.cs',
            'App/ReplyPane.cs',
            'Replies/ReplyContext.cs','Replies/ReplyPreview.cs','Replies/ReplyStore.cs','Replies/ReplyResult.cs',
            'Replies/CloudReplyService.cs') {
            $files += Join-Path $root "observer/$file"
        }
    }
    $files += @(Get-ChildItem -LiteralPath $source -Filter '*.cs' -File -Recurse | ForEach-Object FullName)
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $compiler /nologo /codepage:65001 /langversion:5 /platform:x64 /warnaserror "/out:$exe" @files
    if ($LASTEXITCODE) { throw 'Memory build failed' }
    $data = Join-Path $bin ([Guid]::NewGuid().ToString('N').Substring(0,16))
    $result = & $exe $data
    if ($LASTEXITCODE) { throw ($result -join "`n") }
    Write-Count 'pass' ([int]$result)
} catch {
    Write-Count 'fail' 0
    throw
}
