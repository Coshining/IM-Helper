using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using IMHelper.Extensions.V1;

namespace IMHelper.Extensions
{
    internal sealed class Publisher
    {
        internal readonly string Plugin, Version, Digest, Application, Image;
        private readonly byte[] modulus;
        private readonly Func<bool> installed;
        private readonly Func<SourceFrame, bool> window;

        private Publisher(string plugin, string version, string digest, string application, string image,
            byte[] publicKey, Func<bool> installed, Func<SourceFrame, bool> window)
        {
            Plugin = plugin; Version = version; Digest = digest; Application = application; Image = image;
            modulus = publicKey; this.installed = installed; this.window = window;
        }

        internal static Publisher Find(Package package)
        {
            if (!package.IsProgram || !package.Id.StartsWith("sdk.", StringComparison.Ordinal) ||
                !package.Capabilities.Contains("attest") || package.Permissions.Length != 1) return null;
            var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (String.IsNullOrEmpty(root)) return null;
            string file = Path.Combine(root, "IM-Helper", "Publishers", package.Digest + ".pin");
            if (!File.Exists(file)) return null;
            using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\IM-Helper\Publishers", false))
            {
                if (key == null) return null;
                var expected = key.GetValue(package.Digest) as string;
                if (expected == null || new FileInfo(file).Length > 4096) return null;
                var bytes = File.ReadAllBytes(file);
                if (Package.Hash(bytes) != expected) return null;
                var lines = Codec.Utf8.GetString(bytes).Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
                if (lines.Length != 6 || lines[0] != package.Id || lines[1] != package.Version.ToString() ||
                    lines[2] != package.Digest || lines[3] != package.Target || lines[4].Length != 64) return null;
                var modulus = Convert.FromBase64String(lines[5]);
                if (modulus.Length < 256 || modulus.Length > 512) return null;
                return new Publisher(lines[0], lines[1], lines[2], lines[3], lines[4], modulus, delegate {
                    using (var active = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\IM-Helper\Publishers", false))
                        return active != null && active.GetValue(package.Digest) as string == expected && File.Exists(file) &&
                            new FileInfo(file).Length <= 4096 && Package.Hash(File.ReadAllBytes(file)) == expected &&
                            new Package(package.Folder).Digest == package.Digest;
                }, frame => CheckWindow(frame, package));
            }
        }

#if SDK_TRUST
        internal static Publisher Fixture(byte[] key, Func<bool> installed, Func<SourceFrame, bool> window)
        {
            return new Publisher("sdk.test", "1.0", new string('a', 64), "TestIM", new string('b', 64), key, installed, window);
        }
#endif

        [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr handle, out int pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flags);

        private static bool CheckWindow(SourceFrame frame, Package package)
        {
            var handle = new IntPtr(Int64.Parse(frame.handle, CultureInfo.InvariantCulture));
            int pid;
            if (handle == IntPtr.Zero || !IsWindowVisible(handle) || IsIconic(handle) || GetAncestor(handle, 2) != handle ||
                GetWindowThreadProcessId(handle, out pid) == 0 || pid != frame.pid) return false;
            using (var process = Process.GetProcessById(pid))
            {
                if (process.ProcessName != package.Target || process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture) != frame.start) return false;
                var main = process.MainModule;
                var info = main.FileVersionInfo;
                var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
                if (version < package.Lowest || version > package.Highest || new Uri(main.FileName).IsUnc) return false;
                using (var file = File.OpenRead(main.FileName))
                using (var hash = SHA256.Create())
                    return BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant() == frame.image &&
                        !process.HasExited && GetWindowThreadProcessId(handle, out pid) != 0 && pid == frame.pid;
            }
        }

        internal bool Authenticate(Challenge challenge, Attestation proof)
        {
            var frame = proof.frame;
            if (challenge.plugin != Plugin || challenge.version != Version || challenge.digest != Digest ||
                frame.application != Application || frame.image != Image || frame.chat.binding.window != challenge.binding.window ||
                frame.chat.binding.generation != challenge.binding.generation || frame.chat.binding.window != frame.handle) return false;
            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.ImportParameters(new RSAParameters { Modulus = modulus, Exponent = new byte[] { 1, 0, 1 } });
                return rsa.KeySize >= 2048 && rsa.VerifyData(SourceSignature.Payload(challenge, frame),
                    Convert.FromBase64String(proof.signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) && installed() && window(frame);
            }
        }
    }
}
