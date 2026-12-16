using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace SocialInbox
{
    internal sealed class Store
    {
        private readonly Dictionary<string, Notice> files = new Dictionary<string, Notice>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> unreadable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool initialized;
        private int skippedLegacy;
        private DateTime nextMaintenance;

        internal IEnumerable<Notice> All { get { return files.Values.OrderByDescending(item => item.Time); } }
        internal int Count { get { return files.Count; } }
        internal int UnreadCount { get { return files.Values.Count(item => !IsRead(item)); } }
        internal int UnreadableCount { get { return unreadable.Count + skippedLegacy; } }
        internal bool IsRead(Notice item) { return read.Contains(item.id); }

        internal void MarkRead(IEnumerable<Notice> items)
        {
            if (!initialized) return;
            using (var vault = Vault.Open())
            {
                var saved = new HashSet<string>(vault.LoadRead(), StringComparer.OrdinalIgnoreCase);
                int before = saved.Count;
                saved.UnionWith(items.Select(item => item.id));
                if (saved.Count != before) vault.SaveRead(saved);
                read.Clear();
                read.UnionWith(saved);
            }
        }

        internal void Delete(Notice item)
        {
            using (var vault = Vault.Open()) vault.Delete(item.id);
            files.Remove(Vault.RecordPath(item.id));
        }

        internal List<Notice> Refresh()
        {
            var added = new List<Notice>();
            using (var vault = Vault.Open())
            {
                if (!initialized)
                {
                    skippedLegacy = vault.Migrate();
                    read.UnionWith(vault.LoadRead());
                    initialized = true;
                }
                DateTime now = DateTime.UtcNow;
                if (now >= nextMaintenance)
                {
                    vault.Prune();
                    nextMaintenance = now.AddMinutes(3);
                }
                var present = new HashSet<string>(vault.Paths(), StringComparer.OrdinalIgnoreCase);
                foreach (string previous in files.Keys.ToArray())
                    if (!present.Contains(previous)) files.Remove(previous);
                unreadable.IntersectWith(present);

                foreach (string path in present)
                {
                    if (files.ContainsKey(path) || unreadable.Contains(path)) continue;
                    try
                    {
                        Notice item = vault.ReadNotice(path);
                        files.Add(path, item);
                        added.Add(item);
                    }
                    catch (Exception ex)
                    {
                        if (!(ex is IOException || ex is ArgumentException || ex is InvalidOperationException ||
                              ex is CryptographicException || ex is InvalidDataException)) throw;
                        unreadable.Add(path);
                    }
                }

                if (read.Count > 550)
                {
                    var live = new HashSet<string>(files.Values.Select(item => item.id), StringComparer.OrdinalIgnoreCase);
                    string[] kept = vault.LoadRead().Where(live.Contains).ToArray();
                    vault.SaveRead(kept);
                    read.UnionWith(kept);
                    read.IntersectWith(kept);
                }
            }
            return added;
        }
    }
}
