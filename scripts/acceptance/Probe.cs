using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

internal static partial class Probe
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Assembly App = typeof(IMHelper.Decisions.DecisionEngine).Assembly;
    private static readonly CancellationTokenSource Lifetime = new CancellationTokenSource();
    private static object modules;
    private static int failures;

    private static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) failures++;
    }

    private static void Run(string name, Action test)
    {
        try { test(); }
        catch (Exception error)
        {
            failures++;
            Console.WriteLine("ERROR " + name + "=" + error.GetBaseException().GetType().Name);
        }
    }

    private static Type ProductType(string name)
    {
        return App.GetType(name) ?? App.GetType("IMHelper.App." + name, true);
    }

    private static object New(string name, params object[] args)
    {
        return Activator.CreateInstance(ProductType(name), Instance, null, args, null);
    }

    private static object Get(object owner, string name)
    {
        var type = owner.GetType();
        var field = type.GetField(name, Instance);
        if (field != null) return field.GetValue(owner);
        var property = type.GetProperty(name, Instance);
        if (property == null) throw new MissingMemberException(type.Name, name);
        return property.GetValue(owner, null);
    }

    private static object Call(object owner, string name, params object[] args)
    {
        return owner.GetType().InvokeMember(name, Instance | BindingFlags.InvokeMethod, null, owner, args);
    }

    private static object Scope(string chat, bool demo = true)
    {
        return New("DesktopScope", "qa-local", chat, false, demo, Lifetime.Token);
    }

    private static object Turn(object scope, int generation, bool baseline, params string[] incoming)
    {
        Array rows = Array.CreateInstance(ProductType("Bubble"), incoming.Length);
        for (int index = 0; index < incoming.Length; index++) rows.SetValue(New("Bubble", false, incoming[index]), index);
        object view = New("Snapshot", Get(scope, "Contact"), rows);
        return New("DesktopTurn", scope, IntPtr.Zero, generation, view, Lifetime.Token, baseline);
    }

    private static void Registration()
    {
        foreach (var name in new[] { "Memory", "Replies", "Decisions", "Knowledge", "Skill", "Training", "Moments", "Weixin", "Plugins" })
            Check("module." + name, modules.GetType().GetMethod("Register" + name, Instance) != null);
        Check("ports.replies", Get(modules, "Replies") != null);
        Check("ports.actions", Get(modules, "Actions") != null);
        Check("ports.writeDriver", Get(modules, "WriteDriver") != null);
        Check("ports.observers", (int)Get(Get(modules, "Observers"), "Count") > 0);
        var sources = (IList)Get(modules, "ContextSources");
        Console.WriteLine("INFO sources=" + sources.Count);
        foreach (Delegate source in sources)
            Console.WriteLine("INFO context=" + source.Method.DeclaringType.Name.Trim('<', '>').Replace('<', '_').Replace('>', '_'));
    }

    private static void Calibration()
    {
        var driver = Get(modules, "WriteDriver");
        if (driver == null) { Check("T15.driverAvailable", false); return; }
        var connection = (Delegate)Get(driver, "connect");
        var profile = Get(connection.Target, "profile");
        foreach (string name in new[] { "Account", "Contact", "Round", "Direction", "Delivery", "NoIntervention" })
            Check("T15.calibration." + name, Get(profile, name) is Delegate);
        if (profile.GetType().GetProperty("AssistantRole", Instance) != null)
            foreach (string name in new[] { "AssistantRole", "DailyConsent", "DailyTarget", "DailyIdentity" })
                Check("T15.calibration." + name, Get(profile, name) is Delegate);
    }

    private static void Privacy()
    {
        var logs = Directory.GetFiles(Path.Combine(Environment.CurrentDirectory, "logs"), "*.log*");
        string[] markers = { "QA-fixture", "qa-local", "qa-only-secret", "虚构预算样本", "营业时间", "小林", "小周", "订金" };
        Check("T18.runLogs", logs.Length > 0 && logs.All(path => {
            string text = File.ReadAllText(path);
            return !markers.Any(text.Contains);
        }));
    }

    private static void ConsoleChecks()
    {
        using (var console = (Form)New("ConsoleWindow", modules))
        {
            var mode = (ComboBox)Get(console, "Mode");
            var consent = (CheckBox)Get(console, "Consent");
            var tabs = (TabControl)Get(console, "Tabs");
            Check("ui.initial", !console.Visible && mode.SelectedIndex == 0 && !consent.Checked && tabs.TabCount == 1);
            if (mode.Items.Count > 2)
            {
                mode.SelectedIndex = 2;
                consent.Checked = true;
                mode.SelectedIndex = 0;
                Check("T18.scopeConsentReset", !consent.Checked);
            }
            else Check("T18.observerModeAvailable", false);
            Call(console, "Bind", Scope("alpha"));
            Check("ui.demoTab", tabs.TabCount == 2 && tabs.TabPages.Contains((TabPage)Get(console, "Session")));
            Call(console, "Bind", (object)null);
            mode.SelectedIndex = 1;
            Call(console, "Bind", Scope("beta", false));
            var pages = (IDictionary)Get(modules, "Pages");
            Console.WriteLine("INFO pages=" + pages.Count);
            Check("ui.localNavigation", pages.Count > 0 && tabs.TabCount == pages.Count + 1 &&
                tabs.TabPages.Cast<TabPage>().Skip(1).All(page => pages.Contains(page.Text)));
            Call(console, "Bind", (object)null);
            Check("T19.pauseTabs", tabs.TabCount == 1 && !consent.Checked);
        }
    }

    private static object Generate(object turn)
    {
        var work = Call(Get(modules, "Replies"), "GenerateAsync", turn, "直接", null);
        return Get(work, "Result");
    }

    private static void Replies()
    {
        var demo = Scope("alpha");
        var first = Generate(Turn(demo, 1, false, "那家呢", "周六开吗"));
        var second = Generate(Turn(demo, 2, false, "报价还能便宜吗"));
        string body = (string)Get(first, "First");
        string other = (string)Get(first, "Second");
        Check("T03.twoCandidates", !String.IsNullOrWhiteSpace(body) && !String.IsNullOrWhiteSpace(other) && body != other);
        Check("T03.demoInputSensitive", body != (string)Get(second, "First") || other != (string)Get(second, "Second"));
        var unknown = Generate(Turn(Scope("beta", false), 3, false, "你好"));
        Check("T18.identityDenied", String.IsNullOrWhiteSpace((string)Get(unknown, "First")) &&
            String.IsNullOrWhiteSpace((string)Get(unknown, "Second")) && ((string)Get(unknown, "Risk")).Contains("核验"));
    }

    private static int Inspect()
    {
        if (App.Location != Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Observer.exe")) return 1;
        Run("create", delegate { modules = New("DesktopModules"); });
        if (modules == null) return 1;
        Run("registration", Registration);
        Run("calibration", Calibration);
        Run("controls", ConsoleChecks);
        Run("replies", Replies);
        Run("decisions", Decisions);
        Run("pane", Pane);
        Run("host", Host);
        Run("focus", Focus);
        Run("picker", Picker);
        Run("root", RootEntry);
        Run("windowGate", WindowGate);
        Run("unanchored", () => Trusted(false));
        Run("trusted", () => Trusted(true));
        Run("costs", Costs);
        Run("privacy", Privacy);
        Lifetime.Cancel();
        Lifetime.Dispose();
        Console.WriteLine("INFO completed");
        return failures == 0 ? 0 : 2;
    }
}
