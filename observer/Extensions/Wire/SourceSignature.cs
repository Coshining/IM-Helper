using System;
using System.IO;
using System.Security.Cryptography;

namespace IMHelper.Extensions.V1
{
    public static class SourceSignature
    {
        public static byte[] Payload(Challenge challenge, SourceFrame frame)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Codec.Utf8))
            {
                writer.Write("IMHelper.v1.chat.attest");
                writer.Write(Codec.Encode(challenge)); writer.Write(Codec.Encode(frame)); writer.Flush();
                return stream.ToArray();
            }
        }

        public static Attestation Sign(Challenge challenge, SourceFrame frame, RSA applicationKey)
        {
            var signature = applicationKey.SignData(Payload(challenge, frame), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return new Attestation { frame = frame, signature = Convert.ToBase64String(signature) };
        }
    }
}
