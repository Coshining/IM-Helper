using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IMHelper.Replies
{
    public sealed class ReplySettings
    {
        public string Provider { get; set; }
        public string Region { get; set; }
        public string Retention { get; set; }
        public string Endpoint { get; set; }
        public string Model { get; set; }
        public decimal InputYuanPerMillion { get; set; }
        public decimal OutputYuanPerMillion { get; set; }
        public decimal? DailyLimitYuan { get; set; }
        public decimal? MonthlyLimitYuan { get; set; }
        public int MaxOutputTokens { get; set; }
        public int TimeoutMilliseconds { get; set; }

        public ReplySettings()
        {
            MaxOutputTokens = 1024;
            TimeoutMilliseconds = 15000;
        }

        internal ReplySettings Validated()
        {
            Uri uri;
            if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
                uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "" || Endpoint.Contains("\\") ||
                !Regex.IsMatch(Model ?? "", @"\A[A-Za-z0-9_.:/-]{1,160}\z") ||
                new[] { Provider, Region, Retention }.Any(text => string.IsNullOrWhiteSpace(text) ||
                    text.Length > 1024 || text.Any(char.IsControl)))
                throw new ArgumentException("请核对 HTTPS 地址、服务商、模型、地域和保留说明");
            if (InputYuanPerMillion < 0.000001m || OutputYuanPerMillion < 0.000001m ||
                InputYuanPerMillion > 1000000 || OutputYuanPerMillion > 1000000 ||
                (DailyLimitYuan == null && MonthlyLimitYuan == null) || DailyLimitYuan < 0 || MonthlyLimitYuan < 0 ||
                MaxOutputTokens < 128 || MaxOutputTokens > 8192 || TimeoutMilliseconds < 100 || TimeoutMilliseconds > 15000)
                throw new ArgumentException("请设置有效单价、日或月限额、输出上限和超时");
            var copy = (ReplySettings)MemberwiseClone();
            string url = uri.AbsoluteUri.TrimEnd('/');
            if (uri.AbsolutePath.Trim('/') == "") url += "/v1";
            copy.Endpoint = url.EndsWith("/chat/completions", StringComparison.Ordinal) ? url : url + "/chat/completions";
            return copy;
        }

        internal decimal Price(int input, int output)
        {
            return (input * InputYuanPerMillion + output * OutputYuanPerMillion) / 1000000m;
        }
    }

    internal static class ReplyJson
    {
        internal static byte[] Encode<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                return stream.ToArray();
            }
        }

        internal static T Decode<T>(byte[] bytes)
        {
            using (var stream = new MemoryStream(bytes))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }
    }

    public sealed class ReplyStore
    {
        [System.Runtime.Serialization.DataContract]
        internal sealed class State
        {
            [System.Runtime.Serialization.DataMember] public ReplySettings Settings { get; set; }
            [System.Runtime.Serialization.DataMember] public string Token { get; set; }
            [System.Runtime.Serialization.DataMember] public Guid Revision { get; set; }
            [System.Runtime.Serialization.DataMember] public ReplyUsage Usage { get; set; }
            internal CancellationToken Revoked { get; set; }
        }

        private static readonly Dictionary<Guid, CancellationTokenSource> Connections = new Dictionary<Guid, CancellationTokenSource>();
        private readonly byte[] entropy;
        private readonly string path;
        private readonly string mutexName;

        public ReplyStore(string directory, string accountScope)
        {
            if (string.IsNullOrWhiteSpace(accountScope)) throw new ArgumentException("缺少账号范围");
            using (var hash = SHA256.Create())
                entropy = hash.ComputeHash(Encoding.UTF8.GetBytes("IMHelper.Replies.v1:" + accountScope));
            string name = BitConverter.ToString(entropy).Replace("-", "");
            path = Path.Combine(Path.GetFullPath(directory), name + ".dat");
            mutexName = @"Local\IMHelper.Replies." + name;
        }

        public ReplySettings Settings { get { return Read().Settings; } }
        public ReplyUsage Usage { get { return ReplyUsage.Current(Read()); } }

        public void ClearConfiguration()
        {
            Update(state => {
                state.Settings = null;
                state.Token = null;
                state.Revision = Guid.NewGuid();
            });
        }

        public void Configure(ReplySettings settings, string apiKey)
        {
            if (settings == null || string.IsNullOrEmpty(apiKey) || apiKey.Length > 4096 ||
                apiKey.Any(symbol => symbol < 33 || symbol > 126)) throw new ArgumentException("配置或密钥无效");
            var valid = settings.Validated();
            Update(state => {
                state.Settings = valid;
                state.Token = apiKey;
                state.Revision = Guid.NewGuid();
            });
        }

        internal State Read() { return Access(null); }
        internal State ForPreview() { return Access(null, true); }
        internal void Update(Action<State> change) { Access(change); }

        private State Access(Action<State> change, bool watch = false)
        {
            CancellationTokenSource previous = null;
            using (var mutex = new Mutex(false, mutexName))
            {
                try { if (!mutex.WaitOne(3000)) throw new IOException("配置忙"); }
                catch (AbandonedMutexException) { }
                try
                {
                    var state = Load();
                    var revision = state.Revision;
                    if (watch && state.Settings != null)
                    {
                        lock (Connections)
                        {
                            CancellationTokenSource source;
                            if (!Connections.TryGetValue(revision, out source))
                                Connections.Add(revision, source = new CancellationTokenSource());
                            state.Revoked = source.Token;
                        }
                    }
                    if (change != null)
                    {
                        change(state);
                        if (state.Revision != revision)
                        {
                            lock (Connections)
                            {
                                if (Connections.TryGetValue(revision, out previous)) Connections.Remove(revision);
                            }
                        }
                        Save(state);
                    }
                    return state;
                }
                finally
                {
                    mutex.ReleaseMutex();
                    if (previous != null)
                    {
                        try { previous.Cancel(); }
                        catch (AggregateException) { }
                    }
                }
            }
        }

        private State Load()
        {
            byte[] encrypted;
            try { encrypted = File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return new State(); }
            catch (DirectoryNotFoundException) { return new State(); }
            var bytes = ProtectedData.Unprotect(encrypted, entropy, DataProtectionScope.CurrentUser);
            try { return ReplyJson.Decode<State>(bytes); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        private void Save(State state)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var bytes = ReplyJson.Encode(state);
            string temp = path + ".tmp";
            try
            {
                File.WriteAllBytes(temp, ProtectedData.Protect(bytes, entropy, DataProtectionScope.CurrentUser));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                Array.Clear(bytes, 0, bytes.Length);
                File.Delete(temp);
            }
        }
    }
}
