using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using GtaVCheatLauncher.Services;
using GtaVCheatLauncher.Setup;

namespace GtaVCheatLauncher
{
    public partial class App : Application
    {
        private const string SingleInstanceMutexName = "GtaVCheatLauncher_SingleInstance_Mutex";
        private const string ActivationEventName = "GtaVCheatLauncher_Activate_Event";

        private Mutex? _instanceMutex;
        private bool _ownsInstanceMutex;
        private EventWaitHandle? _activationEvent;
        private Thread? _activationListener;
        private volatile bool _isShuttingDown;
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

        private static void SignalExistingInstance()
        {
            try
            {
                using EventWaitHandle? existing = EventWaitHandle.OpenExisting(ActivationEventName);
                existing.Set();
            }
            catch
            {
                // Existing instance is too old or still starting; nothing more to do.
            }
        }

        private void StartActivationListener()
        {
            try
            {
                _activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName);
                _activationListener = new Thread(() =>
                {
                    while (!_isShuttingDown)
                    {
                        try
                        {
                            if (!_activationEvent.WaitOne(500)) continue;
                            if (_isShuttingDown) break;
                            PostToUi(() => _mainWindow?.ShowMenu());
                        }
                        catch (ObjectDisposedException)
                        {
                            break;
                        }
                        catch (Exception ex)
                        {
                            CrashLog.Write("activation listener", ex);
                        }
                    }
                })
                {
                    IsBackground = true,
                    Name = "GTAHotkeyActivationListener"
                };
                _activationListener.Start();
            }
            catch (Exception ex)
            {
                CrashLog.Write("activation listener start", ex);
            }
        }

        private void StartApp()
        {
            _instanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
            _ownsInstanceMutex = createdNew;
            if (!createdNew)
            {
                SignalExistingInstance();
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
                try
                {
                    bool sent = await inputService.SendCheatCodeAsync(
                        code,
                        settingsService.Current.InputDelayMs,
                        settingsService.Current.ForceEnglishKeyboardLayout);

                    RunOnUi(() =>
                    {
                        if (sent)
                        {
                            _timerHud.StartOrResetTimer(code, durationSeconds);
                        }
                        else
                        {
                            _timerHud.StopTimer();
                            ShowUserMessage(inputService.LastFailureMessage ?? "Auto-renew failed");
                        }
                    });
                }
                catch (Exception ex)
                {
                    CrashLog.Write("auto-renew", ex);
                    RunOnUi(() =>
                    {
                        _timerHud?.StopTimer();
                        ShowUserMessage("Auto-renew failed: " + ex.Message);
                    });
                }
            };

            _mainWindow = new MainWindow(cheatDb, settingsService, _soundService, inputService, _timerHud);

            IntPtr menuHwnd = new WindowInteropHelper(_mainWindow).EnsureHandle();
            IntPtr hudHwnd = new WindowInteropHelper(_timerHud).EnsureHandle();

            _hotkeyService = new GlobalHotkeyService(menuHwnd);
            inputService.SetKeyboardBlocker(blocked => _hotkeyService.BlockPhysicalKeyboard = blocked);
            // BeginInvoke, not Invoke: showing a WPF window inside a low-level hook callback
            // blocks the hook past Windows' LowLevelHooksTimeout and gets the hook silently
            // removed, which makes Insert stop working after a few presses.
            _hotkeyService.HotkeyPressed += () => PostToUi(() => _mainWindow?.ToggleMenu());
            _hotkeyService.MenuKeyPressed += (vk, scanCode, shift, ctrl, alt) =>
                PostToUi(() => _mainWindow?.HandleGlobalKey(vk, scanCode, shift, ctrl, alt));

            _mainWindow.MenuVisibilityChanged += visible =>
            {
                _hotkeyService?.SetMenuCapture(visible, menuHwnd);
            };
            _mainWindow.UserMessage += ShowUserMessage;

            try
            {
                _trayService = new TrayIconService(
                    settingsService.Current.IsMuted,
                    settingsService.Current.AutoRenewPainkiller,
                    onOpenMenu: () => RunOnUi(() => _mainWindow.ShowMenu()),
                    onToggleAutoRenew: () => RunOnUi(() =>
                    {
                        bool nextAuto = !settingsService.Current.AutoRenewPainkiller;
                        settingsService.Current.AutoRenewPainkiller = nextAuto;
                        settingsService.Save();
                        _mainWindow.SyncAutoRenewState(nextAuto);
                        _trayService?.UpdateAutoRenewState(nextAuto);
                    }),
                    onToggleSound: () => RunOnUi(() =>
                    {
                        bool nextMuted = !settingsService.Current.IsMuted;
                        settingsService.Current.IsMuted = nextMuted;
                        settingsService.Save();
                        _soundService.IsMuted = nextMuted;
                        _mainWindow.SyncMuteState(nextMuted);
                        _trayService?.UpdateMuteState(nextMuted);
                    }),
                    onOpenCheatsFile: () => RunOnUi(() =>
                    {
                        try
                        {
                            if (!File.Exists(cheatDb.CheatsFilePath))
                            {
                                cheatDb.LoadOrCreateCheats();
                            }

                            Process.Start(new ProcessStartInfo(cheatDb.CheatsFilePath)
                            {
                                UseShellExecute = true
                            });
                        }
                        catch (Exception ex)
                        {
                            CrashLog.Write("open cheats.json", ex);
                            ShowUserMessage("Could not open cheats.json: " + ex.Message);
                        }
                    }),
                    onExit: () => RunOnUi(() => Shutdown()));

                _mainWindow.MuteStateChanged += isMuted => _trayService?.UpdateMuteState(isMuted);
                _mainWindow.AutoRenewStateChanged += enabled => _trayService?.UpdateAutoRenewState(enabled);
            }
            catch (Exception ex)
            {
                CrashLog.Write("tray icon unavailable", ex);
            }

            StartActivationListener();
        }

        private void PostToUi(Action action)
        {
            try
            {
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                Dispatcher.BeginInvoke(action);
            }
            catch (Exception ex)
            {
                CrashLog.Write("PostToUi", ex);
            }
        }

        private void RunOnUi(Action action)
        {
            try
            {
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                if (Dispatcher.CheckAccess())
                {
                    action();
                }
                else
                {
                    Dispatcher.BeginInvoke(action);
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("RunOnUi", ex);
            }
        }

        private void ShowUserMessage(string message)
        {
            CrashLog.Write("user-message: " + message);
            _trayService?.ShowWarning(message);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _isShuttingDown = true;
            try
            {
                _activationEvent?.Set();
            }
            catch
            {
                // Ignore disposed signal
            }

            _hotkeyService?.Dispose();
            _trayService?.Dispose();
            _soundService?.Dispose();

            if (_timerHud != null)
            {
                _timerHud.Close();
            }

            if (_mainWindow != null)
            {
                _mainWindow.PrepareForExit();
                _mainWindow.Close();
            }

            try
            {
                _activationListener?.Join(1000);
            }
            catch
            {
                // Ignore thread join errors during shutdown
            }

            _activationEvent?.Dispose();
            if (_ownsInstanceMutex)
            {
                try
                {
                    _instanceMutex?.ReleaseMutex();
                }
                catch
                {
                    // Ignore if mutex ownership was already lost.
                }
            }
            _instanceMutex?.Dispose();
            base.OnExit(e);
        }
    }
}
