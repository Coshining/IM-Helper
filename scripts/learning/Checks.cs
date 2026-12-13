using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace IMHelper.Learning
{
    internal static partial class Checks
    {
        static readonly ImportRules Rules = new ImportRules { Account = "demo", Self = "self", Only = "peer" };

        static void Check(bool pass, string name)
        {
            if (!pass) throw new Exception(name);
            Console.WriteLine("PASS " + name);
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                Data();
                Protocol();
                Lifecycle(args[0]);
                PrivacyChecks(args[0]);
                CleanupChecks(args[0]);
                return 0;
            }
            catch (Exception error)
            {
                Console.WriteLine("FAIL " + error.GetType().Name + " " + error.HResult + " " + error.StackTrace);
                return 1;
            }
        }

        static void Data()
        {
            Check(new[] { "2024-02-29", "2000/02/29", "2026.12.13" }.All(Privacy.Reviewed),
                "T10 preserve valid dates including leap days");
            Check(new[] { "2026-02-29", "1900/02/29", "2026.04.31", "2026-13-01", "2026.12/13", "2026-12-130", "000\u22120000\u22120000" }
                .All(value => Privacy.Clean(value) == "〈联系方式〉" && !Privacy.Reviewed(value)),
                "T10 mask invalid dates, mixed separators, longer numbers and minus");
            string csv = ImportRules.Columns + "\nwrong\n" +
                "peer,self,true,2026-01-02T10:02:00+08:00,private.text,行我整理好发你,3\n" +
                "peer,peer,false,2026-01-02T10:00:00+08:00,private.text,\"你好,测试\",1\n" +
                "peer,peer,false,2026-01-02T10:01:00+08:00,private.text,能发文字吗13800000000,2\n" +
                "peer,self,false,2026-01-02T10:03:00+08:00,private.text,角色颠倒,4\n" +
                "peer,peer,false,2026-01-02T10:04:00+08:00,private.text,验证码,5\n" +
                "peer,peer,false,2026-01-02T10:05:00+08:00,group,你好,6\n" +
                "peer,peer,false,2026-01-02T10:06:00+08:00,private.text,未配对,7\n" +
                "peer,self,true,2026-01-02T10:37:00+08:00,private.text,迟到,8\n";
            var preview = HistoryImport.Preview(new StringReader(csv), false, Rules);
            Check(preview.Issues.Count == 6 && preview.Issues[0].StartsWith("2") && preview.First.Count == 9, "T10 invalid line, role, privacy, group, gap");
            var pair = preview.Examples.Single();
            Check(pair.Input == "你好,测试\n能发文字吗〈联系方式〉" && pair.Reply == "行我整理好发你", "T10 order, consecutive inputs, direction, mask");
            string json = "{\"speaker\":\"peer\",\"contact\":\"peer\",\"mine\":false,\"type\":\"private.text\",\"time\":\"2026-01-01T12:00:00Z\",\"text\":\"ok\"}";
            var reader = new StringReader(json + "\n" + json.Replace("false", "true").Replace("\"speaker\":\"peer", "\"speaker\":\"self"));
            Check(HistoryImport.Preview(reader, true, Rules).Examples.Count == 1, "T10 JSONL optional id");
            var review = Review(10);
            review.Add(new Example { Input = review[0].Input + "呀！", Reply = review[0].Reply, Segment = 99 });
            var samples = new Samples(review, Rules);
            Check(samples.Removed.Count == 1 && samples.Items.Count(item => item.Set == Samples.Train) == 8 && samples.Items.Last().Set == Samples.Hold, "T10 near duplicate, 80/10/10");
            Check(!samples.Card().Contains(samples.Items.Last().Reply), "T10 card excludes holdout");
        }

        static List<Example> Review(int count)
        {
            return Enumerable.Range(0, count).Select(index => new Example { Input = "问题" + (char)(0x5100 + index), Reply = "答" + (char)(0x6100 + index),
                Segment = index, Contact = "peer", Time = index, Source = index.ToString() }).ToList();
        }
    }
}
