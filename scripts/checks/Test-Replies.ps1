#requires -Version 5.1
[CmdletBinding()]
param()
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

    public static void Main()
    {
        Storage();
        Preview();
        Parsing();
        Console.WriteLine("checks=" + count);
    }
}
'@
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $runner = Join-Path $bin 'Checks.cs'
    $exe = Join-Path $bin 'Checks.exe'
    Set-Content -LiteralPath $runner -Encoding UTF8 -Value $checks
    $sources = @(Get-ChildItem (Join-Path $root 'observer/Replies') -Recurse -Filter '*.cs' -File | ForEach-Object FullName)
    & "$framework/csc.exe" /nologo /langversion:5 /codepage:65001 /warnaserror /platform:x64 "/out:$exe" $runner @sources
    if ($LASTEXITCODE) { throw 'Replies compilation failed' }
    & $exe
    if ($LASTEXITCODE) { throw 'Replies checks failed' }
    Write-Check 'pass'
} catch {
    Write-Check "fail line=$($_.InvocationInfo.ScriptLineNumber)"
    throw
}
