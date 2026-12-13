using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace IMHelper.Context
{
    public static partial class Checks
    {
        public static IEnumerable<string> Run(string root, string project)
        {
            Directory.CreateDirectory(root);
            Local(root);
            yield return "T09-local";
            Formats(root);
            yield return "T09-formats";
            External(root);
            yield return "T09-Dify-mock";
            Skills(root, project);
            yield return "T12-skills";
#if IMHELPER_APP
            Desktop(root, project);
            yield return "T09-T12-desktop";
            PrivacyCases(root, project);
            yield return "T18-context";
            ManagedCases(root);
            yield return "R04-R14-managed-faq";
#endif
        }

        static void Require(bool valid, string code)
        {
            if (!valid) throw new Exception(code);
        }

        static void Reject(Action attempt)
        {
            try { attempt(); }
            catch (ContextError) { return; }
            throw new Exception("unexpected-acceptance");
        }

        static void Local(string root)
        {
            DateTime now = DateTime.UtcNow, expires = now.AddDays(2);
            var library = new Knowledge(root, "account", "A", () => now);
            int changes = 0;
            library.Changed += () => changes++;
            const string query = "周六开门吗";
            var parts = Documents.Answer(query, "九点开门");
            var draft = library.Draft("政策", "营业时间", "测试员", parts, expires, true);
            Require(library.Preview(draft, query).Hits.Length == 1 && library.List().Length == 0, "draft");
            var otherAccount = new Knowledge(root, "other", "A");
            Reject(() => otherAccount.Publish(draft));
            Reject(() => otherAccount.Preview(draft, query));
            library.Publish(draft);
            library.Bind("政策");
            library.Bind(null);
            Require(changes == 3, "publish-and-bind-notifications");
            var hit = library.Search("政策", query);
            Require(library.Recheck(hit, "九点开门", false) && !library.Recheck(hit, "九点开门", true) &&
                !library.Recheck(hit, "八点开门", false), "body");
            Require(new Knowledge(root, "account", "B").List().Length == 0 &&
                new Knowledge(root, "other", "A").List().Length == 0 && library.Search("其他", query).Hits.Length == 0, "isolation");
            Reject(() => library.Draft("政策", "重复", "测试员", parts, expires, true));
            var revision = library.Draft("政策", "营业时间", "测试员", Documents.Answer(query, "八点开门"), expires, true);
            library.Publish(revision);
            Reject(() => library.Publish(revision));
            Require(changes == 4, "no-notification-on-failure");
            Require(!library.Recheck(hit, "九点开门", false) && library.List().Single().Version == 2, "revision");
            hit = library.Search("政策", query);
            library.Publish(library.Draft("政策", "旧告示", "测试员", parts, expires, true));
            Require(!library.Recheck(hit, "八点开门", false), "conflict");
            library.Revoke(library.List().Last().Stamp, true);
            now = expires;
            Require(!library.Recheck(hit, "八点开门", false), "expiry");
            now = expires.AddHours(-1);
            library.Revoke(hit.Hits.Single().Stamp, false);
            Require(!library.Recheck(hit, "八点开门", false), "disable");
            library.Revoke(library.List().Single().Stamp, true);
            Require(changes == 8, "revoke-notifications");
            Require(library.List().Length == 0, "delete");
        }

        static void Formats(string root)
        {
            Reject(() => Documents.Split("   "));
            string path = Path.Combine(root, "test.md");
            File.WriteAllText(path, "# 营业时间\n九点开门");
            Require(Documents.Import(path).Single().Location.Contains("营业时间"), "md");
            path = Path.Combine(root, "test.docx");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
                writer.Write("<document xmlns='http://schemas.openxmlformats.org/wordprocessingml/2006/main'>" +
                    "<body><p><r><t>九点开门</t></r></p></body></document>");
            Require(Documents.Import(path).Single().Text == "九点开门", "docx");
            path = Path.Combine(root, "test.pdf");
            string content = "BT /F1 12 Tf 10 200 Td (Opening) Tj ET";
            var bodies = new[] { "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 400] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
                "<< /Length " + content.Length + " >>\nstream\n" + content + "\nendstream" };
            string pdf = "%PDF-1.4\n", xref = "xref\n0 6\n0000000000 65535 f \n";
            for (int index = 0; index < bodies.Length; index++)
            {
                xref += pdf.Length.ToString("D10") + " 00000 n \n";
                pdf += (index + 1) + " 0 obj\n" + bodies[index] + "\nendobj\n";
            }
            File.WriteAllText(path, pdf + xref + "trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n" + pdf.Length + "\n%%EOF\n", Encoding.ASCII);
            Require(Documents.Import(path).Any(part => part.Text.Contains("Opening")), "pdf");
        }
    }
}
