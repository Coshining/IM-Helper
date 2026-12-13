using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using IMHelper.Extensions.V1;

namespace IMHelper.Extensions
{
    internal sealed class VerifiedFrame
    {
        internal readonly Chat Chat;
        internal readonly long Position;
        internal readonly IntPtr Handle;
        internal readonly string Speaker;
        internal readonly CancellationToken Lost;
        internal VerifiedFrame(SourceFrame source, long position, CancellationToken lost)
        {
            Chat = source.chat; Position = position; Lost = lost;
            Handle = new IntPtr(Int64.Parse(source.handle, CultureInfo.InvariantCulture));
            Speaker = Chat.group ? Chat.messages.Last().context.member : Chat.conversation;
        }
    }

    internal sealed class FrameVerifier
    {
        private readonly Publisher publisher;
        private readonly string instance;
        private readonly CancellationToken lost;
        private readonly Dictionary<string, SourceFrame> latest = new Dictionary<string, SourceFrame>();
        private readonly Dictionary<Tuple<string, string, bool>, long> positions = new Dictionary<Tuple<string, string, bool>, long>();

        internal FrameVerifier(Publisher publisher, string instance, CancellationToken lost)
        {
            if (publisher == null || !lost.CanBeCanceled || String.IsNullOrWhiteSpace(instance)) throw new InvalidDataException("attest.grant");
            this.publisher = publisher; this.instance = instance; this.lost = lost;
        }

        private static long Number(string value)
        {
            long result;
            if (!Int64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) || result <= 0 ||
                result.ToString(CultureInfo.InvariantCulture) != value) throw new InvalidDataException("attest.position");
            return result;
        }

        private static bool Identifier(string text)
        {
            return !String.IsNullOrWhiteSpace(text) && text.Length <= 256 && text.Trim() == text && !text.Any(Char.IsControl);
        }

        internal VerifiedFrame Read(Binding binding, Func<Challenge, Attestation> request)
        {
            lost.ThrowIfCancellationRequested();
            var nonce = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(nonce);
            var challenge = new Challenge { binding = binding, nonce = Convert.ToBase64String(nonce), instance = instance,
                plugin = publisher.Plugin, version = publisher.Version, digest = publisher.Digest };
            var timer = Stopwatch.StartNew();
            var proof = request(challenge);
            if (!publisher.Authenticate(challenge, proof) || timer.ElapsedMilliseconds > 2000)
                throw new InvalidDataException("attest.source");
            var source = proof.frame;
            var chat = source.chat;
            Preview.Validate(chat);
            Number(source.handle); Number(source.start);
            if (!Identifier(chat.account) || !Identifier(chat.conversation) || !Identifier(chat.title) || !chat.bottom ||
                chat.phase == "history" || chat.messages.Length == 0 || chat.messages.Length != source.positions.Length ||
                chat.messages.Any(row => !Identifier(row.anchor) || String.IsNullOrWhiteSpace(row.text) ||
                    (row.direction != "self" && row.direction != "other") || (chat.group ? !Identifier(row.context.member) : row.context != null)))
                throw new InvalidDataException("attest.chat");
            long first = Number(source.positions[0]);
            for (int index = 1; index < source.positions.Length; index++)
                if (Number(source.positions[index]) != checked(first + index)) throw new InvalidDataException("attest.order");
            long position = Number(source.positions.Last());
            var key = Tuple.Create(chat.account, chat.conversation, chat.group);
            long previous;
            if (positions.TryGetValue(key, out previous) && position < previous) throw new InvalidDataException("attest.rollback");
            SourceFrame old;
            if (latest.TryGetValue(source.handle, out old))
            {
                if (old.pid != source.pid || old.start != source.start || old.chat.binding.generation > binding.generation)
                    throw new InvalidDataException("attest.window");
                if (old.chat.binding.generation == binding.generation)
                {
                    if (old.chat.account != chat.account || old.chat.conversation != chat.conversation || old.chat.group != chat.group)
                        throw new InvalidDataException("attest.binding");
                    long prior = Number(old.positions.Last());
                    if (first > prior) throw new InvalidDataException("attest.gap");
                    var overlap = old.positions.Select((value, index) => new { value, index }).ToDictionary(item => item.value, item => item.index);
                    for (int index = 0; index < source.positions.Length; index++)
                    {
                        int before;
                        if (overlap.TryGetValue(source.positions[index], out before) &&
                            Codec.Encode(old.chat.messages[before]) != Codec.Encode(chat.messages[index])) throw new InvalidDataException("attest.conflict");
                    }
                }
            }
            lost.ThrowIfCancellationRequested();
            latest[source.handle] = source;
            positions[key] = position;
            return new VerifiedFrame(source, position, lost);
        }
    }
}
