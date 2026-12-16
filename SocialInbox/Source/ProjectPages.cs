using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;

namespace SocialInbox
{
    internal enum InboxPage { Notifications, Changelog, Credit }

    internal sealed class ChangelogView : UserControl
    {
        private readonly ComboBox versions;
        private readonly RichTextBox notes;
        private readonly XElement[] releases;

        internal ChangelogView()
        {
            BackColor = Inbox.Background;
            var layout = new TableLayoutPanel {
                Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 18),
                ColumnCount = 1, RowCount = 3
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(Inbox.PageHeading("Changelog"), 0, 0);

            var selector = new FlowLayoutPanel {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 12)
            };
            selector.Controls.Add(new Label {
                Text = "Phiên bản", AutoSize = true, ForeColor = Inbox.Muted, Margin = new Padding(0, 6, 9, 0)
            });
            versions = new ComboBox {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, AccessibleName = "Chọn phiên bản",
                Margin = new Padding(0, 2, 0, 0)
            };
            selector.Controls.Add(versions);
            layout.Controls.Add(selector, 0, 1);

            var card = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(0), Padding = new Padding(16, 13, 12, 10) };
            notes = new RichTextBox {
                Dock = DockStyle.Fill, BackColor = Color.White, ForeColor = Inbox.Ink, BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 10F), ReadOnly = true, WordWrap = true, DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.Vertical, AccessibleName = "Chi tiết thay đổi của phiên bản"
            };
            card.Controls.Add(notes);
            layout.Controls.Add(card, 0, 2);
            Controls.Add(layout);

            releases = LoadReleases();
            versions.SelectedIndexChanged += delegate { RenderRelease(); };
            foreach (XElement release in releases) versions.Items.Add((string)release.Element("h2"));
            if (releases.Length > 0) versions.SelectedIndex = 0;
            else
            {
                versions.Enabled = false;
                notes.Text = "Chưa đọc được nhật ký thay đổi. Hãy kiểm tra tệp Changelog.html trong thư mục ứng dụng.";
            }
        }

        private static XElement[] LoadReleases()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Changelog.html");
            var settings = new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 65536
            };
            try
            {
                using (var file = File.OpenRead(path))
                using (XmlReader reader = XmlReader.Create(file, settings))
                {
                    return XDocument.Load(reader).Descendants("main").Elements("article")
                        .Where(article => !string.IsNullOrWhiteSpace((string)article.Element("h2"))).ToArray();
                }
            }
            catch (IOException) { return new XElement[0]; }
            catch (UnauthorizedAccessException) { return new XElement[0]; }
            catch (XmlException) { return new XElement[0]; }
        }

        private void RenderRelease()
        {
            if (versions.SelectedIndex < 0) return;
            XElement release = releases[versions.SelectedIndex];
            notes.Clear();
            using (var heading = new Font("Segoe UI Semibold", 17F))
            using (var sectionHeading = new Font("Segoe UI Semibold", 11F))
            {
                WriteLine((string)release.Element("h2"), heading, Inbox.Accent);
                string subtitle = (string)release.Element("p");
                if (!string.IsNullOrWhiteSpace(subtitle)) WriteLine(subtitle, notes.Font, Inbox.Muted);
                foreach (XElement section in release.Elements("section"))
                {
                    WriteLine("", notes.Font, Inbox.Ink);
                    WriteLine((string)section.Element("h3"), sectionHeading, Inbox.Ink);
                    foreach (XElement item in section.Elements("ul").Elements("li"))
                        WriteLine("•  " + item.Value.Trim(), notes.Font, Inbox.Ink);
                }
            }
            notes.Select(0, 0);
            notes.ScrollToCaret();
        }

        private void WriteLine(string text, Font font, Color color)
        {
            notes.Select(notes.TextLength, 0);
            notes.SelectionFont = font;
            notes.SelectionColor = color;
            notes.SelectedText = text + Environment.NewLine;
        }
    }

    internal sealed class CreditView : UserControl
    {
        internal CreditView()
        {
            BackColor = Inbox.Background;
            var layout = new TableLayoutPanel {
                Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 18), ColumnCount = 1, RowCount = 3
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(Inbox.PageHeading("Credit"), 0, 0);

            var card = new TableLayoutPanel {
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.White, Padding = new Padding(20, 18, 20, 19),
                Margin = new Padding(0), ColumnCount = 1, RowCount = 3
            };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            card.Controls.Add(new Label { Text = "Tác giả", ForeColor = Inbox.Muted, AutoSize = true, Margin = new Padding(0) }, 0, 0);
            card.Controls.Add(new Label {
                Text = ProjectInfo.Author, ForeColor = Inbox.Accent, Font = new Font("Segoe UI Semibold", 30F),
                AutoSize = true, Margin = new Padding(0, 0, 0, 11)
            }, 0, 1);
            card.Controls.Add(new Label { Text = "Social Inbox " + ProjectInfo.Version + " · Windows 11",
                ForeColor = Inbox.Muted, AutoSize = true, Margin = new Padding(0) }, 0, 2);
            layout.Controls.Add(card, 0, 1);
            Controls.Add(layout);
        }
    }
}
