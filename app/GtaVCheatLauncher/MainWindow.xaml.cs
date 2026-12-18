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
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;
        private const uint KLF_ACTIVATE = 0x00000001;

        private static readonly SolidColorBrush ActiveGameBrush = new(Color.FromRgb(0x2E, 0xCC, 0x71));
        private static readonly SolidColorBrush DesktopBrush = new(Color.FromRgb(0x6C, 0x6C, 0x75));
        private static readonly SolidColorBrush PillOffBg = new(Color.FromRgb(0x1C, 0x1C, 0x21));
        private static readonly SolidColorBrush PillOffBorder = new(Color.FromRgb(0x2C, 0x2C, 0x35));
        private static readonly SolidColorBrush PillOffText = new(Color.FromRgb(0x9A, 0x9A, 0xA6));
        private static readonly SolidColorBrush PillOnBg = new(Color.FromRgb(0x17, 0x2A, 0x1E));
        private static readonly SolidColorBrush StatusPillOnBg = new(Color.FromRgb(0x16, 0x2A, 0x1D));
        private static readonly SolidColorBrush StatusPillOnBorder = new(Color.FromRgb(0x35, 0x6B, 0x47));
        private static readonly SolidColorBrush StatusPillOffBg = new(Color.FromRgb(0x1A, 0x20, 0x29));
        private static readonly SolidColorBrush StatusPillOffBorder = new(Color.FromRgb(0x2B, 0x35, 0x44));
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
        private bool _isSendingCheat;
        private bool _menuOpenNotified;
        private bool _replaceSearchOnNextChar = true;
        private bool _isClosingAllowed;

        public event Action<bool>? MuteStateChanged;
        public event Action<bool>? AutoRenewStateChanged;
        public event Action<bool>? MenuVisibilityChanged;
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

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ApplyNoActivateWindowStyle();

            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                source.AddHook(WndProcHook);
            }
        }

        private void ApplyNoActivateWindowStyle()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            exStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_MOUSEACTIVATE)
            {
                // The overlay is a non-activating topmost window: clicking it must operate
                // its controls without ever taking foreground focus away from GTA V.
                handled = true;
                return new IntPtr(MA_NOACTIVATE);
            }

            return IntPtr.Zero;
        }

        private void LoadSettingsIntoUi()
        {
            UpdateMuteIcon(_settingsService.Current.IsMuted);
            SyncAutoRenewState(_settingsService.Current.AutoRenewPainkiller);
            DelaySlider.Value = Math.Clamp(_settingsService.Current.InputDelayMs, 15, 250);
            DelayValueText.Text = $"{(int)DelaySlider.Value} ms";
            HudLockCheckBox.IsChecked = _settingsService.Current.HudLocked;
            ForceEnglishCheckBox.IsChecked = _settingsService.Current.ForceEnglishKeyboardLayout;
            GraceSlider.Value = Math.Clamp(_settingsService.Current.RenewGraceSeconds, 1, 15);
            GraceValueText.Text = $"{(int)GraceSlider.Value} s";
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
                    Show();
                }

                ApplyNoActivateWindowStyle();
                ForceEnglishInputLayout();
                _replaceSearchOnNextChar = true;
                SearchBox.SelectAll();
                _menuOpenedAtUtc = DateTime.UtcNow;

                if (!_menuOpenNotified)
                {
                    _menuOpenNotified = true;
                    MenuVisibilityChanged?.Invoke(true);
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("ShowMenu", ex);
                UserMessage?.Invoke("Could not open the menu: " + ex.Message);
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
            finally
            {
                if (_menuOpenNotified)
                {
                    _menuOpenNotified = false;
                    MenuVisibilityChanged?.Invoke(false);
                }
            }
        }

        /// <summary>
        /// Called by GlobalHotkeyService on the hook thread (already marshalled to the WPF
        /// dispatcher by App) for keys captured while the overlay is visible. The overlay is
        /// non-activating, so all navigation and search input arrives here instead of through
        /// WPF routed events, regardless of which window Windows thinks is in front.
        /// </summary>
        public void HandleGlobalKey(int vkCode, int scanCode, bool shift, bool ctrl, bool alt)
        {
            try
            {
                if (!IsVisible) return;

                // Alt+F4: hide the overlay instead of letting the game close.
                if (vkCode == 0x73 && alt)
                {
                    HideMenu();
                    return;
                }

                if (vkCode == 0x1B) // Escape
                {
                    if (SettingsPopover.Visibility == Visibility.Visible)
                    {
                        SettingsPopover.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        HideMenu();
                    }
                    return;
                }

                if (vkCode == 0x26) // Up
                {
                    MoveSelection(-1);
                    return;
                }

                if (vkCode == 0x28) // Down
                {
                    MoveSelection(1);
                    return;
                }

                if (vkCode == 0x0D) // Enter
                {
                    if (SettingsPopover.Visibility != Visibility.Visible)
                    {
                        _ = ActivateSelectedCheatAsync();
                    }
                    return;
                }

                // Everything below edits the search box, so do nothing while the settings
                // popover is open.
                if (SettingsPopover.Visibility == Visibility.Visible)
                {
                    return;
                }

                if (vkCode == 0x08) // Backspace
                {
                    if (_replaceSearchOnNextChar)
                    {
                        SearchBox.Text = string.Empty;
                        _replaceSearchOnNextChar = false;
                    }
                    else if (SearchBox.Text.Length > 0)
                    {
                        SearchBox.Text = SearchBox.Text.Substring(0, SearchBox.Text.Length - 1);
                    }

                    SearchBox.CaretIndex = SearchBox.Text.Length;
                    return;
                }

                if (ctrl)
                {
                    if (vkCode == 0x41) // Ctrl+A
                    {
                        SearchBox.SelectAll();
                        _replaceSearchOnNextChar = true;
                    }
                    return;
                }

                // Resolve the character from the physical scan code, not from the active
                // keyboard layout: an Arabic layout still types English cheat searches.
                char? typed = KeyLayoutMapper.CharFromKey(vkCode, (ushort)(scanCode & 0xFFFF), shift);
                if (typed.HasValue)
                {
                    if (_replaceSearchOnNextChar)
                    {
                        SearchBox.Text = string.Empty;
                        _replaceSearchOnNextChar = false;
                    }

                    SearchBox.Text += typed.Value;
                    SearchBox.CaretIndex = SearchBox.Text.Length;
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("HandleGlobalKey", ex);
            }
        }

        private void MoveSelection(int delta)
        {
            if (CheatList.Items.Count == 0) return;

            int current = CheatList.SelectedIndex;
            if (current < 0) current = 0;
            int next = Math.Clamp(current + delta, 0, CheatList.Items.Count - 1);
            CheatList.SelectedIndex = next;
            CheatList.ScrollIntoView(CheatList.SelectedItem);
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
                // Alt+F4 / close request: never destroy the overlay; hide it so Insert can
                // reopen it. Only tray Exit (PrepareForExit) actually closes the window.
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
            MuteIconText.Text = isMuted ? "\uE74F" : "\uE767";
            MuteButton.ToolTip = isMuted ? "Sound Muted (Click to Unmute)" : "Sound On (Click to Mute)";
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
                    _settingsService.Current.ForceEnglishKeyboardLayout);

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

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Fallback path when the menu is keyboard-active (for example if the hook could
            // not be installed). The primary path is HandleGlobalKey via GlobalHotkeyService.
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
            _replaceSearchOnNextChar = false;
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
                    _selectedCategory = category;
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
                    // Dragging is best-effort on a non-activating window.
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

        private void ForceEnglishCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _settingsService.Current.ForceEnglishKeyboardLayout = ForceEnglishCheckBox.IsChecked == true;
            _settingsService.Save();
        }

        private void ResetHudButton_Click(object sender, RoutedEventArgs e)
        {
            _timerHud.ResetPosition();
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint flags);
    }
}
