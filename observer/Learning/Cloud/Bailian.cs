using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Collections.Generic;

namespace IMHelper.Learning
{
    public sealed class MessageBody
    {
        public string role { get; set; }
        public string content { get; set; }
        public MessageBody() { }
        internal MessageBody(string who, string text) { role = who; content = text; }
    }

    public sealed class Conversation
    {
        public MessageBody[] messages { get; set; }
    }

    public sealed class Dataset
    {
        public string data_source_type { get; set; }
        public string file_id { get; set; }
        public Dataset() { }
        internal Dataset(string file) { file_id = file; data_source_type = "file_id"; }
    }

    public sealed class Parameters
    {
        public int n_epochs { get; set; }
        public int batch_size { get; set; }
        public int max_length { get; set; }
    }

    public sealed class Tune
    {
        public string training_type { get; set; }
        public string model { get; set; }
        public Dataset[] training_datasets { get; set; }
        public Dataset[] validation_datasets { get; set; }
        public Parameters hyper_parameters { get; set; }
    }

    public sealed class Deployment
    {
        public string charge_type { get; set; }
        public string model_name { get; set; }
        public string plan { get; set; }
        public string name { get; set; }
        public string template_id { get; set; }
        public int capacity { get; set; }
    }

    public sealed class Generation
    {
        public string model { get; set; }
        public Conversation input { get; set; }
        public GenerationOptions parameters { get; set; }
    }

    public sealed class GenerationOptions
    {
        public string result_format { get; set; }
        public bool enable_thinking { get; set; }
        public int max_tokens { get; set; }
    }

    public sealed class Upload { public Uploaded[] uploaded_files { get; set; } }
    public sealed class Uploaded { public string file_id { get; set; } }
    public sealed class Choice { public MessageBody message { get; set; } }
    public sealed class Tokens { public long total_tokens { get; set; } }
    public sealed class Response
    {
        public Upload data { get; set; }
        public Output output { get; set; }
        public Tokens usage { get; set; }
        public string code { get; set; }
    }
    public sealed class Output
    {
        public string status { get; set; }
        public string job_id { get; set; }
        public string finetuned_output { get; set; }
        public Dataset[] training_datasets { get; set; }
        public Dataset[] validation_datasets { get; set; }
        public string deployed_model { get; set; }
        public string model_name { get; set; }
        public string model { get; set; }
        public long? usage { get; set; }
        public Choice[] choices { get; set; }
    }

    internal sealed class Bailian : IDisposable
    {
        internal const string BaseModel = "qwen3-8b";
        readonly HttpClient client;
        readonly CancellationToken stop;

        internal Bailian(string key, CancellationToken token, HttpMessageHandler transport = null)
        {
            if (String.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("请提供本次操作的北京 API Key。");
            client = new HttpClient(transport ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            client.BaseAddress = new Uri("https://dashscope.aliyuncs.com/api/v1/");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
            client.Timeout = TimeSpan.FromSeconds(45);
            client.MaxResponseContentBufferSize = 2 * 1024 * 1024;
            stop = token;
        }

        internal static string Id(string id)
        {
            if (id == null || !Regex.IsMatch(id, @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,199}\z"))
                throw new InvalidDataException("无效资源编号");
            return id;
        }

        internal static byte[] Json<T>(T value)
        {
            using (var buffer = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(buffer, value);
                return buffer.ToArray();
            }
        }

        Response Send(HttpMethod method, string path, HttpContent body = null)
        {
            using (var request = new HttpRequestMessage(method, path) { Content = body })
            using (var result = client.SendAsync(request, stop).GetAwaiter().GetResult())
            {
                if (!result.IsSuccessStatusCode) throw new InvalidOperationException("百炼 HTTP " + (int)result.StatusCode + "，请到控制台核实权限、任务及费用。");
                using (var stream = result.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                {
                    var response = (Response)new DataContractJsonSerializer(typeof(Response)).ReadObject(stream);
                    if (response == null || !String.IsNullOrEmpty(response.code)) throw new InvalidDataException();
                    return response;
                }
            }
        }

        Response Post<T>(string path, T value)
        {
            var body = new ByteArrayContent(Json(value));
            body.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return Send(HttpMethod.Post, path, body);
        }

        internal string UploadSet(IEnumerable<Sample> items, string set)
        {
            if (set != Samples.Train && set != Samples.Validation) throw new InvalidOperationException("仅允许训练和验证集。");
            var rows = items.ToArray();
            if (rows.Any(item => !Privacy.Reviewed(item.Input) || !Privacy.Reviewed(item.Reply)))
                throw new InvalidOperationException("样本未通过出机复核，请重新脱敏并批准。");
            using (var data = new MemoryStream())
            using (var form = new MultipartFormDataContent())
            {
                foreach (var item in rows.Where(item => item.Set == set))
                {
                    var line = Json(new Conversation { messages = new[] { new MessageBody("user", item.Input), new MessageBody("assistant", item.Reply) } });
                    data.Write(line, 0, line.Length); data.WriteByte(10);
                }
                if (data.Length == 0 || data.Length > 300000000) throw new InvalidOperationException("无数据或文件超过 300 MB。");
                data.Position = 0;
                form.Add(new StringContent("fine-tune"), "purpose");
                form.Add(new StreamContent(data), "files", Guid.NewGuid().ToString("N") + ".jsonl");
                return Id(Send(HttpMethod.Post, "files", form).data.uploaded_files.Single().file_id);
            }
        }

        internal Output Train(string train, string validation)
        {
            return Post("fine-tunes", new Tune { model = BaseModel, training_type = "sft",
                training_datasets = new[] { new Dataset(Id(train)) }, validation_datasets = new[] { new Dataset(Id(validation)) },
                hyper_parameters = new Parameters { n_epochs = 1, batch_size = 32, max_length = 8192 } }).output;
        }

        internal Output Job(string job) { return Send(HttpMethod.Get, "fine-tunes/" + Id(job)).output; }
        internal void Cancel(string job)
        {
            if (Send(HttpMethod.Post, "fine-tunes/" + Id(job) + "/cancel").output.status != "success") throw new InvalidDataException();
        }

        internal Output Deploy(string model, string template, int capacity)
        {
            return Post("deployments", new Deployment { model_name = Id(model), plan = "mu", charge_type = "post_paid", template_id = Id(template),
                capacity = capacity, name = "im" + Guid.NewGuid().ToString("N").Substring(0,12) }).output;
        }

        internal Output Service(string id) { return Send(HttpMethod.Get, "deployments/" + Id(id)).output; }
        internal Output Stop(string id) { return Send(HttpMethod.Post, "deployments/" + Id(id) + "/stop").output; }

        internal string Infer(string model, string input, string style, out long tokens)
        {
            if (!Privacy.Reviewed(input) || (style != null && !Privacy.Reviewed(style)))
                throw new InvalidOperationException("来信或风格卡未通过出机复核。");
            var messages = new List<MessageBody>();
            if (!String.IsNullOrEmpty(style)) messages.Add(new MessageBody("system", style));
            messages.Add(new MessageBody("user", input));
            var result = Post("services/aigc/text-generation/generation", new Generation { model = Id(model),
                input = new Conversation { messages = messages.ToArray() },
                parameters = new GenerationOptions { result_format = "message", enable_thinking = false, max_tokens = 256 } });
            var answer = result.output.choices.First().message;
            if (answer.role != "assistant" || String.IsNullOrWhiteSpace(answer.content)) throw new InvalidDataException();
            tokens = result.usage == null ? 0 : result.usage.total_tokens;
            return answer.content;
        }

        public void Dispose() { client.Dispose(); }
    }
}
