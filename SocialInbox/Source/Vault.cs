using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;

namespace SocialInbox
{
    internal sealed class Vault : IDisposable
    {
        internal const int KeepDays = 30;
        private const int KeepCount = 500;
        private const int MaxRecordBytes = 16 * 1024;
        private const int MaxStateBytes = 64 * 1024;
        private static readonly string Folder = Path.Combine(LocalFiles.Data, "Vault");
        private static readonly string ReadState = Path.Combine(Folder, "Read.dat");
        private static readonly string LegacyFolder = Path.Combine(LocalFiles.Data, "Events");
        private static readonly string LegacyState = Path.Combine(LocalFiles.Data, "Read.json");
        private static readonly byte[] Entropy = LocalFiles.Utf8.GetBytes("SocialInbox history v2");
        private readonly FileStream gate;

        private Vault(FileStream gate)
        {
            this.gate = gate;
        }

        internal static Vault Open()
        {
            LocalFiles.RejectReparsePoint(LocalFiles.Root);
            LocalFiles.RejectReparsePoint(LocalFiles.Data);
            LocalFiles.RejectReparsePoint(Folder);
            Directory.CreateDirectory(LocalFiles.Data);
            if (!Directory.Exists(Folder))
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    var access = new DirectorySecurity();
                    access.SetAccessRuleProtection(true, false);
                    const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                    access.AddAccessRule(new FileSystemAccessRule(identity.User, FileSystemRights.FullControl,
                        inherit, PropagationFlags.None, AccessControlType.Allow));
                    access.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                        FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                    Directory.CreateDirectory(Folder, access);
                }
            }
            string lockPath = Path.Combine(Folder, "Access.lock");
            LocalFiles.RejectReparsePoint(lockPath);
            for (int attempt = 0; ; attempt++)
            {
                try { return new Vault(new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)); }
                catch (IOException ex)
                {
                    int error = ex.HResult & 0xffff;
                    if (attempt >= 5 || (error != 32 && error != 33)) throw;
                    Thread.Sleep(30);
                }
            }
        }

        internal static string RecordPath(string id)
        {
            return Path.Combine(Folder, Guid.ParseExact(id, "D").ToString("D") + ".notice");
        }

        private static T Read<T>(string path, int limit, bool encrypted) where T : class
        {
            LocalFiles.RejectReparsePoint(path);
            byte[] bytes;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (file.Length < 1 || file.Length > limit) throw new InvalidDataException("Invalid record size.");
                bytes = new byte[(int)file.Length];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int count = file.Read(bytes, offset, bytes.Length - offset);
                    if (count == 0) throw new EndOfStreamException();
                    offset += count;
                }
            }
            byte[] plain = encrypted ? ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser) : bytes;
            try { return LocalFiles.Json().Deserialize<T>(LocalFiles.Utf8.GetString(plain)); }
            finally { Array.Clear(plain, 0, plain.Length); }
        }

        private static void Write(string path, object record, DateTime? writtenAt = null)
        {
            byte[] plain = LocalFiles.Utf8.GetBytes(LocalFiles.Json().Serialize(record));
            try
            {
                byte[] encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
                LocalFiles.WriteAtomic(path, encrypted, writtenAt);
            }
            finally { Array.Clear(plain, 0, plain.Length); }
        }

        internal static bool CheckProtection()
        {
            var sample = new byte[] { 19, 32, 72 };
            byte[] encrypted = ProtectedData.Protect(sample, Entropy, DataProtectionScope.CurrentUser);
            return ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser).SequenceEqual(sample);
        }

        internal void Put(Notice notice)
        {
            string target = RecordPath(notice.id);
            LocalFiles.RejectReparsePoint(target);
            if (!File.Exists(target)) Write(target, notice, notice.Time.UtcDateTime);
        }

        internal string[] Paths()
        {
            return Directory.GetFiles(Folder, "*.notice");
        }

        internal Notice ReadNotice(string path)
        {
            return ReadNoticeFile(path, true);
        }

        private static Notice ReadNoticeFile(string path, bool encrypted)
        {
            Notice notice = Read<Notice>(path, MaxRecordBytes, encrypted);
            if (notice == null || !notice.IsValid() ||
                !string.Equals(Guid.Parse(notice.id).ToString("D"), Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid notice.");
            return notice;
        }

        internal string[] LoadRead()
        {
            if (!File.Exists(ReadState)) return new string[0];
            return ReadIds(ReadState, true);
        }

        private static string[] ReadIds(string path, bool encrypted)
        {
            string[] ids = Read<string[]>(path, MaxStateBytes, encrypted);
            if (ids == null) throw new InvalidDataException("Invalid read state.");
            Guid id;
            return ids.Where(item => Guid.TryParseExact(item, "D", out id)).ToArray();
        }

        internal void SaveRead(IEnumerable<string> ids)
        {
            Write(ReadState, ids.ToArray());
        }

        internal int Migrate()
        {
            int skipped = 0;
            LocalFiles.RejectReparsePoint(LegacyState);
            if (File.Exists(LegacyState))
            {
                string[] legacy = null;
                try { legacy = ReadIds(LegacyState, false); }
                catch (Exception ex)
                {
                    if (!IsInvalidLegacyRecord(ex)) throw;
                    skipped++;
                }
                if (legacy != null)
                {
                    SaveRead(LoadRead().Concat(legacy).Distinct(StringComparer.OrdinalIgnoreCase));
                    File.Delete(LegacyState);
                }
            }
            LocalFiles.RejectReparsePoint(LegacyFolder);
            if (!Directory.Exists(LegacyFolder)) return skipped;
            DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddDays(-KeepDays);
            foreach (string path in Directory.EnumerateFiles(LegacyFolder, "*.json"))
            {
                Notice notice;
                try { notice = ReadNoticeFile(path, false); }
                catch (Exception ex)
                {
                    if (!IsInvalidLegacyRecord(ex)) throw;
                    skipped++;
                    continue;
                }
                if (notice.Time >= cutoff)
                {
                    Put(notice);
                    ReadNotice(RecordPath(notice.id));
                }
                File.Delete(path);
            }
            return skipped;
        }

        private static bool IsInvalidLegacyRecord(Exception error)
        {
            return error is ArgumentException || error is InvalidOperationException || error is InvalidDataException;
        }

        internal void Prune()
        {
            DateTime cutoff = DateTime.UtcNow.AddDays(-KeepDays);
            var directory = new DirectoryInfo(Folder);
            var paths = directory.GetFiles("*.notice")
                .Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(file => file.LastWriteTimeUtc);
            foreach (var entry in paths.Select((file, index) => new { file, index }))
                if (entry.index >= KeepCount || entry.file.LastWriteTimeUtc < cutoff) entry.file.Delete();
            foreach (FileInfo file in directory.GetFiles("*.tmp"))
                if ((file.Attributes & FileAttributes.ReparsePoint) == 0 && file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
                    file.Delete();
        }

        internal void Delete(string id)
        {
            string path = RecordPath(id);
            LocalFiles.RejectReparsePoint(path);
            File.Delete(path);
        }

        public void Dispose() { gate.Dispose(); }
    }
}
