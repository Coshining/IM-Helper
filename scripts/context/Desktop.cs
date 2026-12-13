#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.App;
using IMHelper.Replies;

namespace IMHelper.Context
{
    public static partial class Checks
    {
        static void Desktop(string root, string project)
        {
            using (var stop = new CancellationTokenSource())
            {
                var scope = new DesktopScope("demo", "store", false, false, stop.Token);
                var turn = new DesktopTurn(scope, IntPtr.Zero, 1, null, stop.Token, false) {
                    Identity = new VerifiedIdentity("mock", "demo", "store", false, "", 1, 1, 1, stop.Token, () => true) };
                var source = new ContextBridge(root);
                var modules = new DesktopModules();
                int notices = 0;
                modules.ContextInvalidated += affected => {
                    Require(affected == scope, "invalidation-scope");
                    notices++;
                };
                var knowledge = source.EditKnowledge(scope, modules.InvalidateContext);
                var strategies = source.EditStrategies(scope, modules.InvalidateContext);
                var context = new ReplyContext { Messages = new[] { new ReplyMessage(true, "周六开门吗？") } };
                knowledge.Publish(knowledge.Draft("政策", "门店", "测试员", Documents.Answer("周六开门吗", "九点"), DateTime.UtcNow.AddHours(1), false));
                source.Supply(turn, context);
                Require(context.Evidence == null && context.Skill == null, "not-bound");
                knowledge.Bind("政策");
                var general = Packages.Import(Path.Combine(project, "skills", "general-reply"));
                strategies.Install(general); strategies.Select(general.Digest);
                source.Supply(turn, context);
                Require(context.Evidence.Single().Name == "门店" && context.Skill == general.Body && source.Current(turn), "supplied");
                using (var page = new LibraryPage(scope, knowledge)) Require(page.Controls.Count > 4, "library-page");
                using (var page = new SkillPage(scope, strategies)) Require(page.Controls.Count > 4, "skill-page");
                using (var page = new DifyPage(scope, new Dify(root, scope.Account, scope.Contact, () => new Mock())))
                    Require(page.Controls.Count > 4, "dify-page");
                strategies.Select("");
                Require(notices == 4, "desktop-skill-notice");
                Require(!source.Current(turn), "disabled-skill");
                strategies.Rollback();
                Require(!source.Current(turn), "rollback-no-revival");
                source.Supply(turn, context);
                knowledge.Bind(null); knowledge.Bind("政策");
                Require(!source.Current(turn), "rebind-no-revival");
                source.Supply(turn, context);
                knowledge.Revoke(knowledge.List().Single().Stamp, true);
                Require(notices == 8, "desktop-document-notice");
                Require(!source.Current(turn), "deleted-source");
                Reject(() => source.Supply(turn, context));
                stop.Cancel(); Require(!source.Current(turn), "cancelled");
            }
        }
    }
}
#endif
