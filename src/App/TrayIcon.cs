using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace KeyboardMapper.App
{
    /// <summary>Notification-area icon: open the window, pause remapping, switch lighting, exit.</summary>
    public sealed class TrayIcon : IDisposable
    {
        private readonly App _app;
        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();

        public TrayIcon(App app)
        {
            _app = app;
            _icon = new NotifyIcon
            {
                Text = "keyboard-mapper",
                Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location) ?? SystemIcons.Application,
                ContextMenuStrip = _menu,
                Visible = true
            };
            _icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) _app.ShowMainWindow(); };
            _menu.Opening += (s, e) => Build();
            Build();
        }

        private void Build()
        {
            _menu.Items.Clear();
            var open = new ToolStripMenuItem("Open keyboard-mapper", null, (s, e) => _app.ShowMainWindow()) { Font = new Font(_menu.Font, FontStyle.Bold) };
            _menu.Items.Add(open);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("Pause remapping (" + App.PauseHotkey + ")", null, (s, e) => _app.Engine.Paused = !_app.Engine.Paused)
            {
                Checked = _app.Engine.Paused,
                Enabled = _app.Settings.RemappingEnabled
            });
            _menu.Items.Add(new ToolStripMenuItem("Keyboard lighting by keyboard-mapper", null, (s, e) =>
            {
                _app.Settings.LightingEnabled = !_app.Settings.LightingEnabled;
                _app.Settings.Save();
                _app.ApplyLighting();
                (_app.MainWindow as MainWindow)?.RefreshCurrentPage();
            })
            {
                Checked = _app.Settings.LightingEnabled
            });
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("Exit", null, (s, e) => _app.ExitApplication()));
        }

        public void ShowBalloon(string title, string text)
        {
            try { _icon.ShowBalloonTip(3000, title, text, ToolTipIcon.Info); } catch { }
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
        }
    }
}
