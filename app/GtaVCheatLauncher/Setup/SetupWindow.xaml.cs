using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace GtaVCheatLauncher.Setup
{
    public partial class SetupWindow : Window
    {
        private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x92, 0x98, 0xA2));
        private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x2E, 0xCC, 0x71));
        private static readonly Brush Error = new SolidColorBrush(Color.FromRgb(0xE8, 0x60, 0x60));

        private bool _busy;

        public SetupWindow()
        {
            InitializeComponent();

            PathBox.Text = Installer.DefaultInstallDir;

            if (File.Exists(Installer.InstalledExePath))
            {
                InstallButton.Content = "Reinstall";
                StatusText.Text = "Already installed — setup will overwrite the existing copy.";
            }
        }

        /// <summary>True when the user asked to start the app without installing it.</summary>
        public bool RunPortable { get; private set; }

        /// <summary>True when the files were installed successfully.</summary>
        public bool Installed { get; private set; }

        public string InstalledDirectory { get; private set; } = string.Empty;

        private void OnBrowseClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "Choose where to install " + Installer.AppDisplayName;
                dialog.SelectedPath = Directory.Exists(PathBox.Text) ? PathBox.Text : Installer.DefaultInstallDir;
                dialog.ShowNewFolderButton = true;

                var owner = new WindowHandleWrapper(new WindowInteropHelper(this).Handle);
                if (dialog.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK)
                {
                    PathBox.Text = dialog.SelectedPath;
                }
            }
        }

        private sealed class WindowHandleWrapper : System.Windows.Forms.IWin32Window
        {
            public WindowHandleWrapper(IntPtr handle)
            {
                Handle = handle;
            }

            public IntPtr Handle { get; }
        }

        private async void OnInstallClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            string targetDir = PathBox.Text.Trim();
            if (targetDir.Length == 0)
            {
                SetStatus("Choose an install folder first.", Error);
                return;
            }

            try
            {
                Path.GetFullPath(targetDir);
            }
            catch (Exception)
            {
                SetStatus("That folder path is not valid.", Error);
                return;
            }

            SetBusy(true);
            SetStatus("Installing…", Dim);

            bool desktop = DesktopCheck.IsChecked == true;
            bool startMenu = StartMenuCheck.IsChecked == true;
            bool launch = LaunchCheck.IsChecked == true;

            var reporter = new Progress<(int Percent, string Status)>(update =>
            {
                Progress.Value = Math.Min(100, Math.Max(0, update.Percent));
                StatusText.Text = update.Status;
            });

            try
            {
                await Task.Run(() => Installer.Install(targetDir, desktop, startMenu, reporter));

                Installed = true;
                InstalledDirectory = Path.GetFullPath(targetDir);
                Progress.Value = 100;
                SetStatus("Installed to " + InstalledDirectory, Accent);

                InstallButton.Content = "Close";
                InstallButton.Click -= OnInstallClick;
                InstallButton.Click += (_, _) => Close();
                CloseButton.Visibility = Visibility.Collapsed;
                PortableButton.Visibility = Visibility.Collapsed;
                FooterText.Text = "Press Insert in game to open the menu. Uninstall from Settings → Apps.";
                SetBusy(false);

                if (launch)
                {
                    Installer.Launch(InstalledDirectory);
                    Close();
                }
            }
            catch (Exception ex)
            {
                SetStatus("Install failed: " + ex.Message, Error);
                Progress.Value = 0;
                SetBusy(false);
            }
        }

        private void OnPortableClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            RunPortable = true;
            Close();
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            Close();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            InstallButton.IsEnabled = !busy;
            CloseButton.IsEnabled = !busy;
            PortableButton.IsEnabled = !busy;
            PathSection.IsEnabled = !busy;
            OptionsSection.IsEnabled = !busy;
        }

        private void SetStatus(string message, Brush brush)
        {
            StatusText.Text = message;
            StatusText.Foreground = brush;
        }
    }
}
