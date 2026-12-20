using OledCare.App.Interop;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace OledCare.App.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;
    private Drawing.Icon _trayIcon;
    private readonly Drawing.Font _boldMenuFont;
    private bool _disposed;

    public event EventHandler? OpenDashboardRequested;
    public event Action<TimeSpan?>? PauseRequested;
    public event EventHandler? ResumeRequested;
    public event EventHandler? BlackoutNowRequested;
    public event EventHandler? RestDisplayOffRequested;
    public event EventHandler? EmergencyResetRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _trayIcon = CreateOledIcon();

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
            Icon = _trayIcon,
            Text = "OledCare — Preventive OLED Protection",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenDashboardRequested?.Invoke(this, EventArgs.Empty);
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

    public void ApplyTheme(AppThemePalette palette)
    {
        if (_disposed)
        {
            return;
        }

        Drawing.Icon newIcon = CreateOledIcon(palette);
        Drawing.Icon oldIcon = _trayIcon;
        _trayIcon = newIcon;
        _notifyIcon.Icon = newIcon;
        oldIcon.Dispose();

        _menu.BackColor = ToDrawingColor(palette.PopupBg);
        _menu.ForeColor = ToDrawingColor(palette.TextPrimary);
    }

    private static Drawing.Icon CreateOledIcon(AppThemePalette? palette = null)
    {
        Drawing.Color bg = palette is null
            ? Drawing.Color.FromArgb(255, 6, 6, 8)
            : palette.IsDark
                ? ToDrawingColor(palette.Sidebar)
                : Drawing.Color.FromArgb(255, 20, 24, 31);
        Drawing.Color accent = palette is null
            ? Drawing.Color.FromArgb(255, 16, 185, 129)
            : ToDrawingColor(palette.Accent);

        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);

            using var bgBrush = new Drawing.SolidBrush(bg);
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var ringPen = new Drawing.Pen(accent, 3.0f);
            g.DrawEllipse(ringPen, 5, 5, 22, 22);

            using var coreBrush = new Drawing.SolidBrush(accent);
            g.FillEllipse(coreBrush, 13, 13, 6, 6);
        }

        nint hIcon = bmp.GetHicon();
        Drawing.Icon icon = (Drawing.Icon)Drawing.Icon.FromHandle(hIcon).Clone();
        NativeMethods.DestroyIcon(hIcon);
        return icon;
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
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _boldMenuFont.Dispose();
        _trayIcon.Dispose();
    }
}
