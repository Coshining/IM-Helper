using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace IMHelper.Context
{
    internal sealed class ContextError : Exception
    {
        internal ContextError(string reason) : base(reason) { }
    }

    internal static class Input
    {
        internal static string Required(string value, int limit = 128)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > limit || value.Any(char.IsControl))
                throw new ContextError("请填写有效的单行文本，长度上限 " + limit + " 字。");
            return value;
        }

        internal static string Hash(string value)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }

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

    internal sealed class Store<T> where T : class, new()
    {
        readonly string file, mutex;
        readonly byte[] entropy;
        readonly object gate = new object();
        byte[] ephemeral;

        readonly Func<T> create;

        internal Store(string root, string account, Func<T> create = null)
        {
            this.create = create ?? (() => new T());
            string key = Input.Hash(typeof(T).FullName + "\0" + Input.Required(account, 256));
            if (root == null) return;
            file = Path.Combine(root, key + ".vault");
            mutex = "Local\\IMHelperContext" + key;
            entropy = Encoding.ASCII.GetBytes(key);
        }

        internal TResult Read<TResult>(Func<T, TResult> inspect)
        {
            return Access(inspect, false);
        }

        internal void Update(Action<T> change)
        {
            Access(state => { change(state); return true; }, true);
        }

        internal TResult Access<TResult>(Func<T, TResult> action, bool write)
        {
            if (file == null)
                lock (gate)
                {
                    var state = ephemeral == null ? create() : Input.Decode<T>(ephemeral);
                    TResult result = action(state);
                    if (write) ephemeral = Input.Encode(state);
                    return result;
                }
            using (var handle = new Mutex(false, mutex))
            {
                try { if (!handle.WaitOne(2500)) throw new ContextError("资料正在使用，请稍后重试。"); }
                catch (AbandonedMutexException) { }
                try
                {
                    T state;
                    try { state = Input.Decode<T>(ProtectedData.Unprotect(File.ReadAllBytes(file), entropy, DataProtectionScope.CurrentUser)); }
                    catch (FileNotFoundException) { state = create(); }
                    catch (DirectoryNotFoundException) { state = create(); }
                    TResult result = action(state);
                    if (write) Save(state);
                    return result;
                }
                finally { handle.ReleaseMutex(); }
            }
        }

        void Save(T state)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var bytes = Input.Encode(state);
            if (bytes.Length > 16 * 1024 * 1024) throw new ContextError("本地库容量已满，请先清理资料。");
            string temp = file + ".new";
            try
            {
                File.WriteAllBytes(temp, ProtectedData.Protect(bytes, entropy, DataProtectionScope.CurrentUser));
                if (!File.Exists(file)) { File.Move(temp, file); return; }
                for (int retry = 0; ; retry++)
                {
                    try { File.Replace(temp, file, null); return; }
                    catch (IOException error)
                    {
                        int code = error.HResult & 65535;
                        if (retry >= 3 || (code != 32 && code != 1175)) throw;
                        Thread.Sleep(25 * (retry + 1));
                    }
                }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
