using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.Context
{
    public static partial class Checks
    {
        sealed class Mock : HttpMessageHandler
        {
            internal int Calls;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
            {
                Require(request.Method == HttpMethod.Post && request.RequestUri.AbsoluteUri == "https://synthetic.invalid/v1/datasets/test/retrieve" &&
                    request.Headers.Authorization.ToString() == "Bearer fake-test" &&
                    await request.Content.ReadAsStringAsync() == "{\"query\":\"opening\"}", "request");
                Calls++;
                if (Calls == 2) throw new HttpRequestException();
                if (Calls == 3) throw new TaskCanceledException();
                string result = Calls == 4 ? "{\"records\":[]}" :
                    "{\"records\":[{\"segment\":{\"id\":\"1\",\"content\":\"9am\",\"document\":{\"name\":\"store\"}}}]}";
                return new HttpResponseMessage { Content = new StringContent(result) };
            }
        }

        static void External(string root)
        {
            var mock = new Mock();
            var connector = new Dify(root, "account", "contact", () => mock);
            connector.Save(new DifySettings { Endpoint = "https://synthetic.invalid/v1", Dataset = "test", Region = "测试",
                Retention = "不保留", Key = "fake-test", DailyLimit = 4, Estimate = 1 });
            Require(connector.Settings().Key == null && new Dify(root, "account", "other", () => mock).Settings() == null, "scope");
            Func<string, bool, Findings> run = (query, accept) => connector.RetrieveAsync(query,
                preview => accept && preview.Contains(query) && !preview.Contains("fake-test"), CancellationToken.None).GetAwaiter().GetResult();
            Reject(() => run("opening", false));
            Reject(() => run("密码", true));
            Require(mock.Calls == 0, "denied");
            var result = run("opening", true);
            Require(!result.Eligible && result.Hits.Single().Quote == "9am", "external-hit");
            Reject(() => run("opening", true));
            Reject(() => run("opening", true));
            Require(run("opening", true).Hits.Length == 0, "miss");
            Reject(() => run("opening", true));
            Require(mock.Calls == 4, "budget");
            connector.Remove();
            Reject(() => run("opening", true));
        }
    }
}
