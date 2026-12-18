using System;
using System.Drawing;
using System.IO;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace GtaVCheatLauncher.Services
{
    public sealed class TrayIconService : IDisposable
    {
        private readonly WinForms.NotifyIcon _notifyIcon;
        private readonly WinForms.ToolStripMenuItem _soundItem;
        private readonly WinForms.ToolStripMenuItem _autoRenewItem;
        private readonly Icon _trayIcon;

        public TrayIconService(
            bool initialMuted,
            bool initialAutoRenew,
            Action onOpenMenu,
            Action onToggleAutoRenew,
            Action onToggleSound,
            Action onOpenCheatsFile,
            Action onExit)
        {
            _trayIcon = LoadEmbeddedIcon();

            var menu = new WinForms.ContextMenuStrip();
            var openItem = new WinForms.ToolStripMenuItem("Open Menu (Insert)", null, (_, _) => onOpenMenu());
            _autoRenewItem = new WinForms.ToolStripMenuItem("Auto-Renew PAINKILLER", null, (_, _) => onToggleAutoRenew())
            {
                Checked = initialAutoRenew
            };
            _soundItem = new WinForms.ToolStripMenuItem("Toggle Sound", null, (_, _) => onToggleSound())
            {
                Checked = !initialMuted
            };
            var cheatsItem = new WinForms.ToolStripMenuItem("Open cheats.json", null, (_, _) => onOpenCheatsFile());
            var exitItem = new WinForms.ToolStripMenuItem("Exit", null, (_, _) => onExit());

            menu.Items.Add(openItem);
            menu.Items.Add(_autoRenewItem);
            menu.Items.Add(_soundItem);
            menu.Items.Add(cheatsItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(exitItem);

            _notifyIcon = new WinForms.NotifyIcon
            {
                Icon = _trayIcon,
                Text = "GTA V Cheat Launcher (Insert)",
                ContextMenuStrip = menu,
                Visible = true
            };

            _notifyIcon.DoubleClick += (_, _) => onOpenMenu();
        }

        public void UpdateMuteState(bool isMuted)
        {
            _soundItem.Checked = !isMuted;
        }

        public void UpdateAutoRenewState(bool enabled)
        {
            _autoRenewItem.Checked = enabled;
        }

        public void ShowWarning(string message)
        {
            try
            {
                _notifyIcon.BalloonTipTitle = "GTA V Cheat Launcher";
                _notifyIcon.BalloonTipText = message ?? string.Empty;
                _notifyIcon.BalloonTipIcon = WinForms.ToolTipIcon.Warning;
                _notifyIcon.ShowBalloonTip(4000);
            }
            catch
            {
                // A balloon failure must never affect the app
            }
        }

        private static Icon LoadEmbeddedIcon()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
                var streamInfo = Application.GetResourceStream(uri);
                if (streamInfo != null)
                {
                    using Stream s = streamInfo.Stream;
                    return new Icon(s);
                }
            }
            catch
            {
                // Fallback to system icon if resource fails
            }
            return SystemIcons.Application;
        }

        public void Dispose()
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _trayIcon.Dispose();
        }
    }
}
