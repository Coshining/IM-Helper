using System;
using IMHelper.Extensions.V1;

namespace IMHelper.Sdk
{
    public interface IApplicationAuthority
    {
        Attestation ReadCurrentAndSign(Challenge challenge);
    }

    public sealed class AttestedPlugin
    {
        private readonly IApplicationAuthority authority;
        private readonly Func<Rpc, object> preview;
        private string instance;

        public AttestedPlugin(IApplicationAuthority authority, Func<Rpc, object> preview)
        {
            this.authority = authority; this.preview = preview;
        }

        public object Handle(Rpc call)
        {
            if (call.Method == "initialize")
            {
                var hello = (Hello)call.Payload;
                instance = Array.IndexOf(hello.grants, "attest") < 0 ? null : hello.instance;
                return preview(call);
            }
            if (call.Method == "shutdown") instance = null;
            if (call.Method == "chat.attest")
            {
                var request = (Challenge)call.Payload;
                if (instance == null || request.instance != instance) return new Fault { code = -32006, message = "未获核验授权" };
                return authority.ReadCurrentAndSign(request);
            }
            if (call.Method == "windows.list" || call.Method == "chat.snapshot" || call.Method == "shutdown") return preview(call);
            return new Fault { code = -32601, message = "只读插件不支持此调用" };
        }
    }
}
