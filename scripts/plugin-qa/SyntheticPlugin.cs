using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using IMHelper.Extensions;
using IMHelper.Extensions.V1;

internal static class SyntheticPlugin
{
    private static bool sentGap;

    private static WindowInfo Window()
    {
        return new WindowInfo { binding = new Binding { window = "synthetic-window", generation = 1 },
            visible = true, width = 640, height = 480 };
    }

    private static Chat Snapshot(Binding binding)
    {
        return new Chat { binding = binding, account = "synthetic", conversation = "peer", title = "合成会话",
            evidence = "synthetic", group = false, messages = new[] {
                new Message { anchor = "one", direction = "other", text = "合成样本" } },
            tail = "one", bottom = true, input = "empty", button = true, phase = "live" };
    }

    private static object Dispatch(Rpc call, Action<string, object> notify)
    {
        switch (call.Method)
        {
            case "initialize":
                HelloState.Current = (Hello)call.Payload;
                var protocol = Environment.CurrentDirectory.IndexOf("bad-protocol", StringComparison.Ordinal) >= 0 ? 2 : 1;
                var capabilities = Array.IndexOf(HelloState.Current.grants, "send") >= 0
                    ? new[] { "observe", "send" } : new[] { "observe" };
                return new Ready { protocol = protocol, capabilities = capabilities, targetVersion = "1.0", reason = "" };
            case "shutdown": return new Empty();
            case "windows.list":
                if (Environment.CurrentDirectory.IndexOf("out-of-order", StringComparison.Ordinal) >= 0 && !sentGap)
                {
                    sentGap = true;
                    notify("chat.changed", new ChatEvent { stamp = new Stamp {
                        instance = HelloState.Current.instance, sequence = 2, observed = DateTimeOffset.UtcNow.ToString("o") },
                        binding = Window().binding });
                }
                return new WindowList { items = new[] { Window() } };
            case "chat.snapshot": return Snapshot((Binding)call.Payload);
            default: throw new InvalidOperationException("unsupported method");
        }
    }

    private static int Main(string[] args)
    {
        try
        {
            if (Environment.CurrentDirectory.IndexOf("bad-protocol", StringComparison.Ordinal) >= 0)
            {
                using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false, true)))
                using (var output = new StreamWriter(Console.OpenStandardOutput(), Codec.Utf8) { AutoFlush = true })
                {
                    Rpc.Parse(Rpc.Read(input));
                    output.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"protocol\":2,\"capabilities\":[\"observe\"],\"targetVersion\":\"1.0\",\"reason\":\"\"}}");
                }
            }
            else Rpc.Serve(Dispatch);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.GetType().Name); return 1; }
    }

    private static class HelloState
    {
        internal static Hello Current;
    }
}
