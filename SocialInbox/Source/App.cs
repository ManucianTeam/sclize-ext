using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SocialInbox
{
    internal static class App
    {
        [STAThread]
        private static void Main(string[] arguments)
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\SocialInbox.Inbox", out first))
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SocialInbox.OpenInbox"))
            {
                if (!first)
                {
                    if (!arguments.Contains("--background")) activate.Set();
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var context = new Tray(activate))
                {
                    if (!arguments.Contains("--background")) context.Open();
                    Application.Run(context);
                }
            }
        }

        internal static void OpenTarget(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception ex)
            {
                if (!(ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)) throw;
                MessageBox.Show("Không mở được mục này.", "Social Inbox", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    internal sealed class Tray : ApplicationContext
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string SettingsKey = @"Software\SocialInbox";
        private readonly Store store;
        private readonly Inbox window;
        private readonly Icon icon;
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip menu;
        private readonly System.Windows.Forms.Timer timer;
        private readonly EventWaitHandle activate;
        private bool balloons;
        private int previousCount = -1;
        private int previousUnreadable = -1;
        private int pendingAlerts;
        private string lastSource;
        private DateTime nextBalloon;

        internal Tray(EventWaitHandle activation)
        {
            activate = activation;
            store = new Store();
            icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            window = new Inbox(store, icon);
            menu = new ContextMenuStrip();
            menu.Items.Add("Mở hộp thư", null, delegate { Open(); });
            var sources = new ToolStripMenuItem("Mở trang web");
            foreach (Source source in Sources.All.Where(item => item.Url != null))
            {
                string url = source.Url;
                sources.DropDownItems.Add(source.Name, null, delegate { App.OpenTarget(url); });
            }
            menu.Items.Add(sources);
            menu.Items.Add("Hướng dẫn kết nối", null, delegate {
                App.OpenTarget(Path.Combine(LocalFiles.Root, "App", "HuongDan.html"));
            });
            menu.Items.Add("Changelog", null, delegate { Open(InboxPage.Changelog); });
            menu.Items.Add("Credit", null, delegate { Open(InboxPage.Credit); });
            menu.Items.Add(new ToolStripSeparator());
            using (RegistryKey settings = Registry.CurrentUser.CreateSubKey(SettingsKey))
                balloons = Convert.ToInt32(settings.GetValue("ShowBalloons", 1)) != 0;
            var alertSetting = new ToolStripMenuItem("Hiện thông báo Windows") { Checked = balloons };
            alertSetting.Click += delegate {
                try
                {
                    using (RegistryKey settings = Registry.CurrentUser.CreateSubKey(SettingsKey))
                        settings.SetValue("ShowBalloons", balloons ? 0 : 1, RegistryValueKind.DWord);
                    balloons = !balloons;
                    if (!balloons) pendingAlerts = 0;
                    alertSetting.Checked = balloons;
                }
                catch (UnauthorizedAccessException) { window.Report("Không lưu được tùy chọn thông báo."); }
            };
            menu.Items.Add(alertSetting);
            var startup = new ToolStripMenuItem("Chạy khi đăng nhập Windows");
            menu.Opening += delegate {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                    startup.Checked = key != null && key.GetValue("SocialInbox") != null;
            };
            startup.Click += delegate {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (startup.Checked) key.DeleteValue("SocialInbox", false);
                        else key.SetValue("SocialInbox", "\"" + Application.ExecutablePath + "\" --background");
                    }
                }
                catch (UnauthorizedAccessException) { window.Report("Không đổi được tùy chọn khởi động."); }
            };
            menu.Items.Add(startup);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Thoát", null, delegate { ExitThread(); });

            tray = new NotifyIcon { Icon = icon, ContextMenuStrip = menu, Text = "Social Inbox", Visible = true };
            tray.MouseDoubleClick += delegate { Open(); };
            tray.BalloonTipClicked += delegate { Open(); };
            timer = new System.Windows.Forms.Timer { Interval = 1500 };
            timer.Tick += delegate
            {
                if (activate.WaitOne(0)) Open();
                Refresh(true);
            };
            window.CountChanged += delegate { UpdateTrayCount(); };
            Refresh(false);
            timer.Start();
        }

        internal void Open(InboxPage page = InboxPage.Notifications)
        {
            window.ShowPage(page);
            window.Show();
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
        }

        private void UpdateTrayCount()
        {
            int count = store.UnreadCount;
            tray.Text = count == 0 ? "Social Inbox" : "Social Inbox · " + count + " chưa đọc";
        }

        private void Refresh(bool announce)
        {
            try
            {
                List<Notice> added = store.Refresh();
                int count = store.Count;
                if (added.Count > 0 || count != previousCount || store.UnreadableCount != previousUnreadable) window.UpdateRows();
                previousCount = count;
                previousUnreadable = store.UnreadableCount;
                UpdateTrayCount();
                if (announce && balloons && added.Count > 0)
                {
                    pendingAlerts += added.Count;
                    lastSource = Sources.ById[added[0].site].Name;
                }
                if (pendingAlerts > 0 && DateTime.UtcNow >= nextBalloon)
                {
                    string message = pendingAlerts == 1
                        ? "Bạn có thông báo từ " + lastSource + "."
                        : "Bạn có " + pendingAlerts + " thông báo mới.";
                    tray.ShowBalloonTip(5000, "Social Inbox", message, ToolTipIcon.Info);
                    pendingAlerts = 0;
                    nextBalloon = DateTime.UtcNow.AddSeconds(8);
                }
            }
            catch (InvalidDataException) { window.Report("Trạng thái lịch sử không hợp lệ."); }
            catch (IOException) { window.Report("Tạm thời chưa đọc được lịch sử thông báo."); }
            catch (UnauthorizedAccessException) { window.Report("Windows từ chối quyền mở lịch sử thông báo."); }
            catch (CryptographicException) { window.Report("Không giải mã được dữ liệu của tài khoản Windows này."); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                tray.Visible = false;
                tray.Dispose();
                menu.Dispose();
                window.Dispose();
                icon.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
