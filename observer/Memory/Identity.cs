using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace IMHelper.Memory
{
    public enum ChatKind { Direct, Group }
    public enum IdentityState { NeedsConfirmation, Stable, UserConfirmed }

    public sealed class WindowRef
    {
        public readonly string Instance, ProcessBatch;
        public readonly long Handle;

        public WindowRef(string instance, string processBatch, long handle)
        {
            Instance = Require.Text(instance);
            ProcessBatch = Require.Text(processBatch);
            if (handle == 0) throw new ArgumentOutOfRangeException("handle");
            Handle = handle;
        }
    }

    public sealed class ChatScope
    {
        public readonly string Plugin, Account;
        public readonly ChatKind Kind;

        public ChatScope(string plugin, string account, ChatKind kind)
        {
            Plugin = Require.Text(plugin);
            Account = Require.Text(account);
            Kind = Require.Valid(kind);
        }

        internal string Key(string localId)
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer, new UTF8Encoding(false, true)))
            using (var hash = SHA256.Create())
            {
                writer.Write(Plugin);
                writer.Write(Account);
                writer.Write((int)Kind);
                writer.Write(Require.Text(localId));
                writer.Flush();
                return BitConverter.ToString(hash.ComputeHash(buffer.ToArray())).Replace("-", "");
            }
        }
    }

    public sealed class Binding
    {
        public readonly WindowRef Window;
        public readonly long Generation;
        public readonly ChatScope Scope;
        public readonly string Title, LocalId, Key;
        public readonly IdentityState State;
        public readonly bool Persistent;
        public bool NeedsConfirmation { get { return State == IdentityState.NeedsConfirmation; } }

        internal Binding(WindowRef window, long generation, ChatScope scope, string title,
                         string id, IdentityState state, bool persistent)
        {
            Window = window;
            Generation = generation;
            Scope = scope;
            Title = title;
            LocalId = id;
            State = state;
            Persistent = persistent && !NeedsConfirmation;
            Key = Persistent ? scope.Key(id) : Guid.NewGuid().ToString("N");
        }
    }

    internal static class Require
    {
        internal static string Text(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException("需要非空字段");
            return value;
        }

        internal static T Valid<T>(T value) where T : struct
        {
            if (!Enum.IsDefined(typeof(T), value)) throw new ArgumentOutOfRangeException(typeof(T).Name);
            return value;
        }
    }
}
