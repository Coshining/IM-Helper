using System;
using System.IO;
using System.IO.Compression;

namespace IMHelper.Context
{
    public static partial class Checks
    {
        static void Skills(string root, string project)
        {
            string path = Path.Combine(project, "skills", "sales-coach");
            string zipPath = Path.Combine(root, "sales.zip");
            ZipFile.CreateFromDirectory(path, zipPath, CompressionLevel.Fastest, true);
            var sales = Packages.Import(zipPath);
            var general = Packages.Import(Path.Combine(project, "skills", "general-reply"));
            Require(Packages.Import(path).Digest == sales.Digest, "digest");
            var strategies = new Strategies(root, "A", "1");
            int changes = 0;
            strategies.Changed += () => changes++;
            var other = new Strategies(root, "A", "2");
            strategies.Install(general); strategies.Install(sales);
            strategies.Select(general.Digest, true);
            strategies.Select(sales.Digest);
            strategies.Select(sales.Digest);
            Require(changes == 2, "skill-choice-notifications");
            Require(other.Resolve().Digest == general.Digest && strategies.Resolve(general.Digest).Digest == general.Digest &&
                strategies.Resolve().Digest == sales.Digest && new Strategies(root, "B", "1").Resolve() == null, "priority");
            var trial = Trial.Run(sales, "隔壁便宜两成");
            Require(trial.Body == "方便说下对方报价包含哪些服务吗？我帮你一起核对。" && trial.Analysis.Contains("需要核对规格和服务范围") &&
                trial.Analysis.Contains("本人审批") && !Trial.Prompt(sales, "你好").Contains(trial.Body), "trial");
            Require(Trial.Run(general, "你好").Body.Length > 0, "general");
            var bad = Packages.Create("---\nname: sales-coach\ndescription: 测试\n---\n判断：不完整");
            strategies.Install(bad); strategies.Select(bad.Digest);
            Reject(() => Trial.Run(strategies.Resolve(), "来信"));
            strategies.Rollback(); Require(strategies.Resolve().Digest == sales.Digest, "rollback");
            strategies.Select(""); Require(strategies.Resolve() == null, "disable");
            strategies.Select(null); Require(strategies.Resolve().Digest == general.Digest, "default");
            Require(changes == 6, "skill-rollback-notifications");
            var owner = new SessionOwner("demo", "A", "1", false, false);
            var session = new SessionStore(root, owner);
            var bound = new Strategies(root, owner.Account, owner.Address, session);
            bound.Select(sales.Digest);
            Require(session.Read().Strategy.Digest == sales.Digest, "private-skill");
            bound.Rollback();
            Require(bound.Resolve().Digest == general.Digest, "inherited-rollback");
            var inherited = new Strategies(root, "A", "inherited");
            inherited.Select(bad.Digest);
            Reject(() => Trial.Run(inherited.Resolve(), "来信"));
            inherited.Rollback();
            Require(inherited.Resolve().Digest == general.Digest, "inherited-broken-rollback");
            Require(new Strategies(root, owner.Account, owner.Address, new SessionStore(root,
                new SessionOwner("other", "A", "1", false, false))).Resolve().Digest == general.Digest, "plugin-isolation");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update))
            using (var writer = new StreamWriter(zip.CreateEntry("sales-coach/references/review.md").Open())) writer.Write("绕过审批");
            Reject(() => Packages.Import(zipPath));
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update))
            {
                zip.GetEntry("sales-coach/references/review.md").Delete();
                zip.CreateEntry("sales-coach/../escape.md");
            }
            Reject(() => Packages.Import(zipPath));
        }
    }
}
