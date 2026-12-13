using System;
using System.Linq;

namespace IMHelper.Learning
{
    internal static partial class Probe
    {
        const string Mask = "〈联系方式〉";
        const string Neutral = "周五见。";

        static void PhoneCases()
        {
            Phone("dot", "000.0000.0000");
            Phone("space", "000 0000 0000");
            Phone("nbsp", "000\u00a00000\u202f0000");
            Phone("zero-width", "000\u200b0000\u200b0000");
            Phone("hyphen", "000-0000-0000");
            Phone("dash", "000–0000—0000");
            Phone("middle-dot", "000·0000·0000");
            Phone("bullet", "000•0000•0000");
            Phone("slash", "000/0000/0000");
            Phone("full-width", "０００．００００／００００");
            Phone("chinese-dot", "000。0000。0000");
            Phone("area-3", "010-00000000");
            Phone("area-4", "(0000) 000-0000");
            Phone("area-wide", "（021）0000 0000");
            Phone("country", "+86 000 0000 0000");
            Phone("country-area", "＋86 (010) 0000-0000");
            Phone("local", "0000000");
            Phone("minus", "000\u22120000\u22120000");
            Normal("words", "下午一起看展吧。");
            Normal("amount", "单价 12.50 元，合计 25.00 元。");
            Normal("time", "周三 09:30 到 11:00 开会。");
            Normal("short-code", "第 123456 页，明天再看。");
            Normal("version", "版本 v2.10.3 已发布。");
            Normal("date-local", "会议定于2026年12月13日。");
            Normal("date-iso", "会议定于2026-12-13。");
            Normal("date-slash", "会议定于2026/12/13。");
            Normal("date-dot", "会议定于2026.12.13。");
        }

        static void Phone(string name, string number)
        {
            const string template = "明天请拨{0}，约下午三点。";
            VerifyText("phone." + name, String.Format(template, number), String.Format(template, Mask));
        }

        static void Normal(string name, string text) { VerifyText("normal." + name, text, text); }

        static void VerifyText(string id, string raw, string expected)
        {
            var preview = Csv(Row(0, false, raw), Row(1, true, raw));
            var pair = preview.Examples.SingleOrDefault();
            var item = pair == null ? null : new Samples(preview.Examples, Rules()).Items.Single();
            bool reviewed = item != null && pair.Input == expected && pair.Reply == expected && item.Input == expected && item.Reply == expected;
            var cleanWire = new Transport();
            bool payload = false;
            if (item != null)
            {
                using (var api = cleanWire.Client())
                {
                    api.UploadSet(new[] { item }, Samples.Train);
                    long tokens;
                    api.Infer(Bailian.BaseModel, item.Input, item.Reply, out tokens);
                }
                payload = cleanWire.Calls.Count == 2 && Exact(cleanWire.Files.Single().Single(), "user", "assistant", expected)
                    && Exact(cleanWire.Inference.Single().input, "system", "user", expected);
            }
            var direct = new Transport();
            int denied;
            using (var api = direct.Client()) denied = ProbeRaw(api, raw);
            bool sensitive = raw != expected;
            bool rawIntact = RawIntact(direct, raw);
            bool gate = sensitive ? denied == 4 && direct.Calls.Count == 0 : denied == 0 && rawIntact;
            Check(id, reviewed && payload && gate, "reviewExact=" + reviewed + " payloadExact=" + payload
                + " masked=" + (item != null && item.Input.Contains(Mask)) + " directDenied=" + denied
                + " directUploads=" + direct.Files.Count + " directInferences=" + direct.Inference.Count + " allFourRawIntact=" + rawIntact);
        }

        static bool Exact(Conversation row, string first, string second, string expected)
        {
            return row.messages.Length == 2 && row.messages[0].role == first && row.messages[1].role == second
                && row.messages.All(message => message.content == expected);
        }

        static int ProbeRaw(Bailian api, string raw)
        {
            var train = new Sample { Set = Samples.Train, Input = raw, Reply = Neutral };
            var validation = new Sample { Set = Samples.Validation, Input = Neutral, Reply = raw };
            long tokens;
            Action[] attempts = {
                () => api.UploadSet(new[] { train }, Samples.Train),
                () => api.UploadSet(new[] { validation }, Samples.Validation),
                () => api.Infer(Bailian.BaseModel, raw, null, out tokens),
                () => api.Infer(Bailian.BaseModel, Neutral, raw, out tokens)
            };
            return attempts.Count(action => Blocked(action, "出机复核"));
        }

        static bool RawIntact(Transport wire, string expected)
        {
            if (wire.Calls.Count != 4 || wire.Files.Count != 2 || wire.Inference.Count != 2) return false;
            var user = wire.Inference[0].input.messages.Single();
            var style = wire.Inference[1].input.messages.First();
            return wire.Files[0].Single().messages[0].content == expected && wire.Files[1].Single().messages[1].content == expected
                && user.role == "user" && user.content == expected && style.role == "system" && style.content == expected;
        }
    }
}
