using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.Learning
{
    internal sealed class Transport : HttpMessageHandler
    {
        internal readonly List<string> Calls = new List<string>();
        internal readonly List<Conversation[]> Files = new List<Conversation[]>();
        internal string JobStatus = "RUNNING";
        internal bool LoseCreateReply { get; set; }
        internal bool WrongFile { get; set; }
        internal Tune Submitted { get; private set; }

        internal Bailian Client()
        {
            return new Bailian("synthetic-only", CancellationToken.None, this);
        }

        static T Decode<T>(string text)
        {
            using (var buffer = new MemoryStream(Encoding.UTF8.GetBytes(text)))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(buffer);
        }

        Response Serve(HttpRequestMessage request)
        {
            string call = request.Method.Method + " " + request.RequestUri.PathAndQuery;
            Calls.Add(call);
            switch (call)
            {
                case "POST /api/v1/files":
                    var form = (MultipartFormDataContent)request.Content;
                    var file = form.Single(part => part.Headers.ContentDisposition.FileName != null);
                    var rows = file.ReadAsStringAsync().Result.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    Files.Add(rows.Select(Decode<Conversation>).ToArray());
                    var uploaded = new Uploaded { file_id = "file-" + Files.Count };
                    return new Response { data = new Upload { uploaded_files = new[] { uploaded } } };
                case "POST /api/v1/fine-tunes":
                    Submitted = Decode<Tune>(request.Content.ReadAsStringAsync().Result);
                    if (LoseCreateReply) throw new IOException("synthetic lost response");
                    return new Response { output = new Output { job_id = "job-qa" } };
                case "GET /api/v1/fine-tunes/job-qa":
                    return new Response { output = new Output { job_id = "job-qa", model = "qwen3-8b", status = JobStatus,
                        usage = 321, finetuned_output = JobStatus == "SUCCEEDED" ? "model-qa" : null,
                        training_datasets = new[] { new Dataset(WrongFile ? "file-other" : "file-1") },
                        validation_datasets = new[] { new Dataset("file-2") } } };
                case "POST /api/v1/fine-tunes/job-qa/cancel":
                    return new Response { output = new Output { status = "success" } };
                default: throw new NotSupportedException("Unknown synthetic request");
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var response = Serve(request);
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Bailian.Json(response)) });
        }
    }
}
