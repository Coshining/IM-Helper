using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IMHelper.Extensions.V1;

namespace IMHelper.Extensions
{
    internal sealed class ControlText
    {
        internal readonly string Id, Text;
        internal ControlText(string id, string text) { Id = id; Text = text; }
    }

    internal sealed class Selectors
    {
        internal readonly string Window, Peer, Account, Input, Button, Self, Other, SystemLine, Unknown;
        internal Selectors(Settings config)
        {
            Window = config.Read("window", ".+");
            Peer = config.Read("conversation"); Account = config.Read("account");
            Input = config.Read("input"); Button = config.Read("button");
            Self = config.Read("self"); Other = config.Read("other");
            Unknown = config.Read("unknown"); SystemLine = config.Read("system");
            config.Finish();
            var ids = new[] { Peer, Account, Input, Button, Self, Other, Unknown, SystemLine };
            if (ids.Any(prefix => ids.Count(id => id.StartsWith(prefix, StringComparison.Ordinal)) != 1))
                throw new InvalidDataException("rules.prefix");
        }
    }

    internal sealed class ControlDriver
    {
        private readonly Selectors rules;
        private readonly Dictionary<string, Chat> last = new Dictionary<string, Chat>();
        private int generation;
        internal ControlDriver(Selectors rules) { this.rules = rules; }

        private static ControlText Unique(IEnumerable<ControlText> nodes, string prefix, string field)
        {
            var matches = nodes.Where(node => node.Id.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            if (matches.Length != 1 || matches[0].Id.Length == prefix.Length) throw new InvalidDataException("rules." + field);
            return matches[0];
        }

        internal Chat Match(string handle, string caption, IList<ControlText> nodes)
        {
            if (caption != rules.Window) throw new InvalidDataException("rules.window");
            var peer = Unique(nodes, rules.Peer, "conversation");
            string account = Unique(nodes, rules.Account, "account").Id.Substring(rules.Account.Length);
            string conversation = peer.Id.Substring(rules.Peer.Length);
            Chat previous;
            bool same = last.TryGetValue(handle, out previous) && previous.account == account && previous.conversation == conversation;
            var messages = new List<Message>();
            foreach (var node in nodes)
            {
                string direction = node.Id.StartsWith(rules.Self, StringComparison.Ordinal) ? "self" :
                    node.Id.StartsWith(rules.Other, StringComparison.Ordinal) ? "other" :
                    node.Id.StartsWith(rules.SystemLine, StringComparison.Ordinal) ? "system" :
                    node.Id.StartsWith(rules.Unknown, StringComparison.Ordinal) ? "unknown" : null;
                if (direction != null) messages.Add(new Message { anchor = node.Id, direction = direction, text = node.Text });
            }
            var inputs = nodes.Where(node => node.Id == rules.Input).ToArray();
            var chat = new Chat {
                binding = new Binding { window = handle, generation = same ? previous.binding.generation : ++generation },
                account = account, conversation = conversation, evidence = "AutomationId", title = peer.Text,
                messages = messages.ToArray(), tail = messages.Count == 0 ? "" : messages.Last().anchor,
                input = inputs.Length != 1 || inputs[0].Text == null ? "unknown" : inputs[0].Text.Length > 0 ? "draft" : "empty",
                button = nodes.Count(node => node.Id == rules.Button) == 1, phase = same ? "live" : "initial" };
            Preview.Validate(chat);
            return last[handle] = chat;
        }

        internal void Retain(IEnumerable<string> handles)
        {
            foreach (var key in last.Keys.Except(handles).ToArray()) last.Remove(key);
        }
    }

    internal static class Preview
    {
        internal static void Validate(Chat chat)
        {
            if (chat.messages.Select(message => message.anchor).Distinct().Count() != chat.messages.Length)
                throw new InvalidDataException("result.messages.anchor");
            if (chat.tail != (chat.messages.Length == 0 ? "" : chat.messages.Last().anchor))
                throw new InvalidDataException("result.tail");
            if (chat.group && chat.messages.Any(message => message.context == null))
                throw new InvalidDataException("result.messages.context");
        }

        internal static string Suggest(Chat chat)
        {
            var last = chat.messages.LastOrDefault();
            if (last == null || last.direction != "other") return "";
            return last.text.IndexOfAny(new[] { '?', '？' }) >= 0 ? "我先核实一下，稍后回复你。" : "收到，谢谢你告诉我。";
        }

        internal static string Describe(Chat chat, bool redact)
        {
            if (redact) return "已匹配窗口；气泡数 " + chat.messages.Length + "；输入区 " + chat.input + "；按钮 " + chat.button;
            var rows = chat.messages.Select(message => (message.direction == "self" ? "本人" : message.direction == "other" ? "对方" :
                message.direction == "system" ? "系统" : "未知") + "：" + message.text);
            return "窗口 " + chat.binding.window + " / 代次 " + chat.binding.generation + " / " + chat.title + " (" + chat.conversation +
                ")\r\n" + String.Join("\r\n", rows) + "\r\n输入区：" + chat.input + "；按钮：" + (chat.button ? "存在" : "未识别") +
                "\r\n本地建议（仅预览）：" + Suggest(chat);
        }
    }
}
