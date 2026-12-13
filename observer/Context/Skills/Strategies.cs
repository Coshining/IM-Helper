using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace IMHelper.Context
{
    [Serializable]
    internal sealed class Binding
    {
        internal string Scope, Digest, Previous, Revision;
    }

    [Serializable]
    internal sealed class StrategyState
    {
        internal List<Skill> Installed = new List<Skill>();
        internal List<Binding> Active = new List<Binding>();
    }

    internal sealed class Strategies
    {
        readonly Store<StrategyState> store;
        readonly SessionStore session;
        readonly string contact;
        internal event Action Changed;

        internal Strategies(string root, string account, string contact, SessionStore session = null)
        {
            store = new Store<StrategyState>(root, account);
            this.contact = Input.Required(contact, 256);
            this.session = session;
        }

        internal Skill[] List() { return store.Read(state => state.Installed.ToArray()); }

        internal void Install(Skill skill)
        {
            store.Update(state => {
                if (state.Installed.Any(item => item.Digest == skill.Digest)) throw new ContextError("该内容已安装。");
                state.Installed.Add(skill);
            });
        }

        internal void Select(string digest, bool accountDefault = false)
        {
            var available = store.Read(state => state);
            if (!string.IsNullOrEmpty(digest) && !available.Installed.Any(item => item.Digest == digest))
                throw new ContextError("未找到指定版本。");
            var inherited = accountDefault ? null : available.Active.SingleOrDefault(item => item.Scope == "");
            Edit(accountDefault, setting => {
                if (setting.Digest == digest) return false;
                setting.Previous = setting.Digest ?? (inherited == null ? null : inherited.Digest);
                setting.Digest = digest;
                return true;
            });
        }

        internal void Rollback(bool accountDefault = false)
        {
            Edit(accountDefault, setting => {
                if (setting.Previous == null) throw new ContextError("该范围没有可回滚的版本。");
                string current = setting.Digest;
                setting.Digest = setting.Previous;
                setting.Previous = current;
                return true;
            });
        }

        void Edit(bool accountDefault, Func<Binding, bool> apply)
        {
            string scope = accountDefault ? "" : contact;
            bool updated = false;
            Func<Binding, Binding> change = previous => {
                var setting = previous ?? new Binding { Scope = scope };
                if (!apply(setting)) return previous;
                setting.Revision = Guid.NewGuid().ToString("N");
                updated = true;
                return setting;
            };
            if (session != null && !accountDefault) session.Update(data => data.Strategy = change(data.Strategy));
            else store.Update(state => {
                var previous = state.Active.SingleOrDefault(item => item.Scope == scope);
                var next = change(previous);
                if (previous == null && next != null) state.Active.Add(next);
            });
            if (updated && Changed != null) Changed();
        }

        internal Skill Resolve(string manual = null)
        {
            string revision;
            return Resolve(out revision, manual);
        }

        internal Skill Resolve(out string revision, string manual = null)
        {
            var state = store.Read(value => value);
            var selected = session == null ? state.Active.SingleOrDefault(item => item.Scope == contact) : session.Read().Strategy;
            var fallback = state.Active.SingleOrDefault(item => item.Scope == "");
            revision = (selected == null ? "" : selected.Revision) + ":" + (fallback == null ? "" : fallback.Revision);
            string digest = manual ?? (selected == null ? null : selected.Digest) ?? (fallback == null ? null : fallback.Digest);
            return string.IsNullOrEmpty(digest) ? null : state.Installed.Single(item => item.Digest == digest);
        }
    }

    internal sealed class Trial
    {
        internal readonly string Analysis, Body;
        Trial(string analysis, string body) { Analysis = analysis; Body = body; }

        static bool Relevant(SkillText part, string incoming)
        {
            var first = part.Text.Split('\n')[0];
            string tags = first.StartsWith("匹配：") ? first.Substring(3) : System.IO.Path.GetFileNameWithoutExtension(part.Path);
            return tags.Split('|').Any(tag => !string.IsNullOrWhiteSpace(tag) && incoming.IndexOf(tag.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal static string Prompt(Skill skill, string incoming)
        {
            var references = skill.References.Where(part => Relevant(part, incoming)).Select(part => part.Text);
            string text = skill.Body + string.Concat(references.Select(reference => "\n参考资料：\n" + reference));
            if (text.Length > 4096) throw new ContextError("策略上下文超过 4096 字，未交给模型。");
            return text;
        }

        internal static Trial Run(Skill skill, string incoming)
        {
            var match = skill.References.FirstOrDefault(part => Relevant(part, Input.Required(incoming, 512)));
            string text = match != null && match.Text.Contains("判断：") ? match.Text : skill.Body;
            int start = text.IndexOf("判断：", StringComparison.Ordinal);
            if (start < 0) return new Trial("仅预览策略，未提供五行试跑样例。\r\n" + Prompt(skill, incoming), "");
            return Validate(text.Substring(start).Trim());
        }

        internal static Trial Validate(string sample)
        {
            var lines = (sample ?? "").Replace("\r\n", "\n").Split('\n');
            string[] titles = { "判断：", "依据：", "下一步：", "风险：", "候选：" };
            if (lines.Length != titles.Length || lines.Where((line, index) => !line.StartsWith(titles[index], StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(line.Substring(titles[index].Length)) || line.Length > 512 || line.Any(char.IsControl)).Any() ||
                Regex.IsMatch(lines[4].Substring(3), @"判断|依据|下一步|风险|候选|[{}]|<.*>"))
                throw new ContextError("试跑格式错误，未生成正文。请核对五个字段或回滚版本。");
            return new Trial(string.Join("\r\n", lines.Take(4)) + "\r\n仅作参考，须本人审核。", lines[4].Substring(3));
        }
    }
}
