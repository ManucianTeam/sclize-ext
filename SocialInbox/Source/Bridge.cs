using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace SocialInbox
{
    public sealed class Request
    {
        public int version { get; set; }
        public string type { get; set; }
        public Notice[] events { get; set; }
    }

    internal static class Bridge
    {
        private const int Protocol = 2;
        private const int MaxBytes = 64 * 1024;

        private static int Main(string[] arguments)
        {
            try
            {
                if (arguments.Length == 1 && arguments[0] == "--kiem-tra")
                    return CheckProtocol() ? 0 : 1;
                if (arguments.Length < 1 ||
                    (!string.Equals(arguments[0], BridgeOrigin.Value, StringComparison.Ordinal) &&
                     !string.Equals(arguments[0] + "/", BridgeOrigin.Value, StringComparison.Ordinal)))
                    return 2;

                using (Stream input = Console.OpenStandardInput())
                using (Stream output = Console.OpenStandardOutput())
                    return Run(input, output);
            }
            catch (Exception ex)
            {
                if (ex is IOException || ex is CryptographicException || ex is UnauthorizedAccessException) return 1;
                throw;
            }
        }

        internal static int Run(Stream input, Stream output)
        {
            var header = new byte[4];
            if (!ReadExactly(input, header)) return 1;
            int length = BitConverter.ToInt32(header, 0);
            if (length < 1 || length > MaxBytes) return 1;
            var data = new byte[length];
            if (!ReadExactly(input, data)) return 1;
            byte[] reply = LocalFiles.Utf8.GetBytes(Process(data)
                ? "{\"ok\":true,\"version\":2}" : "{\"ok\":false,\"version\":2}");
            byte[] replyHeader = BitConverter.GetBytes(reply.Length);
            output.Write(replyHeader, 0, replyHeader.Length);
            output.Write(reply, 0, reply.Length);
            output.Flush();
            return 0;
        }

        private static bool ReadExactly(Stream input, byte[] bytes)
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = input.Read(bytes, offset, bytes.Length - offset);
                if (read == 0) return false;
                offset += read;
            }
            return true;
        }

        private static bool CheckProtocol()
        {
            using (var output = new MemoryStream())
            {
                if (Run(new MemoryStream(new byte[] { 1, 0, 1, 0 }), output) != 1 || output.Length != 0)
                    return false;
                byte[] request = LocalFiles.Utf8.GetBytes("{\"version\":2,\"type\":\"ping\"}");
                byte[] framed = BitConverter.GetBytes(request.Length).Concat(request).ToArray();
                if (Run(new MemoryStream(framed), output) != 0) return false;
                byte[] reply = output.ToArray();
                return reply.Length >= 4 && BitConverter.ToInt32(reply, 0) == reply.Length - 4
                    && LocalFiles.Utf8.GetString(reply, 4, reply.Length - 4) == "{\"ok\":true,\"version\":2}";
            }
        }

        private static bool IsUnsafe(char value)
        {
            return char.IsControl(value) || value == '\u061c' || value == '\u200e' || value == '\u200f'
                || (value >= '\u2028' && value <= '\u202e') || (value >= '\u2066' && value <= '\u2069');
        }

        private static bool IsFreshNotice(Notice item, DateTimeOffset now)
        {
            return item != null && item.IsValid()
                && item.Time >= now.AddDays(-Vault.KeepDays) && item.Time <= now.AddMinutes(5)
                && !item.title.Any(IsUnsafe) && !item.body.Any(IsUnsafe);
        }

        private static bool Process(byte[] data)
        {
            try
            {
                var request = LocalFiles.Json().Deserialize<Request>(LocalFiles.Utf8.GetString(data));
                if (request == null || request.version != Protocol) return false;
                if (request.type == "ping")
                {
                    if (request.events != null) return false;
                    using (Vault.Open()) return Vault.CheckProtection();
                }
                var now = DateTimeOffset.UtcNow;
                if (request.type != "events" || request.events == null
                    || request.events.Length < 1 || request.events.Length > 12
                    || request.events.Any(item => !IsFreshNotice(item, now))) return false;

                using (var vault = Vault.Open())
                {
                    foreach (Notice item in request.events) vault.Put(item);
                    vault.Prune();
                }
                return true;
            }
            catch (Exception ex)
            {
                if (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException
                    || ex is FormatException || ex is InvalidOperationException || ex is CryptographicException) return false;
                throw;
            }
        }
    }
}
