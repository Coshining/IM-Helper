using System;
using System.IO;
using System.Text;

namespace IMHelper.Extensions.V1
{
    public sealed class Rpc
    {
        public readonly int Id;
        public readonly string Method;
        public readonly object Payload;
        private Rpc(int id, string method, object payload) { Id = id; Method = method; Payload = payload; }

        public static string Read(TextReader stream)
        {
            var line = new StringBuilder();
            while (line.Length <= Codec.Limit)
            {
                int symbol = stream.Read();
                if (symbol == -1) throw new EndOfStreamException();
                if (symbol == '\n') return line.ToString().TrimEnd('\r');
                line.Append((char)symbol);
            }
            throw new InvalidDataException("frame.length");
        }

        public static Rpc Parse(string line, string expected = null)
        {
            var fields = Codec.Parse(line).Fields;
            if (fields == null || !fields.ContainsKey("jsonrpc") || fields["jsonrpc"].Text != "2.0")
                throw new InvalidDataException("jsonrpc");
            bool notice = !fields.ContainsKey("id");
            int id = notice ? 0 : (int)fields["id"].Bind(typeof(int), "id");
            if ((!notice && id < 1) || fields.Count != (notice ? 3 : expected == null ? 4 : 3))
                throw new InvalidDataException("frame.id");
            bool response = !notice && expected != null;
            if (!response && !fields.ContainsKey("method")) throw new InvalidDataException("method");
            var method = response ? expected : fields["method"].Text;
            var key = response ? fields.ContainsKey("error") ? "error" : "result" : "params";
            if (!fields.ContainsKey(key)) throw new InvalidDataException(key);
            Type type = key == "error" ? typeof(Fault) : Methods.Payload(method, response, notice);
            return new Rpc(id, method, fields[key].Bind(type, key));
        }

        public static string Frame(int id, string method, object payload, bool response = false)
        {
            bool error = response && payload is Fault;
            if (payload == null || payload.GetType() != (error ? typeof(Fault) : Methods.Payload(method, response, id == 0)))
                throw new InvalidDataException("payload");
            var frame = "{\"jsonrpc\":\"2.0\"," + (id == 0 ? "" : "\"id\":" + id + ",") +
                (response ? error ? "\"error\":" : "\"result\":" : "\"method\":" + Codec.Encode(method) + ",\"params\":") +
                Codec.Encode(payload) + "}";
            Parse(frame, response ? method : null);
            return frame;
        }

        public static void Serve(Func<Rpc, Action<string, object>, object> dispatch)
        {
            using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(true, true), false))
            using (var output = new StreamWriter(Console.OpenStandardOutput(), Codec.Utf8) { AutoFlush = true, NewLine = "\n" })
            try
            {
                for (;;)
                {
                    var call = Parse(Read(input));
                    if (call.Id == 0) throw new InvalidDataException("id");
                    var result = dispatch(call, (method, payload) => output.WriteLine(Frame(0, method, payload)));
                    output.WriteLine(Frame(call.Id, call.Method, result, true));
                    if (call.Method == "shutdown") return;
                }
            }
            catch (EndOfStreamException) { }
        }
    }
}
