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
                var first = new Conversation("A") { Message = Templates.Examples[0] };
                var other = new Conversation("B");
                first.Generate();
                string original = first.Replies[0];
                first.Remember(original);
                first.Next(0);
                return original.Contains("明天下午三点") && first.Replies[0] != original &&
                    first.Replies[0] != first.Replies[1] && first.History.Count == 1 &&
                    other.History.Count == 0 && Templates.Important(Templates.Examples[1]) ? 0 : 1;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var window = new Sidebar()) Application.Run(window);
            return 0;
        }
    }
}
