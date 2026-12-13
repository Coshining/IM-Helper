using System;
using System.IO;
using IMHelper.Extensions.V1;
using IMHelper.Extensions;

internal static partial class Check
{
    private static void Require(bool ok, string sample)
    {
        if (!ok) throw new InvalidDataException(sample);
    }

    private static void Reject(Action action, string field)
    {
        try { action(); }
        catch (InvalidDataException error) { Require(error.Message == field, error.Message); return; }
        throw new InvalidDataException("应拒绝 " + field);
    }

    private static void Protocol()
    {
        string line = Rpc.Frame(1, "initialize", new Hello { instance = "模拟\n\"😊", protocol = 1, grants = new[] { "observe" } });
        Require(((Hello)Rpc.Parse(line).Payload).instance == "模拟\n\"😊", "params.instance");
        Reject(() => Rpc.Parse(line.Replace("\"protocol\":1", "\"protocol\":2")), "params.protocol");
        Reject(() => Rpc.Parse(line.Replace("\"protocol\":1", "\"protocol\":1,\"protocol\":1")), "frame.key");
        Reject(() => Rpc.Parse(line.Replace("\"grants\"", "\"extra\":false,\"grants\"")), "params.additionalProperties");
        Reject(() => Rpc.Parse(line.Replace("\"observe\"", "true")), "params.grants[0]");
        Rpc request = null;
        int index = 0;
        foreach (var sample in File.ReadLines("sdk/v1.examples.jsonl"))
        {
            index++;
            try
            {
                var frame = Rpc.Parse(sample, request == null ? null : request.Method);
                if (frame.Id == 0) continue;
                if (request == null) request = frame;
                else { Require(frame.Id == request.Id, "id"); request = null; }
            }
            catch (InvalidDataException error) { throw new InvalidDataException("协议样本 " + index + ": " + error.Message); }
        }
        Require(request == null && index == 27, "examples.count");
        Console.WriteLine("01 协议与字段校验通过");
    }

    private static int Main(string[] args)
    {
        try
        {
            var simulator = new VirtualIM(args[2]);
            if (args[0] == "Inspect") { Console.WriteLine(simulator.Inspect()); return 0; }
            var package = new Package(args[1], args[0] == "Seal");
            if (args[0] == "Seal") { Console.WriteLine(package.Digest); return 0; }
            Protocol();
            var result = simulator.Certify(package);
            if (args[0] == "Preview") Console.WriteLine(result);
            Console.WriteLine("02 虚拟 IM " + args[2] + " 认证通过：换人、切窗、方向、同文、草稿、建议");
            if (args[0] == "Test") { Runtime(); Replay(); }
            return 0;
        }
        catch (InvalidDataException error) { Console.Error.WriteLine(error.Message); }
        catch (Exception error) { Console.Error.WriteLine(error.GetType().Name); }
        return 1;
    }
}
