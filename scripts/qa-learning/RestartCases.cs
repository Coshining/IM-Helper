using System;
using System.IO;
using System.Linq;

namespace IMHelper.Learning
{
    internal static partial class Probe
    {
        static Workflow Approved(string scope)
        {
            var flow = Open(scope);
            var samples = Batch(500);
            flow.Accept(samples, "synthetic-csv", samples.Card());
            return flow;
        }

        static bool Matches(Conversation[] file, int start, int count)
        {
            return file.Length == count && file.Select((row, offset) => row.messages.Length == 2 &&
                row.messages[0].role == "user" && row.messages[0].content == Question(start + offset) &&
                row.messages[1].role == "assistant" && row.messages[1].content == Answer(start + offset)).All(value => value);
        }

        static void SubmitCases()
        {
            var flow = Approved("cancel");
            var wire = new Transport();
            using (var api = wire.Client())
            {
                Check("T11.consent", Blocked(() => flow.Submit(api, false, 10, 30), "未获授权") &&
                    Blocked(() => flow.Submit(api, true, 10, 9), "超出") &&
                    Blocked(() => Open("preview").Submit(api, true, 10, 30), "50 条留出") && wire.Calls.Count == 0,
                    "requests=" + wire.Calls.Count);
                flow.Submit(api, true, 10, 30);
                Check("T11.upload", wire.Files.Count == 2 && Matches(wire.Files[0], 0, 400) && Matches(wire.Files[1], 400, 50)
                    && wire.Submitted.training_datasets.Single().file_id == "file-1" && wire.Submitted.validation_datasets.Single().file_id == "file-2"
                    && wire.Submitted.training_type == "sft" && flow.State.TaskId == "job-qa" && wire.Calls.Count == 3,
                    "sizes=" + String.Join("/", wire.Files.Select(file => file.Length)) + " job=" + flow.State.TaskId);
                wire.JobStatus = "QUEUING";
                flow.Query(api);
                Check("T11.queue", flow.State.Stage == "云端排队" && flow.State.Model == null, "remote=" + flow.State.Remote);
                wire.JobStatus = "RUNNING";
                flow.Query(api);
                flow.Cancel(api);
                Check("T11.cancel", flow.State.CancelRequested && flow.State.Stage == "取消待确认" &&
                    wire.Calls.Count(call => call.EndsWith("/cancel")) == 1, "ackOnly=true cancelPending=" + flow.State.CancelRequested);
            }
            var unknown = Approved("unknown");
            var lost = new Transport { LoseCreateReply = true };
            using (var api = lost.Client())
            {
                bool dropped = false;
                try { unknown.Submit(api, true, 10, 30); }
                catch (IOException error) { dropped = error.Message == "synthetic lost response"; }
                Check("T11.create-unknown", dropped && unknown.State.Pending == "授权创建训练" && unknown.State.TaskId == null
                    && lost.Calls.Count == 3, "files=" + lost.Files.Count + " lostReply=" + dropped);
            }
        }

        static void ResumeCases()
        {
            var flow = Open("cancel");
            var wire = new Transport();
            using (var api = wire.Client())
            {
                Check("T11.restart", flow.State.TaskId == "job-qa" && flow.State.CancelRequested && flow.State.Stage == "取消待确认"
                    && Blocked(() => flow.Submit(api, true, 10, 30), "不得重提") && Blocked(() => flow.Cancel(api), "取消一次")
                    && wire.Calls.Count == 0, "job=" + flow.State.TaskId + " replayRequests=" + wire.Calls.Count);
                flow.Query(api);
                bool waiting = flow.State.Stage == "取消待确认";
                wire.JobStatus = "CANCELING";
                flow.Query(api);
                waiting &= flow.State.Stage == "取消待确认";
                wire.JobStatus = "CANCELED";
                flow.Query(api);
                var final = Open("cancel").State;
                Check("T11.terminal", waiting && final.Stage == "已取消" && final.Reserved == 10 && final.Tokens == 321 && final.Actual == null
                    && wire.Calls.Count == 3 && wire.Calls.All(call => call == "GET /api/v1/fine-tunes/job-qa"),
                    "remote=" + final.Remote + " tokens=" + final.Tokens + " reserved=" + final.Reserved + " queries=" + wire.Calls.Count);
            }
            var unknown = Open("unknown");
            var repair = new Transport { WrongFile = true };
            using (var api = repair.Client())
            {
                Check("T11.repair-guard", Blocked(() => unknown.Submit(api, true, 10, 30), "不得重提") &&
                    Blocked(() => unknown.Query(api, "job-qa"), "文件与本批不一致") && unknown.State.TaskId == null && unknown.State.Pending != null,
                    "wrongFileStillPending=" + (unknown.State.Pending != null));
                repair.WrongFile = false;
                unknown.Query(api, "job-qa");
                Check("T11.recover", unknown.State.Pending == null && unknown.State.TaskId == "job-qa" && unknown.State.Remote == "RUNNING"
                    && repair.Calls.Count == 2 && repair.Calls.All(call => call == "GET /api/v1/fine-tunes/job-qa"),
                    "job=" + unknown.State.TaskId + " newPosts=" + repair.Calls.Count(call => call.StartsWith("POST")));
            }
        }
    }
}
