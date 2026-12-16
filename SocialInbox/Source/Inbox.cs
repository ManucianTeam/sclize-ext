using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace SocialInbox
{
    internal sealed class Inbox : Form
    {
        internal static readonly Color Ink = Color.FromArgb(23, 40, 35);
        internal static readonly Color Muted = Color.FromArgb(64, 88, 83);
        internal static readonly Color Background = Color.FromArgb(245, 247, 246);
        internal static readonly Color Accent = Color.FromArgb(9, 102, 87);
        private static readonly Color NavBackground = Color.FromArgb(233, 244, 240);
        private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");
        private readonly Store store;
        private readonly ComboBox filter;
        private readonly CheckBox unreadOnly;
        private readonly DataGridView grid;
        private readonly Label summary, detailTitle;
        private readonly TextBox detailBody, search;
        private readonly Button markRead, openSource, delete;
        private readonly Dictionary<InboxPage, Control> pages = new Dictionary<InboxPage, Control>();
        private readonly Dictionary<InboxPage, Button> navigation = new Dictionary<InboxPage, Button>();
        private Notice selected;

        internal event EventHandler CountChanged;

        internal Inbox(Store data, Icon appIcon)
        {
            store = data;
            Icon = appIcon;
            Text = "Social Inbox";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 10F);
            Size = new Size(980, 665);
            MinimumSize = new Size(755, 520);
            ForeColor = Ink;
            BackColor = Background;
            KeyPreview = true;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 14), RowCount = 6, ColumnCount = 1 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(PageHeading("Hộp thư thông báo"), 0, 0);
            var filters = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8) };
            filter = new ComboBox {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = 164, AccessibleName = "Nguồn thông báo", Margin = new Padding(0, 3, 14, 3)
            };
            filter.Items.Add("Tất cả nguồn");
            foreach (Source source in Sources.All) filter.Items.Add(source.Name);
            filter.SelectedIndex = 0;
            unreadOnly = new CheckBox { Text = "Chỉ hiện chưa đọc", AutoSize = true, Margin = new Padding(0, 7, 18, 0) };
            var markAll = MakeButton("Đọc hết danh sách", false);
            markAll.Click += delegate { SaveRead(VisibleNotices()); };
            filters.Controls.Add(filter);
            filters.Controls.Add(unreadOnly);
            filters.Controls.Add(markAll);
            layout.Controls.Add(filters, 0, 1);
            var searchRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8) };
            searchRow.Controls.Add(new Label { Text = "Tìm thông báo", AutoSize = true, Margin = new Padding(0, 6, 8, 0) });
            search = new TextBox { Width = 300, MaxLength = 120, AccessibleName = "Tìm theo tiêu đề hoặc nội dung" };
            searchRow.Controls.Add(search);
            layout.Controls.Add(searchRow, 0, 2);

            grid = new DataGridView {
                Dock = DockStyle.Fill, ReadOnly = true, MultiSelect = false, RowHeadersVisible = false,
                AllowUserToDeleteRows = false, AllowUserToAddRows = false, AllowUserToResizeRows = false,
                BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                RowTemplate = { Height = 31 }, Margin = new Padding(0, 0, 0, 10),
                GridColor = Color.FromArgb(230, 236, 232), CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                AccessibleName = "Danh sách thông báo"
            };
            grid.DefaultCellStyle.ForeColor = Ink;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(203, 242, 226);
            grid.DefaultCellStyle.SelectionForeColor = Ink;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(249, 251, 250);
            AddColumn("Nguồn", 19, 88);
            AddColumn("Thông báo", 55, 190);
            AddColumn("Thời gian", 17, 110);
            AddColumn("Trạng thái", 13, 80);
            layout.Controls.Add(grid, 0, 3);

            var detail = new TableLayoutPanel {
                Dock = DockStyle.Fill, Padding = new Padding(10, 6, 10, 0), Margin = new Padding(0),
                ColumnCount = 2, RowCount = 3, BackColor = Color.White
            };
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            detail.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            detail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            detailTitle = new Label {
                Dock = DockStyle.Fill, AutoEllipsis = true, ForeColor = Ink, Font = new Font("Segoe UI Semibold", 10F)
            };
            detail.Controls.Add(detailTitle, 0, 0);
            detail.SetColumnSpan(detailTitle, 2);
            detailBody = new TextBox {
                ReadOnly = true, BorderStyle = BorderStyle.None, Multiline = true, ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 4), BackColor = Color.White, ForeColor = Muted,
                AccessibleName = "Nội dung thông báo"
            };
            detail.Controls.Add(detailBody, 0, 1);
            detail.SetColumnSpan(detailBody, 2);
            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0) };
            openSource = MakeButton("Mở trang web", true);
            openSource.Click += delegate
            {
                if (selected == null) return;
                string url = Sources.ById[selected.site].Url;
                if (url != null) App.OpenTarget(url);
            };
            markRead = MakeButton("Đánh dấu đã đọc", false);
            markRead.Click += delegate { if (selected != null) SaveRead(new[] { selected }); };
            delete = MakeButton("Xóa mục này", false);
            delete.Click += delegate { DeleteSelected(); };
            actions.Controls.Add(openSource);
            actions.Controls.Add(markRead);
            actions.Controls.Add(delete);
            detail.Controls.Add(actions, 0, 2);
            detail.SetColumnSpan(actions, 2);
            layout.Controls.Add(detail, 0, 4);
            summary = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 7, 0, 0) };
            layout.Controls.Add(summary, 0, 5);
            InstallPages(layout, appIcon);

            filter.SelectedIndexChanged += delegate { UpdateRows(); };
            unreadOnly.CheckedChanged += delegate { UpdateRows(); };
            search.TextChanged += delegate { UpdateRows(); };
            KeyDown += delegate(object sender, KeyEventArgs args) {
                if (args.Control && args.KeyCode == Keys.F)
                {
                    ShowPage(InboxPage.Notifications);
                    search.Focus();
                    search.SelectAll();
                    args.SuppressKeyPress = true;
                }
            };
            grid.SelectionChanged += delegate { ShowSelection(); };
            grid.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs args) {
                if (args.RowIndex >= 0 && selected != null) SaveRead(new[] { selected });
            };
            FormClosing += delegate(object sender, FormClosingEventArgs args)
            {
                if (args.CloseReason == CloseReason.UserClosing)
                {
                    args.Cancel = true;
                    Hide();
                }
            };
            UpdateRows();
        }

        internal static Label PageHeading(string text)
        {
            return new Label {
                Text = text, AutoSize = true, Margin = new Padding(0, 0, 0, 12),
                ForeColor = Ink, Font = new Font("Segoe UI Semibold", 20F)
            };
        }

        private void InstallPages(Control notifications, Icon appIcon)
        {
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 166));
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 1));
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var sidebar = new TableLayoutPanel {
                Dock = DockStyle.Fill, Margin = new Padding(0), Padding = new Padding(12, 18, 12, 14),
                BackColor = NavBackground, ColumnCount = 1, RowCount = 6
            };
            sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            for (int i = 0; i < 3; i++) sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var brand = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 0, 0, 19) };
            Bitmap brandImage = appIcon.ToBitmap();
            var logo = new PictureBox { Image = brandImage, Size = new Size(29, 29), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 0, 8, 0) };
            logo.Disposed += delegate { brandImage.Dispose(); };
            brand.Controls.Add(logo);
            brand.Controls.Add(new Label {
                Text = "Social Inbox", AutoSize = true, Margin = new Padding(0, 4, 0, 0),
                Font = new Font("Segoe UI Semibold", 11F), ForeColor = Ink
            });
            sidebar.Controls.Add(brand, 0, 0);
            AddNavigation(sidebar, InboxPage.Notifications, "&Hộp thư", 1);
            AddNavigation(sidebar, InboxPage.Changelog, "Change&log", 2);
            AddNavigation(sidebar, InboxPage.Credit, "&Credit", 3);
            sidebar.Controls.Add(new Label { Text = "Phiên bản " + ProjectInfo.Version,
                AutoSize = true, ForeColor = Muted, Margin = new Padding(3, 0, 0, 0) }, 0, 5);

            var content = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            pages.Add(InboxPage.Notifications, notifications);
            pages.Add(InboxPage.Changelog, new ChangelogView());
            pages.Add(InboxPage.Credit, new CreditView());
            foreach (Control page in pages.Values)
            {
                page.Dock = DockStyle.Fill;
                content.Controls.Add(page);
            }
            shell.Controls.Add(sidebar, 0, 0);
            shell.Controls.Add(new Panel { BackColor = Color.FromArgb(210, 227, 219), Dock = DockStyle.Fill, Margin = new Padding(0) }, 1, 0);
            shell.Controls.Add(content, 2, 0);
            Controls.Add(shell);
            ShowPage(InboxPage.Notifications);
        }

        private void AddNavigation(TableLayoutPanel sidebar, InboxPage page, string text, int row)
        {
            var button = new Button {
                Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Text = text, TextAlign = ContentAlignment.MiddleLeft,
                UseVisualStyleBackColor = false, Margin = new Padding(0, 0, 0, 5), Padding = new Padding(9, 0, 0, 0)
            };
            button.FlatAppearance.BorderSize = 0;
            button.Click += delegate { ShowPage(page); };
            navigation.Add(page, button);
            sidebar.Controls.Add(button, 0, row);
        }

        internal void ShowPage(InboxPage page)
        {
            foreach (var entry in pages) entry.Value.Visible = entry.Key == page;
            pages[page].BringToFront();
            foreach (var entry in navigation)
            {
                bool active = entry.Key == page;
                entry.Value.BackColor = active ? Accent : NavBackground;
                entry.Value.ForeColor = active ? Color.White : Ink;
                entry.Value.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(7, 81, 69) : Color.FromArgb(216, 235, 227);
                entry.Value.FlatAppearance.MouseDownBackColor = entry.Value.FlatAppearance.MouseOverBackColor;
            }
        }

        private static Button MakeButton(string text, bool primary)
        {
            var button = new Button { Text = text, AutoSize = true, MinimumSize = new Size(96, 28),
                Padding = new Padding(6, 0, 6, 0), Margin = new Padding(0, 2, 8, 4) };
            if (primary)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 0;
                button.BackColor = Accent;
                button.ForeColor = Color.White;
            }
            return button;
        }

        private void AddColumn(string text, float weight, int minimum)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn {
                Name = "column" + grid.Columns.Count, HeaderText = text, FillWeight = weight,
                MinimumWidth = minimum, SortMode = DataGridViewColumnSortMode.NotSortable
            });
        }

        private IEnumerable<Notice> VisibleNotices()
        {
            string site = filter.SelectedIndex < 1 ? null : Sources.All[filter.SelectedIndex - 1].Id;
            string query = search.Text.Trim();
            const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            return store.All.Where(item => (site == null || item.site == site) && (!unreadOnly.Checked || !store.IsRead(item))
                && (query.Length == 0 || Vietnamese.CompareInfo.IndexOf(item.title, query, options) >= 0
                    || Vietnamese.CompareInfo.IndexOf(item.body, query, options) >= 0));
        }

        internal void UpdateRows()
        {
            string selectedId = selected == null ? null : selected.id;
            int oldScroll = grid.FirstDisplayedScrollingRowIndex;
            grid.SuspendLayout();
            try
            {
                grid.Rows.Clear();
                DataGridViewRow keep = null;
                foreach (Notice item in VisibleNotices())
                {
                    int index = grid.Rows.Add(Sources.ById[item.site].Name, item.title,
                        item.Time.ToLocalTime().ToString("dd/MM HH:mm", Vietnamese),
                        store.IsRead(item) ? "Đã đọc" : "Chưa đọc");
                    DataGridViewRow row = grid.Rows[index];
                    row.Tag = item;
                    if (item.id == selectedId) keep = row;
                }
                if (grid.Rows.Count > 0)
                {
                    grid.CurrentCell = (keep ?? grid.Rows[0]).Cells[0];
                    if (oldScroll > 0 && oldScroll < grid.Rows.Count && keep != null && keep.Index >= oldScroll)
                        grid.FirstDisplayedScrollingRowIndex = oldScroll;
                }
            }
            finally { grid.ResumeLayout(); }
            ShowSelection();
            summary.Text = grid.Rows.Count + " đang hiển thị   ·   " + store.UnreadCount + " chưa đọc";
            if (store.UnreadableCount > 0) summary.Text += "   ·   " + store.UnreadableCount + " mục không mở được";
        }

        private void ShowSelection()
        {
            selected = grid.CurrentRow == null ? null : grid.CurrentRow.Tag as Notice;
            if (selected == null)
            {
                detailTitle.Text = "Chưa có thông báo trong danh sách";
                detailBody.Text = "Dùng nút Gửi thông báo thử trong tiện ích để kiểm tra kết nối.";
                openSource.Enabled = false;
                markRead.Enabled = false;
                delete.Enabled = false;
                return;
            }

            detailTitle.Text = selected.title;
            detailBody.Text = selected.body;
            openSource.Enabled = Sources.ById[selected.site].Url != null;
            markRead.Enabled = !store.IsRead(selected);
            delete.Enabled = true;
        }

        private void DeleteSelected()
        {
            Notice item = selected;
            if (item == null || MessageBox.Show(this, "Xóa thông báo này khỏi lịch sử trên máy?", "Social Inbox",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                store.Delete(item);
                UpdateRows();
                if (CountChanged != null) CountChanged(this, EventArgs.Empty);
            }
            catch (IOException) { Report("Tạm thời chưa xóa được thông báo."); }
            catch (UnauthorizedAccessException) { Report("Windows từ chối quyền xóa thông báo."); }
        }

        private void SaveRead(IEnumerable<Notice> notices)
        {
            try
            {
                store.MarkRead(notices);
                UpdateRows();
                if (CountChanged != null) CountChanged(this, EventArgs.Empty);
            }
            catch (InvalidDataException) { Report("Trạng thái đã đọc không hợp lệ."); }
            catch (IOException) { Report("Tạm thời chưa lưu được trạng thái đã đọc."); }
            catch (UnauthorizedAccessException) { Report("Windows từ chối quyền lưu trạng thái đã đọc."); }
            catch (CryptographicException) { Report("Không mã hóa được trạng thái đã đọc."); }
        }

        internal void Report(string message) { summary.Text = message; }
    }
}
