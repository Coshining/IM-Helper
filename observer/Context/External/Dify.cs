using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.Context
{
    [Serializable]
    internal sealed class DifySettings
    {
        internal string Endpoint, Key, Revision, Contact;
        internal readonly string Dataset, Region, Retention;
        internal readonly decimal Estimate, DailyLimit;

        internal DifySettings(string endpoint, string dataset, string region, string retention,
            string key, decimal estimate, decimal dailyLimit)
        {
            Endpoint = endpoint; Dataset = dataset; Region = region; Retention = retention;
            Key = key; Estimate = estimate; DailyLimit = dailyLimit;
        }
    }

    [Serializable]
    internal sealed class DifyState
    {
        internal List<DifySettings> Connections = new List<DifySettings>();
        internal decimal Reserved;
        internal long Day;
    }

    internal sealed class Dify
    {
        readonly Store<DifyState> store;
        readonly string account, contact;
        readonly Func<HttpMessageHandler> create;

        internal Dify(string root, string account, string contact, Func<HttpMessageHandler> transport = null)
        {
            store = new Store<DifyState>(root, account);
            this.account = account;
            this.contact = Input.Required(contact, 256);
            create = transport ?? (() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        }

        internal void Save(DifySettings item)
        {
            Uri uri;
            if (!Uri.TryCreate(Input.Required(item.Endpoint, 512), UriKind.Absolute, out uri) || uri.Scheme != "https" ||
                uri.Query != "" || uri.Fragment != "" || uri.UserInfo != "" || !uri.AbsolutePath.TrimEnd('/').EndsWith("/v1", StringComparison.Ordinal) ||
                !Regex.IsMatch(Input.Required(item.Dataset), @"^[a-zA-Z0-9_-]+$") || item.Estimate < 0 || item.DailyLimit < 0)
                throw new ContextError("请核对 HTTPS 服务地址（以 /v1 结尾）、知识库 ID 及费用上限。");
            Input.Required(item.Region); Input.Required(item.Retention, 256);
            if (!Regex.IsMatch(Input.Required(item.Key, 512), @"^[!-~]+$")) throw new ContextError("访问凭据格式无效。");
            item.Endpoint = uri.AbsoluteUri.TrimEnd('/');
            item.Revision = Guid.NewGuid().ToString("N"); item.Contact = contact;
            store.Update(state => { state.Connections.RemoveAll(entry => entry.Contact == contact); state.Connections.Add(item); });
        }

        internal void Remove() { store.Update(state => state.Connections.RemoveAll(entry => entry.Contact == contact)); }

        internal DifySettings Settings()
        {
            var settings = store.Read(state => state.Connections.SingleOrDefault(entry => entry.Contact == contact));
            if (settings != null) settings.Key = null;
            return settings;
        }

        internal async Task<Findings> RetrieveAsync(string query, Func<string, bool> consent, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            var item = store.Read(state => state.Connections.SingleOrDefault(entry => entry.Contact == contact));
            if (item == null) throw new ContextError("当前会话未配置 Dify。");
            query = Input.Required(query, 40).Normalize(NormalizationForm.FormKC);
            if (!Regex.IsMatch(query, @"^[一-龥a-zA-Z0-9 ?]+$") || Regex.IsMatch(query,
                @"验证码|密码|身份证|账号|密钥|地址|手机|电话|订单|微信|姓名|画像|住址|[0-9](?: *[0-9]){4}|token|secret|password", RegexOptions.IgnoreCase) ||
                new[] { account, contact, item.Key }.Any(term => query.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
                throw new ContextError("仅允许不含身份、联系方式或敏感内容的短关键词。");
            string url = item.Endpoint + "/datasets/" + item.Dataset + "/retrieve";
            if (consent == null || !consent("Dify 知识检索 · " + item.Region + "\r\n" + url + "\r\n保留说明：" + item.Retention +
                "\r\n仅发送短句：" + query + "\r\n预计 ¥" + item.Estimate + "，日限额 ¥" + item.DailyLimit +
                "，实际费用以服务方账单为准。\r\n已核对无私人信息，授权本次检索？")) throw new ContextError("未授权，本次未出机。");
            stop.ThrowIfCancellationRequested();
            store.Update(state => {
                if (!state.Connections.Any(entry => entry.Revision == item.Revision)) throw new ContextError("连接已变更，请重新确认。");
                long today = DateTime.Today.Ticks;
                if (state.Day < today) { state.Day = today; state.Reserved = 0; }
                if (state.Reserved + item.Estimate > item.DailyLimit) throw new ContextError("本账号今日检索预算不足。");
                state.Reserved += item.Estimate;
            });
            try
            {
                using (var client = new HttpClient(create()) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 512000 })
                using (var request = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", item.Key);
                    request.Content = new ByteArrayContent(Input.Encode(new Request { Query = query }));
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                    using (var response = await client.SendAsync(request, stop).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode) throw new ContextError("Dify 检索失败，HTTP " + (int)response.StatusCode);
                        var data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        stop.ThrowIfCancellationRequested();
                        var current = Settings();
                        if (current == null || current.Revision != item.Revision) throw new ContextError("连接已撤销，结果作废。");
                        return Parse(item, query, data);
                    }
                }
            }
            catch (OperationCanceledException) { stop.ThrowIfCancellationRequested(); throw new ContextError("Dify 超时，未改查其他库。"); }
            catch (HttpRequestException) { throw new ContextError("Dify 无法连接或响应过大，未改查其他库。"); }
            catch (SerializationException) { throw new ContextError("Dify 响应格式无效。"); }
        }

        static Findings Parse(DifySettings item, string query, byte[] data)
        {
            var response = Input.Decode<Response>(data);
            if (response == null || response.Records == null) throw new ContextError("Dify 响应缺少记录。");
            var hits = new List<Citation>();
            foreach (var row in response.Records)
            {
                var chunk = row == null ? null : row.Segment;
                if (chunk == null || chunk.Document == null || chunk.Enabled == false ||
                    (chunk.Status != null && chunk.Status != "completed") || string.IsNullOrWhiteSpace(chunk.Content) ||
                    chunk.Content.Length > 4096 || chunk.Content.Contains(item.Key)) continue;
                hits.Add(new Citation(Input.Required(chunk.Document.Name, 256), "检索于 " + DateTimeOffset.Now.ToString("u"),
                    item.Dataset + " / " + Input.Required(chunk.Id), chunk.Content, item.Revision));
                if (hits.Count == 5) break;
            }
            return new Findings(item.Dataset, query, hits.Count == 0 ? "连接成功，未命中可用片段。" :
                "外部片段无可核验版本，仅限人工参考。", hits.ToArray());
        }

        [DataContract] sealed class Request { [DataMember(Name = "query")] public string Query { get; set; } }
        [DataContract] sealed class Response { [DataMember(Name = "records")] public Record[] Records { get; set; } }
        [DataContract] sealed class Record { [DataMember(Name = "segment")] public Segment Segment { get; set; } }
        [DataContract] sealed class Document { [DataMember(Name = "name")] public string Name { get; set; } }
        [DataContract] sealed class Segment
        {
            [DataMember(Name = "id")] public string Id { get; set; }
            [DataMember(Name = "document")] public Document Document { get; set; }
            [DataMember(Name = "content")] public string Content { get; set; }
            [DataMember(Name = "enabled")] public bool? Enabled { get; set; }
            [DataMember(Name = "status")] public string Status { get; set; }
        }
    }
}
