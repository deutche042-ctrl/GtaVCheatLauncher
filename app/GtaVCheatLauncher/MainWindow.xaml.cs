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
using GtaVCheatLauncher.Models;
using GtaVCheatLauncher.Services;

namespace GtaVCheatLauncher
{
    public partial class MainWindow : Window
    {
        private const uint KLF_ACTIVATE = 0x00000001;

        private static readonly SolidColorBrush ActiveGameBrush = new(Color.FromRgb(0x2E, 0xCC, 0x71));
        private static readonly SolidColorBrush DesktopBrush = new(Color.FromRgb(0x6C, 0x6C, 0x75));
        private static readonly SolidColorBrush PillOffBg = new(Color.FromRgb(0x1C, 0x1C, 0x21));
        private static readonly SolidColorBrush PillOffBorder = new(Color.FromRgb(0x2C, 0x2C, 0x35));
        private static readonly SolidColorBrush PillOffText = new(Color.FromRgb(0x9A, 0x9A, 0xA6));
        private static readonly SolidColorBrush PillOnBg = new(Color.FromRgb(0x17, 0x2A, 0x1E));
        private static readonly CultureInfo EnUsCulture = new("en-US");

        private readonly CheatDatabaseService _cheatDb;
        private readonly SettingsService _settingsService;
        private readonly SoundService _soundService;
        private readonly InputService _inputService;
        private readonly TimerHudWindow _timerHud;

        private List<CheatItem> _allCheats = new();
        private DateTime _lastCheatsWriteUtc = DateTime.MinValue;
        private string _selectedCategory = "All";
        private bool _isInitializing = true;
        private DateTime _menuOpenedAtUtc = DateTime.MinValue;

        public event Action<bool>? MuteStateChanged;
        public event Action<bool>? AutoRenewStateChanged;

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

        private void LoadSettingsIntoUi()
        {
            UpdateMuteIcon(_settingsService.Current.IsMuted);
            SyncAutoRenewState(_settingsService.Current.AutoRenewPainkiller);
            DelaySlider.Value = _settingsService.Current.InputDelayMs;
            DelayValueText.Text = $"{_settingsService.Current.InputDelayMs} ms";
            HudLockCheckBox.IsChecked = _settingsService.Current.HudLocked;
            GraceSlider.Value = Math.Clamp(_settingsService.Current.RenewGraceSeconds, 1, 30);
            GraceValueText.Text = _settingsService.Current.RenewGraceSeconds + " s";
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
            ReloadCheatsIfChanged();
            UpdateGameStatusIndicator();
            SettingsPopover.Visibility = Visibility.Collapsed;

            Show();
            ForceForegroundOverlay();
            ForceEnglishInputLayout();
            Activate();
            SearchBox.Focus();
            SearchBox.SelectAll();
            Keyboard.Focus(SearchBox);

            _menuOpenedAtUtc = DateTime.UtcNow;
        }

        public void HideMenu()
        {
            SettingsPopover.Visibility = Visibility.Collapsed;
            Hide();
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
                AutoRenewButtonText.Text = "∞ Auto ON";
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
                // Ignore if system lacks en-US layout
            }
        }

        private void UpdateMuteIcon(bool isMuted)
        {
            MuteIconText.Text = isMuted ? "🔇" : "🔊";
            MuteButton.ToolTip = isMuted ? "Sound Muted (Click to Unmute)" : "Sound On (Click to Mute)";
        }

        private void UpdateGameStatusIndicator()
        {
            bool running = InputService.IsGtaRunning();
            GameStatusDot.Background = running ? ActiveGameBrush : DesktopBrush;
            GameStatusText.Text = running ? "• GTA V" : "• Desktop";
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
                    c.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    c.Code.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    c.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            List<CheatItem> items = filtered.ToList();
            if (string.Equals(_selectedCategory, "All", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrEmpty(query))
            {
                items = CheatDatabaseService.OrderForAll(items);
            }

            CheatList.ItemsSource = items;

            if (items.Count > 0)
            {
                CheatList.SelectedIndex = 0;
                CheatList.ScrollIntoView(items[0]);
            }
        }

        private async Task ActivateSelectedCheatAsync()
        {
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

            _soundService.PlayActivationTick();
            HideMenu();

            await _inputService.SendCheatCodeAsync(cheat.Code, _settingsService.Current.InputDelayMs);

            if (cheat.DurationSeconds is int duration && duration > 0)
            {
                _timerHud.StartOrResetTimer(cheat.Code, duration);
            }
            else
            {
                _timerHud.ShowConfirmation(cheat.Code);
            }
        }

        private void SetAutoRenew(bool enabled)
        {
            _settingsService.Current.AutoRenewPainkiller = enabled;
            _settingsService.Save();
            SyncAutoRenewState(enabled);
            AutoRenewStateChanged?.Invoke(enabled);
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // The Insert that opened the menu can still arrive here on some setups (tray
            // click + hotkey race); ignore it briefly instead of closing the menu at once.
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

            if (e.Key == Key.Down)
            {
                if (CheatList.Items.Count > 0)
                {
                    int next = Math.Min(CheatList.SelectedIndex + 1, CheatList.Items.Count - 1);
                    CheatList.SelectedIndex = next;
                    CheatList.ScrollIntoView(CheatList.SelectedItem);
                }
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Up)
            {
                if (CheatList.Items.Count > 0)
                {
                    int prev = Math.Max(CheatList.SelectedIndex - 1, 0);
                    CheatList.SelectedIndex = prev;
                    CheatList.ScrollIntoView(CheatList.SelectedItem);
                }
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter)
            {
                // Never fire a cheat while the settings popover is open.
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
            if (sender is RadioButton rb && rb.Content is string category)
            {
                _selectedCategory = category;
                ApplyFilter();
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
                DragMove();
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
