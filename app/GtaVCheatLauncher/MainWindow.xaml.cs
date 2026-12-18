using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GtaVCheatLauncher.Models;
using GtaVCheatLauncher.Services;

namespace GtaVCheatLauncher
{
    public partial class MainWindow : Window
    {
        private const uint KLF_ACTIVATE = 0x00000001;

        private static readonly SolidColorBrush ActiveGameBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0xCC, 0x71));
        private static readonly SolidColorBrush DesktopBrush = new SolidColorBrush(Color.FromRgb(0x6C, 0x6C, 0x75));
        private static readonly SolidColorBrush PillOffBg = new SolidColorBrush(Color.FromRgb(0x14, 0x1F, 0x2B));
        private static readonly SolidColorBrush PillOffBorder = new SolidColorBrush(Color.FromRgb(0x2C, 0x38, 0x49));
        private static readonly SolidColorBrush PillOffText = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xB2));
        private static readonly SolidColorBrush PillOnBg = new SolidColorBrush(Color.FromRgb(0x17, 0x2A, 0x1E));
        private static readonly SolidColorBrush StatusPillOnBg = new SolidColorBrush(Color.FromRgb(0x14, 0x28, 0x1C));
        private static readonly SolidColorBrush StatusPillOnBorder = new SolidColorBrush(Color.FromRgb(0x35, 0x6B, 0x47));
        private static readonly SolidColorBrush StatusPillOffBg = new SolidColorBrush(Color.FromRgb(0x14, 0x1C, 0x25));
        private static readonly SolidColorBrush StatusPillOffBorder = new SolidColorBrush(Color.FromRgb(0x28, 0x34, 0x43));
        private static readonly CultureInfo EnUsCulture = new CultureInfo("en-US");

        private readonly CheatDatabaseService _cheatDb;
        private readonly SettingsService _settingsService;
        private readonly SoundService _soundService;
        private readonly InputService _inputService;
        private readonly TimerHudWindow _timerHud;

        private List<CheatItem> _allCheats = new List<CheatItem>();
        private DateTime _lastCheatsWriteUtc = DateTime.MinValue;
        private string _selectedCategory = "All";
        private bool _isInitializing = true;
        private DateTime _menuOpenedAtUtc = DateTime.MinValue;
        private bool _isSendingCheat;
        private bool _isClosingAllowed;

        public event Action<bool>? MuteStateChanged;
        public event Action<bool>? AutoRenewStateChanged;
        public event Action<string>? UserMessage;

        public MainWindow(
            CheatDatabaseService cheatDb,
            SettingsService settingsService,
            SoundService soundService,
            InputService inputService,
            TimerHudWindow timerHud)
        {
            InitializeComponent();
            _cheatDb = cheatDb;
            _settingsService = settingsService;
            _soundService = soundService;
            _inputService = inputService;
            _timerHud = timerHud;

            LoadSettingsIntoUi();
            ReloadCheatsIfChanged(force: true);
            _isInitializing = false;
        }

        private static int Clamp(int value, int min, int max)
        {
            return value < min ? min : value > max ? max : value;
        }

        private static bool ContainsIgnoreCase(string? text, string query)
        {
            return text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void LoadSettingsIntoUi()
        {
            UpdateMuteIcon(_settingsService.Current.IsMuted);
            SyncAutoRenewState(_settingsService.Current.AutoRenewPainkiller);
            DelaySlider.Value = Clamp(_settingsService.Current.InputDelayMs, 15, 300);
            DelayValueText.Text = $"{(int)DelaySlider.Value} ms";
            GraceSlider.Value = Clamp(_settingsService.Current.RenewGraceSeconds, 1, 15);
            GraceValueText.Text = $"{(int)GraceSlider.Value} s";
            HudLockCheckBox.IsChecked = _settingsService.Current.HudLocked;
            AutoSwitchLayoutCheckBox.IsChecked = _settingsService.Current.AutoSwitchKeyboardLayout;
        }

        public void ReloadCheatsIfChanged(bool force = false)
        {
            DateTime writeUtc = File.Exists(_cheatDb.CheatsFilePath)
                ? File.GetLastWriteTimeUtc(_cheatDb.CheatsFilePath)
                : DateTime.MinValue;

            if (!force && writeUtc == _lastCheatsWriteUtc && _allCheats.Count > 0)
            {
                return;
            }

            _lastCheatsWriteUtc = writeUtc;
            _allCheats = _cheatDb.LoadOrCreateCheats();
            ApplyFilter();
        }

        public void ToggleMenu()
        {
            if (IsVisible)
            {
                HideMenu();
            }
            else
            {
                ShowMenu();
            }
        }

        public void ShowMenu()
        {
            try
            {
                ReloadCheatsIfChanged();
                UpdateGameStatusIndicator();
                SettingsPopover.Visibility = Visibility.Collapsed;

                if (!IsVisible)
                {
                    Opacity = 0;
                    Show();
                    AnimateIn();
                }

                ForceForegroundOverlay();
                ForceEnglishInputLayout();
                Activate();
                SearchBox.Focus();
                SearchBox.SelectAll();
                Keyboard.Focus(SearchBox);
                Opacity = 1;

                _menuOpenedAtUtc = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                CrashLog.Write("ShowMenu", ex);
                UserMessage?.Invoke("Could not open the menu: " + ex.Message);
            }
        }

        private void AnimateIn()
        {
            var duration = TimeSpan.FromMilliseconds(150);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

            var opacity = new DoubleAnimation(0, 1, duration) { EasingFunction = ease };
            BeginAnimation(OpacityProperty, opacity);

            if (RootScale != null)
            {
                var scaleX = new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease };
                var scaleY = new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease };
                RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
                RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
            }
        }

        public void HideMenu()
        {
            try
            {
                SettingsPopover.Visibility = Visibility.Collapsed;
                if (IsVisible)
                {
                    Hide();
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("HideMenu", ex);
            }
        }

        public void PrepareForExit()
        {
            _isClosingAllowed = true;
            HideMenu();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_isClosingAllowed)
            {
                // Alt+F4 / close request: never destroy the menu; hide it so Insert can
                // reopen it. Only tray Exit (PrepareForExit) really closes the window.
                e.Cancel = true;
                HideMenu();
                return;
            }

            base.OnClosing(e);
        }

        public void SyncMuteState(bool isMuted)
        {
            UpdateMuteIcon(isMuted);
        }

        public void SyncAutoRenewState(bool enabled)
        {
            bool prevInit = _isInitializing;
            _isInitializing = true;
            AutoRenewCheckBox.IsChecked = enabled;
            _isInitializing = prevInit;

            if (enabled)
            {
                AutoRenewButton.Background = PillOnBg;
                AutoRenewButton.BorderBrush = ActiveGameBrush;
                AutoRenewButtonText.Foreground = ActiveGameBrush;
                AutoRenewButtonText.Text = "∞ ON";
            }
            else
            {
                AutoRenewButton.Background = PillOffBg;
                AutoRenewButton.BorderBrush = PillOffBorder;
                AutoRenewButtonText.Foreground = PillOffText;
                AutoRenewButtonText.Text = "∞ Auto";
            }

            _timerHud.RefreshAutoRenewBadge();
        }

        /// <summary>
        /// Switches only the launcher's own WPF thread to en-US so the search box accepts
        /// Latin input even when the user's keyboard layout is Arabic. GTA V's layout is
        /// handled separately by KeyboardLayoutService while typing.
        /// </summary>
        private static void ForceEnglishInputLayout()
        {
            try
            {
                InputLanguageManager.Current.CurrentInputLanguage = EnUsCulture;
                IntPtr hkl = LoadKeyboardLayout("00000409", KLF_ACTIVATE);
                if (hkl != IntPtr.Zero)
                {
                    ActivateKeyboardLayout(hkl, 0);
                }
            }
            catch
            {
                // Ignore if the system lacks en-US.
            }
        }

        private void UpdateMuteIcon(bool isMuted)
        {
            MuteIconText.Text = isMuted ? "\uE74F" : "\uE767";
            MuteButton.ToolTip = isMuted ? "Sound muted (click to unmute)" : "Sound on (click to mute)";
        }

        private void UpdateGameStatusIndicator()
        {
            bool running = InputService.IsGtaRunning();
            GameStatusDot.Fill = running ? ActiveGameBrush : DesktopBrush;
            GameStatusPill.Background = running ? StatusPillOnBg : StatusPillOffBg;
            GameStatusPill.BorderBrush = running ? StatusPillOnBorder : StatusPillOffBorder;
            GameStatusText.Text = running ? "IN GAME" : "DESKTOP";
            GameStatusText.Foreground = running ? ActiveGameBrush : DesktopBrush;
        }

        private void ApplyFilter()
        {
            string query = (SearchBox.Text ?? string.Empty).Trim();

            IEnumerable<CheatItem> filtered = _allCheats;

            if (!string.Equals(_selectedCategory, "All", StringComparison.OrdinalIgnoreCase))
            {
                filtered = filtered.Where(c =>
                    string.Equals(c.Category, _selectedCategory, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrEmpty(query))
            {
                filtered = filtered.Where(c =>
                    ContainsIgnoreCase(c.Name, query) ||
                    ContainsIgnoreCase(c.Code, query) ||
                    ContainsIgnoreCase(c.Description, query));
            }

            List<CheatItem> items = filtered.ToList();
            if (string.Equals(_selectedCategory, "All", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrEmpty(query))
            {
                items = CheatDatabaseService.OrderForAll(items);
            }

            CheatList.ItemsSource = items;

            bool hasFilters = !string.Equals(_selectedCategory, "All", StringComparison.OrdinalIgnoreCase) ||
                              !string.IsNullOrEmpty(query);
            ResultCountText.Text = hasFilters
                ? $"{items.Count} of {_allCheats.Count} cheats"
                : $"{items.Count} cheat{(items.Count == 1 ? string.Empty : "s")}";

            bool empty = items.Count == 0;
            EmptyStatePanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            EmptyStateHint.Text = _allCheats.Count == 0
                ? "Add cheats to cheats.json from the tray menu"
                : "Try another search or category";

            if (!empty)
            {
                CheatList.SelectedIndex = 0;
                CheatList.ScrollIntoView(items[0]);
            }
            else
            {
                CheatList.SelectedIndex = -1;
            }
        }

        private async Task ActivateSelectedCheatAsync()
        {
            if (_isSendingCheat) return;

            if (CheatList.SelectedItem is not CheatItem cheat)
            {
                if (CheatList.Items.Count > 0 && CheatList.Items[0] is CheatItem first)
                {
                    cheat = first;
                }
                else
                {
                    return;
                }
            }

            _isSendingCheat = true;
            try
            {
                _soundService.PlayActivationTick();
                HideMenu();

                bool sent = await _inputService.SendCheatCodeAsync(
                    cheat.Code,
                    _settingsService.Current.InputDelayMs,
                    _settingsService.Current.AutoSwitchKeyboardLayout);

                if (sent)
                {
                    if (cheat.DurationSeconds is int duration && duration > 0)
                    {
                        _timerHud.StartOrResetTimer(cheat.Code, duration);
                    }
                    else
                    {
                        _timerHud.ShowConfirmation(cheat.Code);
                    }
                }
                else
                {
                    string message = _inputService.LastFailureMessage ?? "Cheat was not sent";
                    _timerHud.ShowFailure(message);
                    UserMessage?.Invoke(message);
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("ActivateSelectedCheatAsync", ex);
                _timerHud.ShowFailure("Cheat was not sent");
                UserMessage?.Invoke("Cheat failed: " + ex.Message);
            }
            finally
            {
                _isSendingCheat = false;
            }
        }

        private void SetAutoRenew(bool enabled)
        {
            _settingsService.Current.AutoRenewPainkiller = enabled;
            _settingsService.Save();
            SyncAutoRenewState(enabled);
            AutoRenewStateChanged?.Invoke(enabled);
        }

        private void MoveSelection(int delta)
        {
            if (CheatList.Items.Count == 0) return;

            int current = CheatList.SelectedIndex;
            if (current < 0) current = 0;
            int next = Clamp(current + delta, 0, CheatList.Items.Count - 1);
            CheatList.SelectedIndex = next;
            CheatList.ScrollIntoView(CheatList.SelectedItem);
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Insert && (DateTime.UtcNow - _menuOpenedAtUtc).TotalMilliseconds < 400)
            {
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape)
            {
                if (SettingsPopover.Visibility == Visibility.Visible)
                {
                    SettingsPopover.Visibility = Visibility.Collapsed;
                }
                else
                {
                    HideMenu();
                }

                e.Handled = true;
                return;
            }

            if (e.Key == Key.Insert)
            {
                HideMenu();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Down || e.Key == Key.Up)
            {
                MoveSelection(e.Key == Key.Down ? 1 : -1);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter)
            {
                // Never fire a cheat while the settings panel is open.
                if (SettingsPopover.Visibility != Visibility.Visible)
                {
                    _ = ActivateSelectedCheatAsync();
                }

                e.Handled = true;
            }
        }

        private void SearchBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            ForceEnglishInputLayout();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            bool empty = string.IsNullOrEmpty(SearchBox.Text);
            SearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            ClearSearchButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            ApplyFilter();
        }

        private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Clear();
            SearchBox.Focus();
        }

        private void CategoryPill_Checked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            if (sender is RadioButton rb)
            {
                string? category = rb.Tag as string ?? rb.Content as string;
                if (!string.IsNullOrEmpty(category))
                {
                    _selectedCategory = category!;
                    ApplyFilter();
                }
            }
        }

        private void CheatList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject dep)
            {
                var item = ItemsControl.ContainerFromElement(CheatList, dep) as ListBoxItem;
                if (item?.DataContext is CheatItem)
                {
                    CheatList.SelectedItem = item.DataContext;
                    _ = ActivateSelectedCheatAsync();
                }
            }
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch
                {
                    // Ignore drag errors on a freshly shown window.
                }
            }
        }

        private void AutoRenewButton_Click(object sender, RoutedEventArgs e)
        {
            SetAutoRenew(!_settingsService.Current.AutoRenewPainkiller);
        }

        private void AutoRenewCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            SetAutoRenew(AutoRenewCheckBox.IsChecked == true);
        }

        private void MuteButton_Click(object sender, RoutedEventArgs e)
        {
            bool nextMuted = !_settingsService.Current.IsMuted;
            _settingsService.Current.IsMuted = nextMuted;
            _settingsService.Save();
            _soundService.IsMuted = nextMuted;
            UpdateMuteIcon(nextMuted);
            MuteStateChanged?.Invoke(nextMuted);
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            SettingsPopover.Visibility = SettingsPopover.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void SettingsCloseButton_Click(object sender, RoutedEventArgs e)
        {
            SettingsPopover.Visibility = Visibility.Collapsed;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            HideMenu();
        }

        private void DelaySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isInitializing) return;
            int val = (int)e.NewValue;
            DelayValueText.Text = $"{val} ms";
            _settingsService.Current.InputDelayMs = val;
            _settingsService.Save();
        }

        private void GraceSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isInitializing) return;

            int seconds = (int)e.NewValue;
            GraceValueText.Text = seconds + " s";
            _settingsService.Current.RenewGraceSeconds = seconds;
            _settingsService.Save();
        }

        private void HudLockCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            bool locked = HudLockCheckBox.IsChecked == true;
            _timerHud.SetLocked(locked);
        }

        private void AutoSwitchLayoutCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _settingsService.Current.AutoSwitchKeyboardLayout = AutoSwitchLayoutCheckBox.IsChecked == true;
            _settingsService.Save();
        }

        private void ResetHudButton_Click(object sender, RoutedEventArgs e)
        {
            _timerHud.ResetPosition();
        }

        private void ForceForegroundOverlay()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            IntPtr fgHwnd = GetForegroundWindow();
            uint fgThread = fgHwnd != IntPtr.Zero ? GetWindowThreadProcessId(fgHwnd, out _) : 0;
            uint curThread = GetCurrentThreadId();

            if (fgThread != 0 && fgThread != curThread)
            {
                AttachThreadInput(curThread, fgThread, true);
                SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040);
                SetForegroundWindow(hwnd);
                AttachThreadInput(curThread, fgThread, false);
            }
            else
            {
                SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040);
                SetForegroundWindow(hwnd);
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint flags);
    }
}
