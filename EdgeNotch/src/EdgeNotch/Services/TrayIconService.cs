using System;
using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace EdgeNotch.Services
{
    /// <summary>System-tray icon with a small context menu. Uses WinForms NotifyIcon.</summary>
    public sealed class TrayIconService : IDisposable
    {
        private readonly Forms.NotifyIcon _icon;

        public event EventHandler? OpenSettings;
        public event EventHandler? ToggleNotch;
        public event EventHandler? ToggleDock;
        public event EventHandler? ExitRequested;

        public TrayIconService()
        {
            _icon = new Forms.NotifyIcon
            {
                Text = "EdgeNotch",
                Visible = true,
                Icon = LoadIcon()
            };

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Settings…", null, (_, _) => OpenSettings?.Invoke(this, EventArgs.Empty));
            menu.Items.Add("Toggle notch", null, (_, _) => ToggleNotch?.Invoke(this, EventArgs.Empty));
            menu.Items.Add("Toggle dock", null, (_, _) => ToggleDock?.Invoke(this, EventArgs.Empty));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));
            _icon.ContextMenuStrip = menu;

            _icon.DoubleClick += (_, _) => OpenSettings?.Invoke(this, EventArgs.Empty);
        }

        private static Icon LoadIcon()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
                var info = Application.GetResourceStream(uri);
                if (info != null) return new Icon(info.Stream);
            }
            catch { }
            return SystemIcons.Application;
        }

        public void ShowBalloon(string title, string text)
        {
            try
            {
                _icon.BalloonTipTitle = title;
                _icon.BalloonTipText = text;
                _icon.ShowBalloonTip(3000);
            }
            catch { }
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
        }
    }
}
