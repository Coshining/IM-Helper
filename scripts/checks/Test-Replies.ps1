#requires -Version 5.1
[CmdletBinding()]
param([switch]$Desktop, [switch]$ReplyCases)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$run = [Guid]::NewGuid().ToString('N')
$bin = Join-Path $root ".codex/replies/$run"
$logs = Join-Path $root 'logs'
foreach ($dir in @($logs, $bin)) { [void][IO.Directory]::CreateDirectory($dir) }
$clock = [Diagnostics.Stopwatch]::StartNew()
function Write-Check([string]$State) {
    $entry = '{0:o} replies-v1 {1} {2} ms={3}' -f [DateTimeOffset]::Now, $run, $State, $clock.ElapsedMilliseconds
    Add-Content -LiteralPath (Join-Path $logs 'replies-check.log') -Value $entry -Encoding UTF8
    Write-Output $entry
}
Write-Check 'start'
$checks = @'
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.Replies;
#if IMHELPER_APP
using IMHelper.App;
using System.Windows.Forms;
#endif

static class Checks
{
    const string Key = "synthetic-test-only-token";
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static int count;
    static void Check(bool valid, string code)
    {
        if (!valid) throw new Exception(code);
        count++;
    }

    static ReplySettings Settings()
    {
        return new ReplySettings {
            Provider = "test-provider", Region = "test-region", Retention = "test-only",
            Endpoint = "https://provider.invalid/compatible-mode/v1/", Model = "test-model",
            InputYuanPerMillion = 10, OutputYuanPerMillion = 20, DailyLimitYuan = 1, MonthlyLimitYuan = 5
        };
    }

    static void Storage()
    {
        var store = new ReplyStore(Root, "account-A");
        store.Configure(Settings(), Key);
        var restored = new ReplyStore(Root, "account-A").Settings;
        Check(restored.Endpoint == "https://provider.invalid/compatible-mode/v1/chat/completions", "endpoint");
        Check(restored.Model == "test-model" && new ReplyStore(Root, "account-B").Settings == null, "scope");
        foreach (string path in Directory.GetFiles(Root, "*.dat")) {
            string data = Encoding.UTF8.GetString(File.ReadAllBytes(path));
            Check(!data.Contains(Key) && !data.Contains(restored.Provider) && !path.Contains("account-A"), "plaintext");
        }
        var bad = Settings();
        bad.Endpoint = "http://provider.invalid";
        try { store.Configure(bad, Key); Check(false, "insecure"); } catch (ArgumentException) { }
        string file = Directory.GetFiles(Root, "*.dat").Single();
        File.WriteAllBytes(file, new byte[8]);
        Check(new CloudReplyService(store).Preview(Context()).Status == ReplyStatus.StorageError, "corrupt");
    }

    static ReplyContext Context()
    {
        return new ReplyContext {
            Messages = new[] { new ReplyMessage(false, "first"), new ReplyMessage(true, "second DemoName 13800000000") },
            PrivateTerms = new[] { "DemoName" }, Profile = "profile", Skill = "sales", Style = "short",
            Evidence = new[] { new ReplyEvidence("doc", "v3", "p2", "open weekends") }
        };
    }

    static void Preview()
    {
        var store = new ReplyStore(Root, "preview");
        store.Configure(Settings(), Key);
        var service = new CloudReplyService(store);
        var context = Context();
        var plan = service.Preview(context);
        Check(plan.Status == ReplyStatus.Ready && plan.Data.HasFlag(ReplyData.Profile | ReplyData.Evidence), "preview");
        Check(plan.Payload.Contains("sales") && plan.Payload.Contains("short") && plan.Payload.Contains("open weekends") &&
            !plan.Payload.Contains("DemoName") && !plan.Payload.Contains("13800000000"), "redact");
        Check(plan.Payload.IndexOf("first") < plan.Payload.IndexOf("second") && plan.EstimatedYuan > 0, "order");
        context.Profile = "验证码 4321";
        Check(service.Preview(context).Status == ReplyStatus.Sensitive, "secret");
        var low = Settings(); low.MonthlyLimitYuan = 0;
        store.Configure(low, Key);
        Check(service.Preview(Context()).Status == ReplyStatus.BudgetExceeded, "budget");
    }

    const string Answer = @"{""candidates"":[{""body"":""Hello"",""tone"":""short""},{""body"":""Hi!"",""tone"":""casual""}],
        ""recommended"":2,""judgment"":""ask"",""basis"":""source"",""citations"":[1],""risk"":""pricing"",""decision"":""human"",""next"":""verify""}";
    static byte[] Response(string answer, bool usage = true)
    {
        string content = System.Web.HttpUtility.JavaScriptStringEncode(answer, true);
        return Encoding.UTF8.GetBytes("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":" + content + "}}]" +
            (usage ? ",\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":50}" : "") + "}");
    }

    static void Parsing()
    {
        var demo = DemoReplyService.Sample();
        Check(demo.Status == ReplyStatus.Demo && demo.Candidates.Count == 2 && !demo.ChargeYuan.HasValue, "demo");
        var result = ReplyParser.Parse(Response(Answer), Context().Evidence, Settings(), Key);
        Check(result.Status == ReplyStatus.Success && result.Candidates[1].Body == "Hi!" && result.RecommendedIndex == 1, "body");
        Check(result.Decision == ReplyDecision.Human && result.Basis == "source" && result.Risk == "pricing" &&
            result.Citations.Single().Location == "p2" && result.ChargeYuan == 0.002m, "metadata");
        foreach (var broken in new[] { "plain", Answer.Replace("[1]", "[2]"), Answer.Replace("Hi!", "Hello"),
            Answer.Replace("Hello", "风险：私密"), Answer.Replace("human", "approve"), Answer.Replace("Hi!", Key),
            Answer.Replace("\"Hello\"", "42"), Answer.Replace("\"Hi!\"", "\"Hi!\",\"body\":\"extra\""), Answer + " trailing" }) {
            var rejected = ReplyParser.Parse(Response(broken), Context().Evidence, Settings(), Key);
            Check(rejected.Status == ReplyStatus.InvalidResponse && rejected.Candidates.Count == 0 && rejected.ChargeYuan.HasValue, "invalid");
        }
    }

    static int calls;
    static string sent;
    static Func<CancellationToken, Task<byte[]>> respond;
    static Task<byte[]> Mock(HttpWebRequest request, byte[] body, CancellationToken token)
    {
        Interlocked.Increment(ref calls);
        if (request.RequestUri.AbsoluteUri != "https://provider.invalid/compatible-mode/v1/chat/completions" ||
            request.Method != "POST" || request.AllowAutoRedirect || request.Headers["Authorization"] != "Bearer " + Key)
            throw new InvalidOperationException();
        sent = Encoding.UTF8.GetString(body);
        return respond(token);
    }

    static async Task Cloud()
    {
        var store = new ReplyStore(Root, "cloud");
        var service = new CloudReplyService(store, Mock);
        Check(service.Preview(Context()).Status == ReplyStatus.NotConfigured, "missing-config");
        store.Configure(Settings(), Key);
        var context = Context();
        var plan = service.Preview(context);
        var data = plan.Data;
        var none = CancellationToken.None;
        Func<bool> current = () => true;
        respond = token => Task.FromResult(Response(Answer));
        Check((await service.GenerateAsync(plan, ReplyData.Messages, current, none)).Status == ReplyStatus.Denied, "permission");
        Check((await service.GenerateAsync(plan, data, () => false, none)).Status == ReplyStatus.Stale, "stale");
        Check((await service.GenerateAsync(plan, data, current, new CancellationToken(true))).Status == ReplyStatus.Cancelled, "cancel");
        store.Configure(Settings(), Key);
        Check((await service.GenerateAsync(plan, data, current, none)).Status == ReplyStatus.Stale && calls == 0, "reconfigure");
        plan = service.Preview(context);
        context.Messages[1] = new ReplyMessage(true, "changed");
        var result = await service.GenerateAsync(plan, data, current, none);
        Check(result.Status == ReplyStatus.Success && sent == plan.Payload && !sent.Contains(Key) && !sent.Contains("changed"), "send");
        Check((await service.GenerateAsync(plan, data, current, none)).Status == ReplyStatus.Stale && calls == 1, "reuse");
        var usage = service.Preview(context).Usage;
        Check(usage.DailyYuan == 0.002m && usage.MonthlyOutputTokens == 50 && usage.MonthlyReservedYuan == 0, "settle");
        bool valid = true;
        respond = token => { valid = false; return Task.FromResult(Response(Answer)); };
        result = await service.GenerateAsync(service.Preview(context), data, () => valid, none);
        Check(result.Status == ReplyStatus.Stale && result.Candidates.Count == 0 && result.ChargeYuan.HasValue, "late");
        respond = token => { throw new WebException(Key); };
        result = await service.GenerateAsync(service.Preview(context), data, current, none);
        Check(result.Status == ReplyStatus.NetworkError && result.ReservedYuan > 0 && calls == 3, "offline");
        respond = token => Task.FromResult(Response(Answer, false));
        result = await service.GenerateAsync(service.Preview(context), data, current, none);
        Check(result.Status == ReplyStatus.Success && !result.ChargeYuan.HasValue && result.ReservedYuan > 0, "unknown-charge");

        var timeout = Settings(); timeout.TimeoutMilliseconds = 150;
        store.Configure(timeout, Key);
        respond = async token => { await Task.Delay(1500, token); return Response(Answer); };
        result = await service.GenerateAsync(service.Preview(context), data, current, none);
        Check(result.Status == ReplyStatus.Timeout && result.Candidates.Count == 0, "timeout");

        store = new ReplyStore(Root, "race");
        store.Configure(Settings(), Key);
        service = new CloudReplyService(store, Mock);
        var limit = Settings(); limit.DailyLimitYuan = service.Preview(context).EstimatedYuan;
        store.Configure(limit, Key);
        var first = service.Preview(context);
        var other = new CloudReplyService(new ReplyStore(Root, "race"), Mock);
        var second = other.Preview(context);
        var started = new TaskCompletionSource<bool>();
        respond = async token => { started.SetResult(true); await Task.Delay(5000, token); return Response(Answer); };
        using (var cancel = new CancellationTokenSource()) {
            var pending = service.GenerateAsync(first, data, current, cancel.Token);
            Check(await Task.WhenAny(started.Task, Task.Delay(2000)) == started.Task, "started");
            result = await other.GenerateAsync(second, data, current, none);
            Check(result.Status == ReplyStatus.BudgetExceeded && calls == 6, "race");
            cancel.Cancel();
            result = await pending;
            Check(result.Status == ReplyStatus.Cancelled && other.Preview(context).Status == ReplyStatus.BudgetExceeded, "pending");
        }
        store = new ReplyStore(Root, "late-response");
        store.Configure(timeout, Key);
        service = new CloudReplyService(store, Mock);
        var late = new TaskCompletionSource<byte[]>();
        respond = token => late.Task;
        var slow = service.GenerateAsync(service.Preview(context), data, current, none);
        bool onTime = await Task.WhenAny(slow, Task.Delay(1200)) == slow;
        late.SetResult(Response(Answer));
        result = await slow;
        Check(onTime && result.Status == ReplyStatus.Timeout && result.Candidates.Count == 0 && result.ReservedYuan > 0, "deadline");
        respond = token => Task.FromResult(new byte[65537]);
        Check((await service.GenerateAsync(service.Preview(context), data, current, none)).Status == ReplyStatus.InvalidResponse, "oversize");
        string log = File.ReadAllText(Path.Combine("logs", "replies.log"));
        Check(!log.Contains(Key) && !log.Contains("DemoName") && !log.Contains("open weekends") && !log.Contains("pricing"), "log");
    }

#if IMHELPER_APP
    static Suggestions Wait(Task<Suggestions> pending)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!pending.IsCompleted && clock.ElapsedMilliseconds < 3000) {
            Application.DoEvents(); Thread.Sleep(5);
        }
        Check(pending.IsCompleted, "ui-timeout");
        return pending.GetAwaiter().GetResult();
    }

    static void Sidebar(ReplyStore store)
    {
        var modules = new DesktopModules();
        Check(modules.Replies != null && modules.Pages.ContainsKey("模型与费用"), "registration");
        using (var scopeStop = new CancellationTokenSource())
        using (var revoke = new CancellationTokenSource())
        using (var stop = new CancellationTokenSource())
        using (var owner = new Form()) {
            var scope = new DesktopScope("account-demo", "contact-demo", false, false, scopeStop.Token);
            var view = new Snapshot("demo-title", new Bubble(true, "first"), new Bubble(false, "second contact-demo"));
            var turn = new DesktopTurn(scope, IntPtr.Zero, 1, view, stop.Token, false);
            int enriched = 0, approvals = 0, before = calls;
            int ui = Thread.CurrentThread.ManagedThreadId;
            bool allow = false;
            modules.ContextSources.Add((round, context) => {
                enriched++;
                context.Profile = "profile"; context.Evidence = Context().Evidence;
                context.Skill = "skill"; context.Style = "style";
            });
            var adapter = new DesktopReplies(modules.Enrich, account => new CloudReplyService(store, Mock),
                (window, preview, token) => { approvals++; return Task.FromResult(allow); });
            var blocked = Wait(adapter.GenerateAsync(turn, "tone", owner));
            Check(blocked.First == "" && blocked.Risk.Length > 0 && enriched == 0 && approvals == 0, "identity");
            turn.Identity = new VerifiedIdentity("plugin", scope.Account, scope.Contact, false, "", 1, 1, 1, revoke.Token,
                () => Thread.CurrentThread.ManagedThreadId == ui);
            blocked = Wait(adapter.GenerateAsync(turn, "tone", owner));
            Check(blocked.First == "" && approvals == 1 && calls == before, "denied");
            allow = true;
            respond = token => Task.FromResult(Response(Answer));
            var shown = Wait(adapter.GenerateAsync(turn, "tone", owner));
            Check(shown.First == "Hi!" && shown.Second == "Hello" && shown.Risk.Contains("本人") &&
                shown.Basis.Contains("doc") && enriched == 2 && approvals == 2, "recommend");
            Check(!sent.Contains(scope.Contact) && new[] {"profile", "skill", "style", "tone", "open weekends"}.All(sent.Contains), "enriched");
            respond = token => { revoke.Cancel(); return Task.FromResult(Response(Answer)); };
            Check(Wait(adapter.GenerateAsync(turn, "tone", owner)).First == "", "revoked");
            var demo = new DesktopScope("demo", "demo", false, true, scopeStop.Token);
            var synthetic = new DesktopTurn(demo, IntPtr.Zero, 1, view, stop.Token, false);
            Wait(adapter.GenerateAsync(synthetic, "tone", owner));
            Check(calls == before + 2 && approvals == 3 && enriched == 3, "synthetic");
        }
    }

    static void Desktop()
    {
        var store = new ReplyStore(Root, "desktop");
        store.Configure(Settings(), Key);
        Sidebar(store);
        var plan = new CloudReplyService(store, Mock).Preview(Context());
        using (var scopeStop = new CancellationTokenSource()) {
            var scope = new DesktopScope("account-demo", "contact-demo", false, false, scopeStop.Token);
            using (var page = new ReplySettingsPage(scope, store)) {
                Check(page.LoadSaved() && page.ApiKey.Text == "" && page.ApiKey.UseSystemPasswordChar, "mask");
                page.ApiKey.Text = Key;
                Check(page.SaveSettings() && page.ApiKey.Text == "" && store.Settings.Model == "test-model", "save");
                scopeStop.Cancel();
                Check(!page.SaveSettings() && !page.LoadSaved(), "pause");
            }
        }
        using (var dialog = new ReplyConsent(plan, CancellationToken.None)) {
            Check(!dialog.Submit.Enabled && dialog.AcceptButton == null, "explicit");
            dialog.Allow.Checked = true;
            Check(dialog.Submit.Enabled && dialog.Request.Text == plan.Payload, "preview");
        }
        using (var stopped = new CancellationTokenSource()) {
            stopped.Cancel();
            using (var dialog = new ReplyConsent(plan, stopped.Token)) {
                dialog.Allow.Checked = true;
                Check(!dialog.Submit.Enabled, "stopped");
            }
        }
    }
#endif
    [STAThread]
    public static int Main()
    {
        try {
            Storage();
            Preview();
            Parsing();
            Cloud().GetAwaiter().GetResult();
#if IMHELPER_APP
            Desktop();
            Console.WriteLine("privacy=" + ReplyPrivacyChecks.Run(Root));
            Console.WriteLine("managed=" + IMHelper.Replies.Checks.ManagedChecks.Run(Root));
#endif
            Console.WriteLine("checks=" + count);
            return 0;
        } catch (Exception failure) {
            Console.WriteLine("failed check=" + (count + 1) + " type=" + failure.GetType().Name + " code=" + failure.HResult);
            return 1;
        }
    }
}
'@
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $runner = Join-Path $bin 'Checks.cs'
    $exe = Join-Path $bin 'Checks.exe'
    Set-Content -LiteralPath $runner -Encoding UTF8 -Value $checks
    $sources = @(Get-ChildItem (Join-Path $root 'observer/Replies') -Recurse -Filter '*.cs' -File | ForEach-Object FullName)
    if ($Desktop) {
        $sources += '/define:IMHELPER_APP,REPLIES_CHECK'
        $sources += @('App/Ports','App/DesktopGate','App/ConsoleWindow','Timeline','Audit',
            'Diagnostics/LogRetention','Diagnostics/RetentionPolicy','App/Privacy/Revocation',
            'Privacy/DesktopRegistration','Privacy/IPrivacyCleaner','Privacy/PrivacyTarget','Privacy/PrivacyRegistry',
            'Privacy/Bindings/Replies') | ForEach-Object { Join-Path $root "observer/$_.cs" }
    }
    & "$framework/csc.exe" /nologo /langversion:5 /codepage:65001 /warnaserror /platform:x64 "/out:$exe" $runner @sources
    if ($LASTEXITCODE) { throw 'Replies compilation failed' }
    Push-Location $bin
    try {
        & $exe
        if ($LASTEXITCODE) { throw 'Replies checks failed' }
    } finally { Pop-Location }
    if ($ReplyCases) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive = Join-Path $bin 'fixtures.zip'
        & git --no-lazy-fetch -C $root archive --format=zip "--output=$archive" 12e2eb4a12daadedc7bfa883c406d04df480b64a -- observer skills
        if ($LASTEXITCODE) { throw 'Missing offline fixture baseline' }
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $bin)
        $archive = Join-Path $bin 'cases.zip'
        & git --no-lazy-fetch -C $root archive --format=zip "--output=$archive" e033375f4d7c090e987f1b8a17eafac24be4e1d8 -- scripts/qa-context
        if ($LASTEXITCODE) { throw 'Missing offline suite' }
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $bin)
        $inputs = @(Get-ChildItem -LiteralPath (Join-Path $bin 'observer') -Recurse -Filter '*.cs' -File |
            Where-Object { $_.FullName -notmatch '[\\/]Replies[\\/]Reply(Context|Result)\.cs$' } | ForEach-Object FullName)
        $inputs += @('ReplyContext','ReplyResult') | ForEach-Object { Join-Path $root "observer/Replies/$_.cs" }
        $inputs += Get-ChildItem -LiteralPath (Join-Path $bin 'scripts/qa-context') -Filter '*.cs' -File | ForEach-Object FullName
        $rsp = Join-Path $bin 'cases.rsp'
        [IO.File]::WriteAllLines($rsp, [string[]]@($inputs | ForEach-Object { '"' + $_ + '"' }), [Text.Encoding]::UTF8)
        $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { "/r:$framework/WPF/$_.dll" }
        foreach ($group in @('Suite','Extended')) {
        $suite = Join-Path $bin "$group.exe"
        & "$framework/csc.exe" /nologo /langversion:5 /codepage:65001 /warnaserror /platform:x64 "/main:Acceptance.$group" `
            /define:IMHELPER_APP /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Net.Http.dll "/out:$suite" @refs "@$rsp"
        if ($LASTEXITCODE) { throw 'Offline suite compilation failed' }
        Push-Location $bin
        try { $results = @(& $suite) } finally { Pop-Location }
        foreach ($row in $results) { if ($row -match '^([A-Z]\d+-[a-zA-Z0-9-]+) (PASS|FAIL|ERROR) ') { Write-Check "$($Matches[1]) $($Matches[2])" } }
        Write-Check ($results | Select-Object -Last 1)
        if ($LASTEXITCODE -or !$results) { throw 'ReplyCases failed' }
        }
    }
    Write-Check 'pass'
} catch {
    Write-Check "fail line=$($_.InvocationInfo.ScriptLineNumber)"
    throw
}
