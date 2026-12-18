using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GtaVCheatLauncher.Services;

namespace GtaVCheatLauncher
{
    public partial class TimerHudWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private static readonly SolidColorBrush AccentGreen = new SolidColorBrush(Color.FromRgb(0x2E, 0xCC, 0x71));
        private static readonly SolidColorBrush WarningAmber = new SolidColorBrush(Color.FromRgb(0xF5, 0xA5, 0x24));
        private static readonly SolidColorBrush UrgentRed = new SolidColorBrush(Color.FromRgb(0xF0, 0x56, 0x4A));
        private static readonly SolidColorBrush BorderGreen = new SolidColorBrush(Color.FromArgb(0x88, 0x2E, 0xCC, 0x71));
        private static readonly SolidColorBrush BorderAmber = new SolidColorBrush(Color.FromArgb(0x99, 0xF5, 0xA5, 0x24));
        private static readonly SolidColorBrush BorderRed = new SolidColorBrush(Color.FromArgb(0xAA, 0xF0, 0x56, 0x4A));
        private static readonly SolidColorBrush OrbRingGreen = new SolidColorBrush(Color.FromArgb(0x66, 0x2E, 0xCC, 0x71));
        private static readonly SolidColorBrush OrbRingAmber = new SolidColorBrush(Color.FromArgb(0x77, 0xF5, 0xA5, 0x24));
        private static readonly SolidColorBrush OrbRingRed = new SolidColorBrush(Color.FromArgb(0x99, 0xF0, 0x56, 0x4A));
        private static readonly SolidColorBrush SoftGreenText = new SolidColorBrush(Color.FromRgb(0x8A, 0xF7, 0xB6));
        private static readonly SolidColorBrush SoftAmberText = new SolidColorBrush(Color.FromRgb(0xFF, 0xD2, 0x8A));
        private static readonly SolidColorBrush SoftRedText = new SolidColorBrush(Color.FromRgb(0xFF, 0xA3, 0x9B));

        private readonly DispatcherTimer _timer;
        private readonly SoundService _soundService;
        private readonly SettingsService _settingsService;

        private string _activeCode = string.Empty;
        private int _activeDurationSeconds;
        private int _remainingSeconds;
        private bool _isTimerRunning;
        private bool _isLocked;
        private IntPtr _hwnd;

        // The countdown is driven by a wall clock, not by timer ticks: DispatcherTimer drifts,
        // and a countdown that ends before the game's effect is still running makes the
        // renewal toggle invincibility OFF instead of refreshing it.
        private DateTime _endsAtUtc;
        private DateTime _renewAtUtc;
        private bool _renewPending;
        private int _confirmationToken;

        public event Action<string, int>? AutoRenewRequested;

        public TimerHudWindow(SoundService soundService, SettingsService settingsService)
        {
            InitializeComponent();
            _soundService = soundService;
            _settingsService = settingsService;
            _isLocked = _settingsService.Current.HudLocked;

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _timer.Tick += Timer_Tick;

            ApplySavedOrDefaultPosition();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyWindowStyles();
        }

        public void ApplySavedOrDefaultPosition()
        {
            if (_settingsService.Current.HudLeft.HasValue && _settingsService.Current.HudTop.HasValue)
            {
                Left = _settingsService.Current.HudLeft.Value;
                Top = _settingsService.Current.HudTop.Value;
            }
            else
            {
                double screenWidth = SystemParameters.PrimaryScreenWidth;
                Left = (screenWidth - 296) / 2.0;
                Top = 14;
            }
        }

        public void ResetPosition()
        {
            _settingsService.Current.HudLeft = null;
            _settingsService.Current.HudTop = null;
            _settingsService.Save();
            ApplySavedOrDefaultPosition();
        }

        public void RefreshAutoRenewBadge()
        {
            bool showBadge = _isTimerRunning &&
                             _settingsService.Current.AutoRenewPainkiller &&
                             string.Equals(_activeCode, "PAINKILLER", StringComparison.OrdinalIgnoreCase);
            AutoRenewBadge.Visibility = showBadge ? Visibility.Visible : Visibility.Collapsed;
        }

        public void SetLocked(bool locked)
        {
            _isLocked = locked;
            _settingsService.Current.HudLocked = locked;
            _settingsService.Save();
            ApplyWindowStyles();

            if (!locked && !_isTimerRunning)
            {
                CheatNameText.Text = "DRAG HUD";
                CountdownText.Text = "MOVE";
                AutoRenewBadge.Visibility = Visibility.Collapsed;
                ProgressFill.Width = ProgressTrackWidth;
                SetAccentState(isWarning: false, isUrgent: false);
                FadeIn();
            }
            else if (locked && !_isTimerRunning)
            {
                FadeOut();
            }
        }

        public void StartOrResetTimer(string label, int durationSeconds)
        {
            if (durationSeconds <= 0) return;

            _activeCode = label.ToUpperInvariant();
            _activeDurationSeconds = durationSeconds;
            _remainingSeconds = durationSeconds;
            _isTimerRunning = true;
            _renewPending = false;
            _endsAtUtc = DateTime.UtcNow.AddSeconds(durationSeconds);

            CheatNameText.Text = _activeCode;
            RefreshAutoRenewBadge();
            UpdateCountdownVisuals(durationSeconds);
            StartPulse();

            _timer.Stop();
            _timer.Start();

            FadeIn();
        }

        /// <summary>Brief "SENT" confirmation for cheats that have no countdown.</summary>
        public void ShowConfirmation(string code)
        {
            if (_isTimerRunning) return;

            int token = ++_confirmationToken;

            CheatNameText.Text = (code ?? string.Empty).ToUpperInvariant();
            CountdownText.Text = "SENT";
            ToolTip = null;
            AutoRenewBadge.Visibility = Visibility.Collapsed;
            ProgressFill.Width = 0;
            StopPulse();
            SetAccentState(isWarning: false, isUrgent: false);
            FadeIn();

            _ = HideConfirmationAsync(token);
        }

        /// <summary>Brief failure feedback when typing could not be completed.</summary>
        public void ShowFailure(string message)
        {
            if (_isTimerRunning) return;

            int token = ++_confirmationToken;

            CheatNameText.Text = "FAILED";
            CountdownText.Text = ShortFailureReason(message);
            ToolTip = message;
            AutoRenewBadge.Visibility = Visibility.Collapsed;
            ProgressFill.Width = 0;
            StopPulse();
            SetAccentState(isWarning: true, isUrgent: true);
            FadeIn();

            _ = HideConfirmationAsync(token);
        }

        private static string ShortFailureReason(string message)
        {
            string text = (message ?? string.Empty).ToLowerInvariant();
            if (text.Contains("loading")) return "LOADING";
            if (text.Contains("not running")) return "CLOSED";
            if (text.Contains("foreground")) return "NO FOCUS";
            if (text.Contains("layout")) return "LAYOUT";
            if (text.Contains("console")) return "CONSOLE";
            if (text.Contains("blocked") || text.Contains("administrator")) return "BLOCKED";
            if (text.Contains("empty")) return "NO CODE";
            if (text.Contains("input failed")) return "ERROR";
            return "NOT SENT";
        }

        private async System.Threading.Tasks.Task HideConfirmationAsync(int token)
        {
            await System.Threading.Tasks.Task.Delay(1800);

            if (token == _confirmationToken && !_isTimerRunning)
            {
                FadeOut();
            }
        }

        public void StopTimer()
        {
            _timer.Stop();
            _isTimerRunning = false;
            _renewPending = false;
            AutoRenewBadge.Visibility = Visibility.Collapsed;
            StopPulse();
            FadeOut();
        }

        private void Timer_Tick(object? sender, EventArgs e)
        {
            double remaining = (_endsAtUtc - DateTime.UtcNow).TotalSeconds;

            if (remaining > 0.05)
            {
                _remainingSeconds = (int)Math.Ceiling(remaining);
                UpdateCountdownVisuals(remaining);
                return;
            }

            bool shouldAutoRenew = _settingsService.Current.AutoRenewPainkiller &&
                                   string.Equals(_activeCode, "PAINKILLER", StringComparison.OrdinalIgnoreCase) &&
                                   InputService.IsGtaRunning();

            if (!shouldAutoRenew)
            {
                _timer.Stop();
                _isTimerRunning = false;
                _renewPending = false;
                AutoRenewBadge.Visibility = Visibility.Collapsed;
                StopPulse();
                _soundService.PlayExpirationTick();
                FadeOut();
                return;
            }

            // Grace window: the game applies the code a moment after we type it and keeps the
            // effect a little longer than our clock, so re-sending the moment our countdown
            // hits zero would cancel the cheat. Wait out the grace, then renew.
            if (!_renewPending)
            {
                _renewPending = true;
                int grace = SettingsService.Clamp(_settingsService.Current.RenewGraceSeconds, 1, 30);
                _renewAtUtc = DateTime.UtcNow.AddSeconds(grace);
                _remainingSeconds = 0;
                _soundService.PlayActivationTick();
            }

            double graceLeft = (_renewAtUtc - DateTime.UtcNow).TotalSeconds;
            ShowRenewState(graceLeft);

            if (graceLeft <= 0)
            {
                _renewPending = false;
                _timer.Stop();
                AutoRenewRequested?.Invoke(_activeCode, _activeDurationSeconds);
            }
        }

        private double ProgressTrackWidth =>
            ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 246;

        private void ShowRenewState(double graceLeftSeconds)
        {
            int secs = (int)Math.Ceiling(Math.Max(0, graceLeftSeconds));
            CountdownText.Text = "RENEW " + secs;
            SetAccentState(isWarning: true, isUrgent: false);

            ProgressFill.Width = ProgressTrackWidth *
                Clamp01(graceLeftSeconds / Math.Max(1, _settingsService.Current.RenewGraceSeconds));
        }

        private void UpdateCountdownVisuals(double remainingSeconds)
        {
            int whole = (int)Math.Ceiling(Math.Max(0, remainingSeconds));
            int mins = whole / 60;
            int secs = whole % 60;
            CountdownText.Text = $"{mins:D2}:{secs:D2}";

            double ratio = _activeDurationSeconds > 0
                ? Clamp01(remainingSeconds / _activeDurationSeconds)
                : 0.0;
            ProgressFill.Width = ProgressTrackWidth * ratio;

            bool isUrgent = whole <= 5;
            bool isWarning = whole <= 15 && !isUrgent;
            SetAccentState(isWarning, isUrgent);
        }

        private static double Clamp01(double value)
        {
            if (value < 0) return 0;
            if (value > 1) return 1;
            return value;
        }

        private void SetAccentState(bool isWarning, bool isUrgent)
        {
            SolidColorBrush fg = isUrgent ? UrgentRed : isWarning ? WarningAmber : AccentGreen;
            SolidColorBrush bd = isUrgent ? BorderRed : isWarning ? BorderAmber : BorderGreen;
            SolidColorBrush ring = isUrgent ? OrbRingRed : isWarning ? OrbRingAmber : OrbRingGreen;
            SolidColorBrush soft = isUrgent ? SoftRedText : isWarning ? SoftAmberText : SoftGreenText;

            StatusDot.Fill = fg;
            StatusHalo.Fill = fg;
            CountdownText.Foreground = fg;
            ProgressFill.Background = fg;
            PillBorder.BorderBrush = bd;
            OrbRing.BorderBrush = ring;
            OrbText.Foreground = soft;
            OrbGlow.Fill = fg;
            StateGlow.Background = fg;
        }

        private void StartPulse()
        {
            var pulse = new DoubleAnimation
            {
                From = 1.0,
                To = 0.3,
                Duration = TimeSpan.FromMilliseconds(650),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            StatusDot.BeginAnimation(OpacityProperty, pulse);

            var halo = new DoubleAnimation
            {
                From = 0.24,
                To = 0.08,
                Duration = TimeSpan.FromMilliseconds(900),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            StatusHalo.BeginAnimation(OpacityProperty, halo);
        }

        private void StopPulse()
        {
            StatusDot.BeginAnimation(OpacityProperty, null);
            StatusHalo.BeginAnimation(OpacityProperty, null);
            StatusDot.Opacity = 1;
            StatusHalo.Opacity = 0.16;
        }

        private void FadeIn()
        {
            if (!IsVisible)
            {
                Opacity = 0;
                Show();
            }

            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(170);

            Opacity = 1;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease });
            IslandScale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.9, 1.0, duration) { EasingFunction = ease });
            IslandScale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.9, 1.0, duration) { EasingFunction = ease });
        }

        private void FadeOut()
        {
            var anim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };
            anim.Completed += (_, _) =>
            {
                // Hide as soon as the pill has finished fading: an invisible but still
                // visible-to-Windows window would keep swallowing clicks on the desktop.
                if (!_isTimerRunning)
                {
                    Hide();
                }
            };
            BeginAnimation(OpacityProperty, anim);
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_isLocked && e.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                    _settingsService.Current.HudLeft = Left;
                    _settingsService.Current.HudTop = Top;
                    _settingsService.Save();
                }
                catch
                {
                    // Dragging is best-effort.
                }
            }
        }

        private void ApplyWindowStyles()
        {
            if (_hwnd == IntPtr.Zero) return;

            int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
            exStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;

            if (_isLocked)
            {
                exStyle |= WS_EX_TRANSPARENT;
            }
            else
            {
                exStyle &= ~WS_EX_TRANSPARENT;
            }

            SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle);
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    }
}
