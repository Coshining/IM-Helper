using System;

internal static class StateChecks
{
    internal static void Require(bool valid, string code)
    {
        if (valid) return;
        Audit.Write("check_failed=" + code);
        throw new InvalidOperationException();
    }

    internal static void Run()
    {
        var first = Timeline.ForControlledSample();
        var second = Timeline.ForControlledSample();
        var own = new Bubble(true, "同文");
        var incoming = new Bubble(false, "同文");
        var pair = new Snapshot("甲", own, own);
        first.Accept(0, new Snapshot("甲", own));
        second.Accept(0, pair);
        Require(first.Baseline && second.Added == 0 && second.Current.Rows.Length == 2, "baseline");
        first.Accept(0, pair);
        Require(first.Added == 1, "duplicate_append");
        first.Accept(0, pair);
        Require(first.Added == 0, "rescan");
        first.Accept(0, new Snapshot("甲", own, incoming));
        Require(first.Added == 1, "shift_direction");
        first.Accept(0, new Snapshot("乙", incoming));
        Require(first.Baseline && first.Added == 0 && first.Current.Rows.Length == 1, "switch");
        Require(!first.Accept(0, pair) && first.Current.Title == "乙", "late");
        Require(second.Current == pair && second.Generation == 0, "isolation");
        first.Reset();
        Require(first.Current == null && !first.Accept(1, pair), "closed");
        first.Accept(first.Generation, pair);
        Require(first.Baseline && first.Added == 0, "restore");
        first.Accept(first.Generation, new Snapshot("甲", incoming));
        Require(first.Baseline && first.Added == 0, "discontinuity");
        Require(!first.Accept(first.Generation, new Snapshot("")) && first.Current == null, "blank");
        Require(Weixin.Classify("mmui::SNSWindow", "微信") == Kind.Unknown, "reject_feed");
        Require(Weixin.Classify("Qt51514QWindowIcon", "朋友圈") == Kind.Unknown, "reject_qt_feed");
        Require(Weixin.Classify("mmui::ChatSingleWindow", "甲") == Kind.Chat, "chat");
        Require(Weixin.Classify("mmui::MainWindow", "微信") == Kind.Main, "main");
        Audit.Write("state checks=15 passed");
    }
}
