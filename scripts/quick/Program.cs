using System;
using System.Windows.Forms;

namespace Quick
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length != 0)
            {
                if (args.Length != 1 || args[0] != "--smoke") return 2;
                var first = new Conversation("A") { Message = "明天下午三点开会吗？", Notes = "仅 A" };
                var other = new Conversation("B");
                first.Generate();
                string original = first.Replies[0];
                first.Remember(original);
                first.Next(0);
                for (int index = 1; index <= 3; index++)
                {
                    first.Message = "问题" + index;
                    first.Remember("答复" + index);
                }
                string recent = first.RecentHistory();
                return original.Contains("明天下午三点") && first.Replies[0] != original &&
                    first.Replies[0] != first.Replies[1] && !recent.Contains("明天") &&
                    recent.Contains("来信：问题1") && recent.Contains("已复制草稿（不代表已发送）：答复3") &&
                    other.RecentHistory() == "" && other.Notes == "" && Templates.Important("签合同") ? 0 : 1;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var window = new Sidebar()) Application.Run(window);
            return 0;
        }
    }
}
