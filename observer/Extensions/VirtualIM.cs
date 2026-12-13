using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IMHelper.Extensions.V1;

namespace IMHelper.Extensions
{
    internal sealed class VirtualIM
    {
        private readonly bool alternate;
        internal VirtualIM(string layout) { alternate = layout == "B"; }
        private string Caption { get { return alternate ? "海风会话" : "松果聊天"; } }

        private IList<ControlText> Nodes(int step)
        {
            string peer = step == 1 ? "乙" : "甲";
            return new[] {
                new ControlText((alternate ? "profile-" : "user.") + (step == 3 ? "two" : "one"), "虚拟账号"),
                new ControlText((alternate ? "topic-" : "chat.") + peer, "小林"),
                new ControlText(alternate ? "notice-1" : "sys.1", "会话开始"),
                new ControlText(alternate ? "opaque-2" : "misc.2", "方向不明"),
                new ControlText(alternate ? "right-3" : "out.3", "你好"),
                new ControlText(alternate ? "left-4" : "in.4", peer == "甲" ? "几点开门？" : "谢谢"),
                new ControlText(alternate ? "left-5" : "in.5", peer == "甲" ? "几点开门？" : "谢谢"),
                new ControlText(alternate ? "composer" : "editor", step == 2 ? "尚未发出" : ""),
                new ControlText(alternate ? "publish" : "submit", "发送") };
        }

        internal string Inspect()
        {
            return "窗口：" + Caption + "\r\n" + String.Join("\r\n", Nodes(0).Select(node => node.Id + " = " + node.Text));
        }

        internal Chat Read(ControlDriver driver, int step)
        {
            return driver.Match(step == 2 ? "virtual-2" : "virtual-1", Caption, Nodes(step));
        }

        internal string Certify(Package package)
        {
            if (package.IsProgram) throw new InvalidDataException("仅声明式合成认证，不执行外部程序");
            if (package.Layout != (alternate ? "B" : "A")) throw new InvalidDataException("样本 01: samples.layout");
            if (package.Target != "VirtualIM" || package.Lowest > new Version(1, 0) || package.Highest < new Version(1, 0))
                throw new InvalidDataException("样本 01: manifest.target");
            var driver = new ControlDriver(package.Rules);
            Chat first = null;
            var output = new List<string>();
            for (int step = 0; step < 4; step++)
            try
            {
                var chat = Read(driver, step);
                if (first == null) first = chat;
                if (chat.conversation != (step == 1 ? "乙" : "甲")) throw new InvalidDataException("rules.conversation");
                if (chat.account != (step == 3 ? "two" : "one")) throw new InvalidDataException("rules.account");
                if (step > 0 && chat.binding.generation <= first.binding.generation) throw new InvalidDataException("binding.generation");
                if (!chat.messages.Select(row => row.direction).SequenceEqual(new[] { "system", "unknown", "self", "other", "other" }))
                    throw new InvalidDataException("messages.direction");
                if (!chat.button) throw new InvalidDataException("rules.button");
                if (chat.input != (step == 2 ? "draft" : "empty")) throw new InvalidDataException("rules.input");
                if (Preview.Suggest(chat) == "") throw new InvalidDataException("suggestion");
                output.Add(Preview.Describe(chat, false));
            }
            catch (InvalidDataException error) { throw new InvalidDataException("样本 0" + (step + 1) + ": " + error.Message); }
            return String.Join("\r\n\r\n", output);
        }
    }
}
