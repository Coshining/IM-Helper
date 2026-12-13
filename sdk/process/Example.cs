using IMHelper.Extensions.V1;
using System;

internal sealed class Example
{
    private string instance;
    private Simulation simulation;
    private readonly Binding current = new Binding { window = "demo", generation = 1 };

    private object Handle(Rpc call, Action<string, object> notify)
    {
        switch (call.Method)
        {
            case "initialize":
                var hello = (Hello)call.Payload;
                instance = hello.instance;
                if (simulation != null) return simulation.Initialize(hello);
                return new Ready { protocol = 1, targetVersion = "1.0", reason = "", capabilities = new[] { "observe" } };
            case "shutdown": instance = null; return new Empty();
        }
        if (instance == null) return new Fault { code = -32006, message = "未初始化" };
        if (simulation != null && call.Method != "windows.list" && call.Method != "chat.snapshot")
            return simulation.Handle(call);
        if (call.Method == "windows.list") return new WindowList { items = new[] {
            new WindowInfo { binding = current, visible = true, width = 800, height = 600 } } };
        if (call.Method != "chat.snapshot") return new Fault { code = -32601, message = "未提供" };
        var binding = (Binding)call.Payload;
        if (binding.window != current.window || binding.generation != current.generation)
            return new Fault { code = -32005, message = "绑定已变" };
        return new Chat { binding = current, title = "虚拟联系人", account = "test", conversation = "peer",
            evidence = "synthetic", tail = "a", bottom = true, input = "empty", phase = "initial", button = true,
            messages = new[] { new Message { anchor = "a", direction = "other", text = "请问几点开门？" } } };
    }

    private static int Main(string[] args)
    {
        var example = new Example();
        if (args.Length == 1 && args[0] == "--synthetic") example.simulation = new Simulation();
        try { Rpc.Serve(example.Handle); return 0; }
        catch (System.IO.InvalidDataException error) { Console.Error.WriteLine(error.Message); return 1; }
        catch (Exception error) { Console.Error.WriteLine(error.GetType().Name); return 2; }
    }
}
