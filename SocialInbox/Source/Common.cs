using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

[assembly: System.Reflection.AssemblyMetadata("Author", SocialInbox.ProjectInfo.Author)]
[assembly: System.Reflection.AssemblyVersion(SocialInbox.ProjectInfo.Version + ".0")]

namespace SocialInbox
{
    internal static class ProjectInfo
    {
        internal const string Author = "Khôi";
        internal const string Version = "2.1.0";
    }

    public sealed class Notice
    {
        public string id { get; set; }
        public string site { get; set; }
        public string kind { get; set; }
        public string title { get; set; }
        public string body { get; set; }
        public string time { get; set; }

        internal DateTimeOffset Time
        {
            get { return DateTimeOffset.Parse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal); }
        }

        internal bool IsValid()
        {
            Guid identifier;
            DateTimeOffset date;
            return Guid.TryParseExact(id, "D", out identifier) && site != null && Sources.ById.ContainsKey(site)
                && title != null && title.Length > 0 && title.Length <= 160 && body != null && body.Length <= 600
                && ((site == "system" && kind == "demo") || (site != "system" && (kind == "badge" || kind == "notice")))
                && DateTimeOffset.TryParseExact(time, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date);
        }
    }

    internal sealed class Source
    {
        public readonly string Id, Name, Url;
        public Source(string id, string name, string url)
        {
            Id = id;
            Name = name;
            Url = url;
        }
    }

    internal static class Sources
    {
        internal static readonly Source[] All = {
            new Source("facebook", "Facebook", "https://www.facebook.com/notifications/"),
            new Source("messenger", "Messenger", "https://www.messenger.com/"),
            new Source("instagram", "Instagram", "https://www.instagram.com/"),
            new Source("tiktok", "TikTok", "https://www.tiktok.com/"),
            new Source("x", "X", "https://x.com/notifications"),
            new Source("reddit", "Reddit", "https://www.reddit.com/notifications"),
            new Source("discord", "Discord", "https://discord.com/channels/@me"),
            new Source("youtube", "YouTube", "https://www.youtube.com/"),
            new Source("threads", "Threads", "https://www.threads.com/activity"),
            new Source("system", "Social Inbox", null)
        };

        internal static readonly Dictionary<string, Source> ById = MakeIndex();

        private static Dictionary<string, Source> MakeIndex()
        {
            var result = new Dictionary<string, Source>(StringComparer.Ordinal);
            foreach (Source source in All) result.Add(source.Id, source);
            return result;
        }
    }

    internal static class LocalFiles
    {
        internal static readonly string Root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SocialInbox");
        internal static readonly string Data = Path.Combine(Root, "Data");
        internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer { MaxJsonLength = 256 * 1024, RecursionLimit = 12 };
        }

        internal static void RejectReparsePoint(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Unexpected reparse point.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        internal static void WriteAtomic(string path, byte[] content, DateTime? writtenAt = null)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(content, 0, content.Length);
                    stream.Flush(true);
                }
                if (writtenAt.HasValue) File.SetLastWriteTimeUtc(temporary, writtenAt.Value);
                RejectReparsePoint(path);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                try { File.Delete(temporary); } catch (IOException) { }
            }
        }
    }
}
