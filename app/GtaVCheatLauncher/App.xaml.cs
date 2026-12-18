using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using GtaVCheatLauncher.Services;
using GtaVCheatLauncher.Setup;

namespace GtaVCheatLauncher
{
    public partial class App : Application
    {
        private Mutex? _instanceMutex;
        private SoundService? _soundService;
        private GlobalHotkeyService? _hotkeyService;
        private TrayIconService? _trayService;
        private MainWindow? _mainWindow;
        private TimerHudWindow? _timerHud;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += (_, args) =>
            {
                CrashLog.Write("dispatcher: " + args.Exception.Message, args.Exception);
                MessageBox.Show(
                    "GTA V Cheat Launcher hit an unexpected error and kept running.\n\n" +
                    args.Exception.Message + "\n\nLog: " + CrashLog.LogPath,
                    Installer.AppDisplayName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                args.Handled = true;
            };

            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                if (args.ExceptionObject is Exception exception)
                {
                    CrashLog.Write("fatal: " + exception.Message, exception);
                }
            };

            switch (Installer.ResolveMode(e.Args))
            {
                case RunMode.UninstallRun:
                    Installer.Uninstall(InstalledDirFromArgs(e.Args));
                    Installer.ScheduleSelfDelete();
                    Shutdown();
                    return;

                case RunMode.Uninstall:
                    RunUninstallFlow();
                    return;

                case RunMode.Install:
                    RunSetupFlow();
                    return;

                default:
                    StartApp();
                    return;
            }
        }

        private static string InstalledDirFromArgs(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i].TrimStart('-', '/').ToLowerInvariant().StartsWith("uninstall-run", StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return Installer.ReadInstalledDir();
        }

        private void RunUninstallFlow()
        {
            string installedDir = Installer.ReadInstalledDir();
            MessageBoxResult answer = MessageBox.Show(
                "Remove " + Installer.AppDisplayName + " and its shortcuts?\n\n" + installedDir,
                "Remove " + Installer.AppDisplayName,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (answer == MessageBoxResult.Yes && !Installer.BeginUninstall(installedDir))
            {
                MessageBox.Show("The uninstaller could not start. Delete the folder manually:\n\n" + installedDir,
                    Installer.AppDisplayName, MessageBoxButton.OK, MessageBoxImage.Error);
            }

            Shutdown();
        }

        private void RunSetupFlow()
        {
            var setup = new SetupWindow();
            setup.ShowDialog();

            if (setup.RunPortable)
            {
                StartApp();
                return;
            }

            Shutdown();
        }

        private void StartApp()
        {
            _instanceMutex = new Mutex(true, "GtaVCheatLauncher_SingleInstance_Mutex", out bool createdNew);
            if (!createdNew)
            {
                Shutdown();
                return;
            }

            var settingsService = new SettingsService();
            var cheatDb = new CheatDatabaseService();
            cheatDb.LoadOrCreateCheats();

            _soundService = new SoundService(settingsService.Current.IsMuted);
            var inputService = new InputService();

            _timerHud = new TimerHudWindow(_soundService, settingsService);
            _timerHud.AutoRenewRequested += async (code, durationSeconds) =>
            {
                // The HUD already waited out the renewal grace window before raising this.
                bool sent = await inputService.SendCheatCodeAsync(code, settingsService.Current.InputDelayMs);
                if (sent)
                {
                    Dispatcher.Invoke(() => _timerHud.StartOrResetTimer(code, durationSeconds));
                }
                else
                {
                    Dispatcher.Invoke(() => _timerHud.StopTimer());
                }
            };

            _mainWindow = new MainWindow(cheatDb, settingsService, _soundService, inputService, _timerHud);

            IntPtr hwnd = new WindowInteropHelper(_mainWindow).EnsureHandle();
            _hotkeyService = new GlobalHotkeyService(hwnd);
            inputService.SetKeyboardBlocker(blocked => _hotkeyService.BlockPhysicalKeyboard = blocked);
            // BeginInvoke, not Invoke: showing a WPF window inside a low-level hook callback
            // blocks the hook past Windows' LowLevelHooksTimeout and gets the hook silently
            // removed, which makes Insert stop working after a few presses.
            _hotkeyService.HotkeyPressed += () => Dispatcher.BeginInvoke(new Action(() => _mainWindow.ToggleMenu()));

            try
            {
            _trayService = new TrayIconService(
                settingsService.Current.IsMuted,
                settingsService.Current.AutoRenewPainkiller,
                onOpenMenu: () => Dispatcher.Invoke(() => _mainWindow.ShowMenu()),
                onToggleAutoRenew: () => Dispatcher.Invoke(() =>
                {
                    bool nextAuto = !settingsService.Current.AutoRenewPainkiller;
                    settingsService.Current.AutoRenewPainkiller = nextAuto;
                    settingsService.Save();
                    _mainWindow.SyncAutoRenewState(nextAuto);
                    _trayService?.UpdateAutoRenewState(nextAuto);
                }),
                onToggleSound: () => Dispatcher.Invoke(() =>
                {
                    bool nextMuted = !settingsService.Current.IsMuted;
                    settingsService.Current.IsMuted = nextMuted;
                    settingsService.Save();
                    _soundService.IsMuted = nextMuted;
                    _mainWindow.SyncMuteState(nextMuted);
                    _trayService?.UpdateMuteState(nextMuted);
                }),
                onOpenCheatsFile: () =>
                {
                    cheatDb.LoadOrCreateCheats();
                    Process.Start(new ProcessStartInfo(cheatDb.CheatsFilePath)
                    {
                        UseShellExecute = true
                    });
                },
                onExit: () => Dispatcher.Invoke(Shutdown));

            }
            catch (Exception ex)
            {
                CrashLog.Write("tray icon unavailable", ex);
            }

            _mainWindow.MuteStateChanged += isMuted => _trayService?.UpdateMuteState(isMuted);
            _mainWindow.AutoRenewStateChanged += enabled => _trayService?.UpdateAutoRenewState(enabled);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _hotkeyService?.Dispose();
            _trayService?.Dispose();
            _soundService?.Dispose();
            _timerHud?.Close();
            _mainWindow?.Close();
            _instanceMutex?.ReleaseMutex();
            _instanceMutex?.Dispose();
            base.OnExit(e);
        }
    }
}
