using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Xml.Linq;
using System.Xml;
using System.Runtime.Serialization.Json;

namespace IMHelper.Learning
{
    internal sealed class MockCloud : HttpMessageHandler
    {
        internal int Created, Uploaded, Generated, Deployments;
        internal string Status = "RUNNING", Service = "RUNNING", Forbidden = "forbidden";
        internal bool Disconnect { get; set; }
        internal bool DropStop { get; set; }
        internal bool QueryDenied { get; set; }
        internal string DeploymentOwner = "custom";
        internal int Stops, Cancels;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri.Host != "dashscope.aliyuncs.com" || request.Headers.Authorization.Parameter != "mock") throw new Exception();
            string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (body.Contains(Forbidden)) throw new Exception();
            string result;
            switch (request.Method + " " + request.RequestUri.AbsolutePath)
            {
                case "POST /api/v1/files":
                    if (!body.Contains("fine-tune") || !body.Contains(".jsonl") || !body.Contains("\"role\":\"assistant\"") || body.Contains("Origin")) throw new Exception();
                    result = "{\"data\":{\"uploaded_files\":[{\"file_id\":\"file" + ++Uploaded + "\"}]}}"; break;
                case "POST /api/v1/fine-tunes":
                    using (var reader = JsonReaderWriterFactory.CreateJsonReader(System.Text.Encoding.UTF8.GetBytes(body), new XmlDictionaryReaderQuotas()))
                    {
                        var root = XElement.Load(reader);
                        if (root.Element("training_datasets") == null || root.Element("validation_datasets") == null ||
                            (string)root.Element("training_type") != "sft" || (int)root.Element("hyper_parameters").Element("batch_size") != 32) throw new Exception();
                    }
                    Created++;
                    if (Disconnect) throw new HttpRequestException();
                    result = "{\"output\":{\"job_id\":\"ft-1\",\"status\":\"PENDING\"}}"; break;
                case "GET /api/v1/fine-tunes/ft-1":
                    result = "{\"output\":{\"job_id\":\"ft-1\",\"status\":\"" + Status + "\",\"model\":\"qwen3-8b\",\"finetuned_output\":\"custom\",\"usage\":1000}}"; break;
                case "POST /api/v1/fine-tunes/ft-1/cancel": Cancels++; result = "{\"output\":{\"status\":\"success\"}}"; break;
                case "POST /api/v1/deployments":
                    if (!body.Contains("\"plan\":\"mu\"") || !body.Contains("template_id")) throw new Exception();
                    Deployments++;
                    result = "{\"output\":{\"deployed_model\":\"mu-demo\",\"status\":\"PENDING\"}}"; break;
                case "GET /api/v1/deployments/mu-demo":
                    if (QueryDenied) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                    result = "{\"output\":{\"deployed_model\":\"mu-demo\",\"model_name\":\"" + DeploymentOwner + "\",\"status\":\"" + Service + "\"}}"; break;
                case "POST /api/v1/deployments/mu-demo/stop":
                    Stops++;
                    if (DropStop) throw new HttpRequestException();
                    result = "{\"output\":{\"status\":\"STOPPING\"}}"; break;
                case "POST /api/v1/services/aigc/text-generation/generation":
                    Generated++;
                    string answer = body.Contains("mu-demo") ? "tuned" : body.Contains("system") ? "styled" : "base";
                    result = "{\"output\":{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"" + answer + "\"}}]},\"usage\":{\"total_tokens\":33}}"; break;
                default: throw new Exception();
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(result) };
        }
    }

    internal static partial class Checks
    {
        static void Protocol()
        {
            var data = new Samples(Review(10), Rules);
            var mock = new MockCloud { Forbidden = data.Items.Last().Input };
            using (var cloud = new Bailian("mock", CancellationToken.None, mock))
            {
                string first = cloud.UploadSet(data.Items, Samples.Train);
                string second = cloud.UploadSet(data.Items, Samples.Validation);
                var job = cloud.Train(first, second);
                Check(first == "file1" && second == "file2" && cloud.Job(job.job_id).usage == 1000, "T11 mock multipart, holdout isolation, SFT and query");
                cloud.Cancel(job.job_id);
                string id = cloud.Deploy("custom", "MU1", 1).deployed_model;
                long tokens;
                Check(cloud.Service(id).status == "RUNNING" && cloud.Infer(id, "test", null, out tokens) == "tuned" && tokens == 33 &&
                    cloud.Stop(id).status == "STOPPING", "T11 mock cancel, MU, inference, stop");
            }
        }
    }
}
