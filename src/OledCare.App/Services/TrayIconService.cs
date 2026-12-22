using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace OledCare.App.Services;

public sealed class TrayIconService : IDisposable
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly Dispatcher _dispatcher;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Drawing.Font _boldMenuFont;
    private Drawing.Icon _activeIcon;
    private Drawing.Icon _idleIcon;
    private bool _isLightTaskbar;
    private bool _isProtectionActive;
    private bool _disposed;

    public bool IsProtectionActive => _isProtectionActive;
    public bool IsLightTaskbar => _isLightTaskbar;

    public event EventHandler? OpenDashboardRequested;
    public event Action<TimeSpan?>? PauseRequested;
    public event EventHandler? ResumeRequested;
    public event EventHandler? BlackoutNowRequested;
    public event EventHandler? RestDisplayOffRequested;
    public event EventHandler? EmergencyResetRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService(bool initialProtectionActive = true)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _isProtectionActive = initialProtectionActive;
        _isLightTaskbar = ReadIsTaskbarLightTheme();
        (_activeIcon, _idleIcon) = CreateIconPair(_isLightTaskbar);

        _menu = new Forms.ContextMenuStrip
        {
            BackColor = Drawing.Color.FromArgb(14, 14, 18),
            ForeColor = Drawing.Color.FromArgb(228, 228, 231),
            ShowImageMargin = false
        };

        var openItem = new Forms.ToolStripMenuItem("Open Dashboard");
        _boldMenuFont = new Drawing.Font(openItem.Font, Drawing.FontStyle.Bold);
        openItem.Font = _boldMenuFont;
        openItem.Click += (_, _) => OpenDashboardRequested?.Invoke(this, EventArgs.Empty);

        var pause30Item = new Forms.ToolStripMenuItem("Pause 30 minutes");
        pause30Item.Click += (_, _) => PauseRequested?.Invoke(TimeSpan.FromMinutes(30));

        var pause60Item = new Forms.ToolStripMenuItem("Pause 1 hour");
        pause60Item.Click += (_, _) => PauseRequested?.Invoke(TimeSpan.FromHours(1));

        var pauseRestartItem = new Forms.ToolStripMenuItem("Pause Until Restart");
        pauseRestartItem.Click += (_, _) => PauseRequested?.Invoke(null);

        var resumeItem = new Forms.ToolStripMenuItem("Resume Protection");
        resumeItem.Click += (_, _) => ResumeRequested?.Invoke(this, EventArgs.Empty);

        var blackoutItem = new Forms.ToolStripMenuItem("Blackout OLED Now");
        blackoutItem.Click += (_, _) => BlackoutNowRequested?.Invoke(this, EventArgs.Empty);

        var restOffItem = new Forms.ToolStripMenuItem("Rest Display Off");
        restOffItem.Click += (_, _) => RestDisplayOffRequested?.Invoke(this, EventArgs.Empty);

        var emergencyItem = new Forms.ToolStripMenuItem("Emergency Reset (Ctrl+Alt+Shift+O)");
        emergencyItem.Click += (_, _) => EmergencyResetRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new Forms.ToolStripMenuItem("Exit OledCare");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu.Items.Add(openItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(pause30Item);
        _menu.Items.Add(pause60Item);
        _menu.Items.Add(pauseRestartItem);
        _menu.Items.Add(resumeItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(blackoutItem);
        _menu.Items.Add(restOffItem);
        _menu.Items.Add(emergencyItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _isProtectionActive ? _activeIcon : _idleIcon,
            Text = "OledCare — Preventive OLED Protection",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenDashboardRequested?.Invoke(this, EventArgs.Empty);

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void ApplyTheme(AppThemePalette palette)
    {
        if (_disposed)
        {
            return;
        }

        // Keep tray icon strictly on the logo kit's Windows taskbar palette; sync context menu chrome with app theme.
        _menu.BackColor = ToDrawingColor(palette.PopupBg);
        _menu.ForeColor = ToDrawingColor(palette.TextPrimary);
    }

    public void SetProtectionActive(bool isActive)
    {
        if (_disposed || _isProtectionActive == isActive)
        {
            return;
        }

        _isProtectionActive = isActive;
        _notifyIcon.Icon = _isProtectionActive ? _activeIcon : _idleIcon;
    }

    public void UpdateTooltip(string text)
    {
        if (_disposed)
        {
            return;
        }

        // NotifyIcon.Text has a hard 63-char limit on older shells; keep under 63 safely.
        _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    public void ShowBalloon(string title, string message, int timeoutMs = 5000)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _notifyIcon.ShowBalloonTip(timeoutMs, title, message, Forms.ToolTipIcon.Info);
        }
        catch
        {
            // Ignore balloon failures in restricted environments.
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed || e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            bool isLight = ReadIsTaskbarLightTheme();
            if (isLight == _isLightTaskbar)
            {
                return;
            }

            var (newActive, newIdle) = CreateIconPair(isLight);
            var oldActive = _activeIcon;
            var oldIdle = _idleIcon;

            _isLightTaskbar = isLight;
            _activeIcon = newActive;
            _idleIcon = newIdle;
            _notifyIcon.Icon = _isProtectionActive ? _activeIcon : _idleIcon;

            oldActive.Dispose();
            oldIdle.Dispose();
        });
    }

    internal static bool ReadIsTaskbarLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, writable: false);
            return key?.GetValue("SystemUsesLightTheme") is int value ? value != 0 : true;
        }
        catch
        {
            return false;
        }
    }

    private static (Drawing.Icon Active, Drawing.Icon Idle) CreateIconPair(bool isLightTaskbar)
    {
        var surface = isLightTaskbar ? OledCareIconSurface.LightMode : OledCareIconSurface.DarkTaskbar;
        int preferredSize = Forms.SystemInformation.SmallIconSize.Width;
        return (
            OledCareIconRenderer.CreateTrayIcon(surface, isActive: true, preferredSize),
            OledCareIconRenderer.CreateTrayIcon(surface, isActive: false, preferredSize));
    }

    private static Drawing.Color ToDrawingColor(System.Windows.Media.Color c) =>
        Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _boldMenuFont.Dispose();
        _activeIcon.Dispose();
        _idleIcon.Dispose();
    }
}
