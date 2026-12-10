using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KatanaPowerToggle
{
    public class AutoToggleSwitch : Control
    {
        private bool _checked;

        public event EventHandler Toggled;

        public AutoToggleSwitch()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.SupportsTransparentBackColor,
                true);
            Size = new Size(102, 28);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold);
        }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                }
            }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            _checked = !_checked;
            Invalidate();
            if (Toggled != null)
            {
                Toggled(this, EventArgs.Empty);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color trackColor = _checked
                ? Color.FromArgb(24, 92, 56)
                : Color.FromArgb(46, 51, 64);
            Color borderColor = _checked
                ? Color.FromArgb(34, 197, 94)
                : Color.FromArgb(75, 85, 99);
            Color thumbColor = _checked
                ? Color.FromArgb(34, 197, 94)
                : Color.FromArgb(156, 163, 175);

            Rectangle rect = new Rectangle(1, 1, Width - 3, Height - 3);
            using (GraphicsPath path = CreatePillPath(rect))
            using (SolidBrush trackBrush = new SolidBrush(trackColor))
            using (Pen borderPen = new Pen(borderColor, 1.5f))
            {
                g.FillPath(trackBrush, path);
                g.DrawPath(borderPen, path);
            }

            int thumbDiam = Height - 10;
            int thumbY = 5;
            int thumbX = _checked ? (Width - thumbDiam - 6) : 6;
            using (SolidBrush thumbBrush = new SolidBrush(thumbColor))
            {
                g.FillEllipse(thumbBrush, thumbX, thumbY, thumbDiam, thumbDiam);
            }

            string label = _checked ? "AÇIK" : "KAPALI";
            Rectangle textRect = _checked
                ? new Rectangle(8, 0, Width - thumbDiam - 14, Height)
                : new Rectangle(thumbDiam + 8, 0, Width - thumbDiam - 14, Height);
            TextRenderer.DrawText(
                g,
                label,
                Font,
                textRect,
                _checked ? Color.FromArgb(220, 252, 231) : Color.FromArgb(209, 213, 219),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        private static GraphicsPath CreatePillPath(Rectangle rect)
        {
            GraphicsPath path = new GraphicsPath();
            int d = rect.Height;
            path.AddArc(rect.X, rect.Y, d, d, 90, 180);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 180);
            path.CloseFigure();
            return path;
        }
    }

    public class MainForm : Form
    {
        private readonly string _configPath;
        private readonly string _sessionPath;
        private readonly string _logPath;
        private AppConfig _config;
        private AutoSwitchCoordinator _autoCoordinator;
        private bool _isBusy;
        private bool _lastPowerOnlineKnown;

        private PictureBox _picLogo;
        private Label _lblTitle;
        private Label _lblSubtitle;
        private Label _lblPowerBadge;

        private Panel _autoCard;
        private Label _lblAutoTitle;
        private Label _lblAutoDesc;
        private AutoToggleSwitch _autoToggle;

        private Button _btnBatteryMode;
        private Button _btnAcMode;

        private Label _valBattery;
        private Label _valVoltage;
        private Label _valWatts;
        private Label _valCapacity;

        private Label _valHz;
        private Label _valGpu;
        private Label _hdrHealthOrTime;
        private Label _valHealthOrTime;
        private Label _valQueuedApps;

        private Label _lblStatus;
        private LinkLabel _lnkLog;
        private LinkLabel _lnkConfig;

        private System.Windows.Forms.Timer _telemetryTimer;
        private System.Windows.Forms.Timer _autoDebounceTimer;

        private NotifyIcon _notifyIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _trayAutoMenuItem;

        private static readonly Color BgDark = Color.FromArgb(18, 20, 26);
        private static readonly Color CardDark = Color.FromArgb(27, 30, 38);
        private static readonly Color BorderSubtle = Color.FromArgb(46, 51, 64);
        private static readonly Color TextPrimary = Color.FromArgb(240, 243, 248);
        private static readonly Color TextMuted = Color.FromArgb(154, 163, 178);
        private static readonly Color AccentBattery = Color.FromArgb(245, 158, 11);
        private static readonly Color AccentBatteryBg = Color.FromArgb(52, 38, 18);
        private static readonly Color AccentAc = Color.FromArgb(34, 197, 94);
        private static readonly Color AccentAcBg = Color.FromArgb(20, 48, 36);
        private static readonly Color AccentWarnRed = Color.FromArgb(248, 113, 113);

        public MainForm()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _configPath = ConfigManager.GetConfigPath(baseDir);
            _sessionPath = SessionStore.GetSessionPath(baseDir);
            _logPath = SessionStore.GetLogPath(baseDir);
            _config = ConfigManager.LoadOrCreate(_configPath);

            _lastPowerOnlineKnown = IsPowerOnlineNow();
            _autoCoordinator = new AutoSwitchCoordinator(_lastPowerOnlineKnown, _config.AutoSwitchEnabled);

            InitializeUi();
            InitializeTray();
            RefreshTelemetryAsync();

            _telemetryTimer = new System.Windows.Forms.Timer();
            _telemetryTimer.Interval = 3000;
            _telemetryTimer.Tick += delegate(object sender, EventArgs e)
            {
                if (!_isBusy)
                {
                    RefreshTelemetryAsync();
                }
            };
            _telemetryTimer.Start();

            _autoDebounceTimer = new System.Windows.Forms.Timer();
            _autoDebounceTimer.Interval = Math.Max(1, _config.AutoSwitchDebounceSeconds) * 1000;
            _autoDebounceTimer.Tick += OnAutoDebounceTick;

            SystemEvents.PowerModeChanged += OnPowerModeChangedHandler;
        }

        private void InitializeUi()
        {
            Text = "Katana Power Toggle";
            ClientSize = new Size(480, 444);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgDark;
            ForeColor = TextPrimary;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            Icon = LoadAppIcon();

            _picLogo = new PictureBox();
            _picLogo.Location = new Point(20, 13);
            _picLogo.Size = new Size(38, 38);
            _picLogo.SizeMode = PictureBoxSizeMode.Zoom;
            _picLogo.BackColor = Color.Transparent;
            Image logoImg = LoadEmbeddedLogo();
            if (logoImg != null)
            {
                _picLogo.Image = logoImg;
            }
            Controls.Add(_picLogo);

            _lblTitle = new Label();
            _lblTitle.Text = "Katana Power Toggle";
            _lblTitle.Font = new Font("Segoe UI Semibold", 13f, FontStyle.Bold);
            _lblTitle.ForeColor = TextPrimary;
            _lblTitle.Location = new Point(66, 12);
            _lblTitle.AutoSize = true;
            Controls.Add(_lblTitle);

            string gpuLabel = GpuManager.GetGpuShortName(_config.GpuInstanceId);

            _lblSubtitle = new Label();
            _lblSubtitle.Text = "NVIDIA Optimus  •  Parlaklığa Dokunulmaz";
            _lblSubtitle.Font = new Font("Segoe UI", 8f, FontStyle.Regular);
            _lblSubtitle.ForeColor = TextMuted;
            _lblSubtitle.Location = new Point(67, 36);
            _lblSubtitle.AutoSize = true;
            Controls.Add(_lblSubtitle);

            _lblPowerBadge = new Label();
            _lblPowerBadge.Text = "Okunuyor...";
            _lblPowerBadge.Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold);
            _lblPowerBadge.ForeColor = TextMuted;
            _lblPowerBadge.BackColor = CardDark;
            _lblPowerBadge.TextAlign = ContentAlignment.MiddleCenter;
            _lblPowerBadge.Size = new Size(118, 26);
            _lblPowerBadge.Location = new Point(342, 18);
            Controls.Add(_lblPowerBadge);

            _autoCard = new Panel();
            _autoCard.Location = new Point(20, 64);
            _autoCard.Size = new Size(440, 48);
            _autoCard.BackColor = CardDark;
            _autoCard.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(BorderSubtle, 1f))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, _autoCard.Width - 1, _autoCard.Height - 1);
                }
            };
            Controls.Add(_autoCard);

            _lblAutoTitle = new Label();
            _lblAutoTitle.Text = "Otomatik Mod";
            _lblAutoTitle.Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold);
            _lblAutoTitle.ForeColor = TextPrimary;
            _lblAutoTitle.Location = new Point(12, 6);
            _lblAutoTitle.AutoSize = true;
            _autoCard.Controls.Add(_lblAutoTitle);

            _lblAutoDesc = new Label();
            _lblAutoDesc.Text = "Priz takılıp çıkarıldığında modu otomatik değiştirir";
            _lblAutoDesc.Font = new Font("Segoe UI", 8f, FontStyle.Regular);
            _lblAutoDesc.ForeColor = TextMuted;
            _lblAutoDesc.Location = new Point(12, 25);
            _lblAutoDesc.AutoSize = true;
            _autoCard.Controls.Add(_lblAutoDesc);

            _autoToggle = new AutoToggleSwitch();
            _autoToggle.Location = new Point(324, 10);
            _autoToggle.Checked = _config.AutoSwitchEnabled;
            _autoToggle.Toggled += delegate(object sender, EventArgs e)
            {
                SetAutoModeEnabled(_autoToggle.Checked);
            };
            _autoCard.Controls.Add(_autoToggle);

            _btnBatteryMode = CreateModeButton(
                string.Format("ŞARJ ALETİ YOK\n\n{0} Hz  •  {1} Kapalı\nUygulamaları Kaydet & Kapat", _config.BatteryRefreshRate, gpuLabel),
                new Point(20, 124),
                new Size(212, 122),
                AccentBatteryBg,
                AccentBattery);
            _btnBatteryMode.Click += delegate(object sender, EventArgs e)
            {
                RunBatteryMode(false);
            };
            Controls.Add(_btnBatteryMode);

            _btnAcMode = CreateModeButton(
                string.Format("ŞARJ ALETİ VAR\n\n{0} Hz  •  {1} Açık\nKapananları Geri Başlat", _config.AcRefreshRate, gpuLabel),
                new Point(248, 124),
                new Size(212, 122),
                AccentAcBg,
                AccentAc);
            _btnAcMode.Click += delegate(object sender, EventArgs e)
            {
                RunAcMode(false);
            };
            Controls.Add(_btnAcMode);

            Panel metricsPanel = new Panel();
            metricsPanel.Location = new Point(20, 258);
            metricsPanel.Size = new Size(440, 126);
            metricsPanel.BackColor = CardDark;
            metricsPanel.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(BorderSubtle, 1f))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, metricsPanel.Width - 1, metricsPanel.Height - 1);
                    e.Graphics.DrawLine(pen, 14, 63, metricsPanel.Width - 14, 63);
                }
            };
            Controls.Add(metricsPanel);

            Label hdrTemp;
            // Row 1: PİL | VOLTAJ | GÜÇ | KAPASİTE
            _valBattery = AddMetricCell(metricsPanel, "PİL", "-- %", 8, 8, 92, out hdrTemp);
            _valVoltage = AddMetricCell(metricsPanel, "VOLTAJ", "-- V", 104, 8, 98, out hdrTemp);
            _valWatts = AddMetricCell(metricsPanel, "GÜÇ", "-- W", 206, 8, 102, out hdrTemp);
            _valCapacity = AddMetricCell(metricsPanel, "KAPASİTE", "-- Wh", 312, 8, 118, out hdrTemp);

            // Row 2: EKRAN | GPU | SÜRE/SAĞLIK | KAYITLI APP
            _valHz = AddMetricCell(metricsPanel, "EKRAN", "-- Hz", 8, 70, 92, out hdrTemp);
            _valGpu = AddMetricCell(metricsPanel, gpuLabel, "...", 104, 70, 110, out hdrTemp);
            _valHealthOrTime = AddMetricCell(metricsPanel, "SAĞLIK", "--", 218, 70, 102, out _hdrHealthOrTime);
            _valQueuedApps = AddMetricCell(metricsPanel, "KAYITLI APP", "0 beklemede", 322, 70, 110, out hdrTemp);

            _lblStatus = new Label();
            _lblStatus.Text = BuildInitialStatusText();
            _lblStatus.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            _lblStatus.ForeColor = TextMuted;
            _lblStatus.Location = new Point(20, 396);
            _lblStatus.Size = new Size(332, 38);
            Controls.Add(_lblStatus);

            _lnkLog = new LinkLabel();
            _lnkLog.Text = "log";
            _lnkLog.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            _lnkLog.LinkColor = Color.FromArgb(96, 165, 250);
            _lnkLog.ActiveLinkColor = Color.White;
            _lnkLog.Location = new Point(360, 398);
            _lnkLog.AutoSize = true;
            _lnkLog.LinkClicked += delegate(object sender, LinkLabelLinkClickedEventArgs e)
            {
                OpenLogOrSessionInNotepad();
            };
            Controls.Add(_lnkLog);

            _lnkConfig = new LinkLabel();
            _lnkConfig.Text = "config.json";
            _lnkConfig.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            _lnkConfig.LinkColor = Color.FromArgb(96, 165, 250);
            _lnkConfig.ActiveLinkColor = Color.White;
            _lnkConfig.Location = new Point(392, 398);
            _lnkConfig.AutoSize = true;
            _lnkConfig.LinkClicked += delegate(object sender, LinkLabelLinkClickedEventArgs e)
            {
                try
                {
                    _config = ConfigManager.LoadOrCreate(_configPath);
                    Process.Start("notepad.exe", string.Format("\"{0}\"", _configPath));
                }
                catch (Exception ex)
                {
                    _lblStatus.Text = "Config açılamadı: " + ex.Message;
                }
            };
            Controls.Add(_lnkConfig);
        }

        private void OpenLogOrSessionInNotepad()
        {
            try
            {
                string target = File.Exists(_logPath) ? _logPath : _sessionPath;
                if (!File.Exists(target))
                {
                    SessionStore.AppendLog(_logPath, "Kayıt defteri oluşturuldu.");
                    target = _logPath;
                }
                Process.Start("notepad.exe", string.Format("\"{0}\"", target));
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Log açılamadı: " + ex.Message;
            }
        }

        private void InitializeTray()
        {
            _trayMenu = new ContextMenuStrip();

            ToolStripMenuItem openItem = new ToolStripMenuItem("Pencereyi Aç");
            openItem.Click += delegate(object sender, EventArgs e)
            {
                RestoreFromTray();
            };
            _trayMenu.Items.Add(openItem);

            _trayAutoMenuItem = new ToolStripMenuItem("Otomatik Mod");
            _trayAutoMenuItem.CheckOnClick = true;
            _trayAutoMenuItem.Checked = _config.AutoSwitchEnabled;
            _trayAutoMenuItem.Click += delegate(object sender, EventArgs e)
            {
                SetAutoModeEnabled(_trayAutoMenuItem.Checked);
            };
            _trayMenu.Items.Add(_trayAutoMenuItem);

            _trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem batItem = new ToolStripMenuItem(string.Format("Şarj Aleti Yok ({0} Hz)", _config.BatteryRefreshRate));
            batItem.Click += delegate(object sender, EventArgs e)
            {
                RunBatteryMode(false);
            };
            _trayMenu.Items.Add(batItem);

            ToolStripMenuItem acItem = new ToolStripMenuItem(string.Format("Şarj Aleti Var ({0} Hz)", _config.AcRefreshRate));
            acItem.Click += delegate(object sender, EventArgs e)
            {
                RunAcMode(false);
            };
            _trayMenu.Items.Add(acItem);

            _trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Çıkış");
            exitItem.Click += delegate(object sender, EventArgs e)
            {
                Close();
            };
            _trayMenu.Items.Add(exitItem);

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = Icon;
            _notifyIcon.Text = "Katana Power Toggle";
            _notifyIcon.ContextMenuStrip = _trayMenu;
            _notifyIcon.Visible = true;
            _notifyIcon.DoubleClick += delegate(object sender, EventArgs e)
            {
                RestoreFromTray();
            };
        }

        private void RestoreFromTray()
        {
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }
            Show();
            Activate();
        }

        private string BuildInitialStatusText()
        {
            string autoPart = _config.AutoSwitchEnabled ? "Otomatik Mod AÇIK" : "Otomatik Mod KAPALI";
            if (GpuManager.IsAdministrator())
            {
                return string.Format("Hazır (Yönetici aktif • {0}).", autoPart);
            }
            return string.Format("Uyarı: Yönetici yetkisi yok ({0}).", autoPart);
        }

        private void SetAutoModeEnabled(bool enabled)
        {
            _config.AutoSwitchEnabled = enabled;
            try
            {
                ConfigManager.Save(_configPath, _config);
            }
            catch
            {
            }

            if (_autoDebounceTimer != null)
            {
                _autoDebounceTimer.Stop();
            }

            bool currentOnline = IsPowerOnlineNow();
            _lastPowerOnlineKnown = currentOnline;
            _autoCoordinator.SetEnabled(enabled, currentOnline);

            _autoToggle.Checked = enabled;
            if (_trayAutoMenuItem != null)
            {
                _trayAutoMenuItem.Checked = enabled;
            }

            _lblStatus.Text = enabled
                ? "Otomatik Mod açıldı: bir sonraki priz değişiminde otomatik geçecek."
                : "Otomatik Mod kapatıldı: sadece butonlarla manuel geçiş yapılır.";
        }

        private void OnPowerModeChangedHandler(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.StatusChange) return;
            try
            {
                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        HandlePowerLineObserved(IsPowerOnlineNow());
                    });
                }
            }
            catch
            {
            }
        }

        private void HandlePowerLineObserved(bool currentOnline)
        {
            _lastPowerOnlineKnown = currentOnline;
            bool targetOnline;
            if (_autoCoordinator.OnPowerLineObserved(currentOnline, out targetOnline))
            {
                _autoDebounceTimer.Stop();
                _autoDebounceTimer.Interval = Math.Max(1, _config.AutoSwitchDebounceSeconds) * 1000;
                _autoDebounceTimer.Start();

                if (!_isBusy)
                {
                    _lblStatus.Text = string.Format(
                        "Otomatik mod: {0} algılandı ({1} sn içinde uygulanacak)...",
                        targetOnline ? "şarj aleti" : "pil",
                        Math.Max(1, _config.AutoSwitchDebounceSeconds));
                }
            }
        }

        private void OnAutoDebounceTick(object sender, EventArgs e)
        {
            _autoDebounceTimer.Stop();
            if (_isBusy)
            {
                _autoDebounceTimer.Interval = 1000;
                _autoDebounceTimer.Start();
                return;
            }

            bool actualOnline = IsPowerOnlineNow();
            AutoAction action = _autoCoordinator.ResolveAfterDebounce(actualOnline);
            if (action == AutoAction.SwitchToBattery)
            {
                RunBatteryMode(true);
            }
            else if (action == AutoAction.SwitchToAc)
            {
                RunAcMode(true);
            }
        }

        private static bool IsPowerOnlineNow()
        {
            try
            {
                return SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
            }
            catch
            {
                return false;
            }
        }

        private Button CreateModeButton(string text, Point location, Size size, Color fillColor, Color borderColor)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Location = location;
            btn.Size = size;
            btn.FlatStyle = FlatStyle.Flat;
            btn.BackColor = fillColor;
            btn.ForeColor = TextPrimary;
            btn.Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold);
            btn.Cursor = Cursors.Hand;
            btn.FlatAppearance.BorderColor = borderColor;
            btn.FlatAppearance.BorderSize = 2;
            btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(
                Math.Min(255, fillColor.R + 18),
                Math.Min(255, fillColor.G + 18),
                Math.Min(255, fillColor.B + 18));
            return btn;
        }

        private Label AddMetricCell(Panel parent, string title, string initialValue, int x, int y, int width, out Label headerLabel)
        {
            headerLabel = new Label();
            headerLabel.Text = title;
            headerLabel.Font = new Font("Segoe UI", 7.2f, FontStyle.Bold);
            headerLabel.ForeColor = TextMuted;
            headerLabel.Location = new Point(x, y);
            headerLabel.Size = new Size(width, 15);
            headerLabel.TextAlign = ContentAlignment.MiddleCenter;
            parent.Controls.Add(headerLabel);

            Label lblVal = new Label();
            lblVal.Text = initialValue;
            lblVal.Font = new Font("Segoe UI Semibold", 9.8f, FontStyle.Bold);
            lblVal.ForeColor = TextPrimary;
            lblVal.Location = new Point(x, y + 18);
            lblVal.Size = new Size(width, 24);
            lblVal.TextAlign = ContentAlignment.MiddleCenter;
            parent.Controls.Add(lblVal);

            return lblVal;
        }

        private void SetBusy(bool busy, string statusText)
        {
            _isBusy = busy;
            _btnBatteryMode.Enabled = !busy;
            _btnAcMode.Enabled = !busy;
            _autoToggle.Enabled = !busy;
            if (!string.IsNullOrEmpty(statusText))
            {
                _lblStatus.Text = statusText;
            }
        }

        private void RunBatteryMode(bool triggeredAutomatically)
        {
            if (_isBusy) return;
            if (_autoDebounceTimer != null) _autoDebounceTimer.Stop();
            _autoCoordinator.OnManualOverride(IsPowerOnlineNow());

            _config = ConfigManager.LoadOrCreate(_configPath);
            string gpuLabel = GpuManager.GetGpuShortName(_config.GpuInstanceId);
            SetBusy(true, triggeredAutomatically
                ? string.Format("Otomatik Pil Modu: {0} Hz, uygulamalar kaydedilip kapatılıyor, {1} kapatılıyor...", _config.BatteryRefreshRate, gpuLabel)
                : string.Format("Pil modu uygulanıyor: {0} Hz, uygulamalar kaydedilip kapatılıyor, {1} kapatılıyor...", _config.BatteryRefreshRate, gpuLabel));

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                List<string> notes = new List<string>();
                if (triggeredAutomatically) notes.Add("[Otomatik]");
                try
                {
                    string hzMsg;
                    DisplayManager.SetRefreshRate(_config.BatteryRefreshRate, out hzMsg);
                    notes.Add(hzMsg);

                    CleanupResult clean = ProcessManager.CleanBackgroundApps(_config, _sessionPath, _logPath);
                    notes.Add(string.Format("{0} süreç kapatıldı ({1} app kaydedildi)",
                        clean.ClosedCount, clean.LoggedForRelaunchCount));

                    GpuManager.SetServicesRunning(_config.ServicesToPauseOnBattery, false);

                    string gpuMsg;
                    GpuManager.SetGpuEnabled(_config.GpuInstanceId, false, out gpuMsg);
                    notes.Add(gpuMsg);
                }
                catch (Exception ex)
                {
                    notes.Add("Hata: " + ex.Message);
                }

                string summary = string.Join("  •  ", notes.ToArray());
                TelemetrySnapshot snap = PowerTelemetry.Read(_config.GpuInstanceId, _sessionPath);

                BeginInvoke((MethodInvoker)delegate
                {
                    ApplyTelemetryToUi(snap);
                    SetBusy(false, summary);
                });
            });
        }

        private void RunAcMode(bool triggeredAutomatically)
        {
            if (_isBusy) return;
            if (_autoDebounceTimer != null) _autoDebounceTimer.Stop();
            _autoCoordinator.OnManualOverride(IsPowerOnlineNow());

            _config = ConfigManager.LoadOrCreate(_configPath);
            string gpuLabel = GpuManager.GetGpuShortName(_config.GpuInstanceId);
            SetBusy(true, triggeredAutomatically
                ? string.Format("Otomatik Şarj Modu: {0} Hz, {1} açılıyor, kapanan uygulamalar geri başlatılıyor...", _config.AcRefreshRate, gpuLabel)
                : string.Format("Şarj modu uygulanıyor: {0} Hz, {1} açılıyor, kapanan uygulamalar geri başlatılıyor...", _config.AcRefreshRate, gpuLabel));

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                List<string> notes = new List<string>();
                if (triggeredAutomatically) notes.Add("[Otomatik]");
                try
                {
                    string gpuMsg;
                    GpuManager.SetGpuEnabled(_config.GpuInstanceId, true, out gpuMsg);
                    notes.Add(gpuMsg);

                    GpuManager.SetServicesRunning(_config.ServicesToPauseOnBattery, true);

                    string hzMsg;
                    DisplayManager.SetRefreshRate(_config.AcRefreshRate, out hzMsg);
                    notes.Add(hzMsg);

                    RelaunchResult relaunch = ProcessManager.RelaunchFromSessionAndConfig(_config, _sessionPath, _logPath);
                    if (relaunch.LaunchedNames.Count > 0)
                    {
                        string preview = string.Join(", ", relaunch.LaunchedNames.ToArray());
                        if (preview.Length > 42) preview = preview.Substring(0, 39) + "...";
                        notes.Add(string.Format("{0} app geri açıldı ({1})", relaunch.LaunchedCount, preview));
                    }
                    else
                    {
                        notes.Add("0 app açıldı");
                    }
                }
                catch (Exception ex)
                {
                    notes.Add("Hata: " + ex.Message);
                }

                string summary = string.Join("  •  ", notes.ToArray());
                TelemetrySnapshot snap = PowerTelemetry.Read(_config.GpuInstanceId, _sessionPath);

                BeginInvoke((MethodInvoker)delegate
                {
                    ApplyTelemetryToUi(snap);
                    SetBusy(false, summary);
                });
            });
        }

        private void RefreshTelemetryAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                TelemetrySnapshot snap = PowerTelemetry.Read(_config.GpuInstanceId, _sessionPath);
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            ApplyTelemetryToUi(snap);
                            if (snap != null && snap.PowerOnline != _lastPowerOnlineKnown)
                            {
                                HandlePowerLineObserved(snap.PowerOnline);
                            }
                        });
                    }
                }
                catch
                {
                }
            });
        }

        private void ApplyTelemetryToUi(TelemetrySnapshot snap)
        {
            if (snap == null) return;

            _valBattery.Text = string.Format("%{0}", snap.ChargePct);
            _valBattery.ForeColor = (!snap.PowerOnline && snap.ChargePct <= 15) ? AccentWarnRed : TextPrimary;

            if (snap.VoltageMv > 0)
            {
                _valVoltage.Text = string.Format("{0:0.00} V", snap.VoltageVolts);
                _valVoltage.ForeColor = (!snap.PowerOnline && snap.VoltageMv < 13500) ? AccentWarnRed : TextPrimary;
            }
            else
            {
                _valVoltage.Text = "-- V";
                _valVoltage.ForeColor = TextMuted;
            }

            if (snap.PowerOnline && snap.Charging && snap.PowerWatts > 0)
            {
                _valWatts.Text = string.Format("↑ {0:0.0} W", snap.PowerWatts);
                _valWatts.ForeColor = AccentAc;
            }
            else if (!snap.PowerOnline && snap.PowerWatts > 0)
            {
                _valWatts.Text = string.Format("↓ {0:0.0} W", snap.PowerWatts);
                _valWatts.ForeColor = AccentBattery;
            }
            else
            {
                _valWatts.Text = "0,0 W";
                _valWatts.ForeColor = TextPrimary;
            }

            if (snap.FullChargeMWh > 0)
            {
                _valCapacity.Text = string.Format("{0:0.0}/{1:0.0}Wh",
                    snap.RemainingMWh / 1000.0, snap.FullChargeMWh / 1000.0);
            }
            else
            {
                _valCapacity.Text = "-- Wh";
            }

            _valHz.Text = snap.RefreshRateHz > 0 ? string.Format("{0} Hz", snap.RefreshRateHz) : "-- Hz";
            _valGpu.Text = snap.GpuStatus != null ? snap.GpuStatus.DisplayText : "--";

            if (snap.GpuStatus != null && snap.GpuStatus.Kind == GpuStateKind.Disabled)
            {
                _valGpu.ForeColor = AccentBattery;
            }
            else if (snap.GpuStatus != null && snap.GpuStatus.Kind == GpuStateKind.SleepD3)
            {
                _valGpu.ForeColor = AccentAc;
            }
            else
            {
                _valGpu.ForeColor = TextPrimary;
            }

            if (!snap.PowerOnline)
            {
                _hdrHealthOrTime.Text = "TAHMİNİ SÜRE";
                _valHealthOrTime.Text = FormatRemainingTime(snap);
            }
            else
            {
                _hdrHealthOrTime.Text = "PİL SAĞLIĞI";
                if (snap.HealthPct > 0)
                {
                    _valHealthOrTime.Text = string.Format("%{0:0.0}", snap.HealthPct);
                }
                else if (snap.FullChargeMWh > 0)
                {
                    _valHealthOrTime.Text = string.Format("{0:0.0} Wh", snap.FullChargeMWh / 1000.0);
                }
                else
                {
                    _valHealthOrTime.Text = "--";
                }
            }

            _valQueuedApps.Text = string.Format("{0} beklemede", snap.PendingRelaunchCount);
            _valQueuedApps.ForeColor = snap.PendingRelaunchCount > 0 ? AccentBattery : TextMuted;

            if (snap.PowerOnline)
            {
                _lblPowerBadge.Text = snap.Charging ? "PRİZDE (ŞARJ)" : "PRİZDE";
                _lblPowerBadge.ForeColor = AccentAc;
            }
            else
            {
                _lblPowerBadge.Text = "PİLDE";
                _lblPowerBadge.ForeColor = AccentBattery;
            }

            if (_notifyIcon != null)
            {
                string trayText = string.Format(
                    "Katana • %{0} • {1:0.00}V • {2:0.0}W • {3}Hz",
                    snap.ChargePct, snap.VoltageVolts, snap.PowerWatts, snap.RefreshRateHz);
                if (trayText.Length > 63) trayText = trayText.Substring(0, 63);
                _notifyIcon.Text = trayText;
            }
        }

        private static string FormatRemainingTime(TelemetrySnapshot snap)
        {
            int mins = snap.EstimatedRunTimeMin;
            if (mins <= 0 && snap.RemainingMWh > 0 && snap.PowerWatts > 0.5)
            {
                mins = (int)Math.Round(((snap.RemainingMWh / 1000.0) / snap.PowerWatts) * 60.0);
            }
            if (mins <= 0) return "--";
            int hrs = mins / 60;
            int rem = mins % 60;
            if (hrs > 0)
            {
                return string.Format("~{0}s {1}dk", hrs, rem);
            }
            return string.Format("~{0} dk", rem);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChangedHandler;
            if (_telemetryTimer != null)
            {
                _telemetryTimer.Stop();
                _telemetryTimer.Dispose();
            }
            if (_autoDebounceTimer != null)
            {
                _autoDebounceTimer.Stop();
                _autoDebounceTimer.Dispose();
            }
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            base.OnFormClosed(e);
        }

        private static Image LoadEmbeddedLogo()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream stream = asm.GetManifestResourceStream("KatanaPowerToggle.logo.png"))
                {
                    if (stream != null)
                    {
                        using (Image temp = Image.FromStream(stream))
                        {
                            return new Bitmap(temp);
                        }
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                Icon assoc = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (assoc != null) return assoc;
            }
            catch
            {
            }
            return CreateFallbackIcon();
        }

        private static Icon CreateFallbackIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.FromArgb(24, 28, 36));
                using (SolidBrush bolt = new SolidBrush(Color.FromArgb(245, 158, 11)))
                {
                    Point[] pts = new Point[]
                    {
                        new Point(18, 3),
                        new Point(8, 17),
                        new Point(15, 17),
                        new Point(13, 29),
                        new Point(24, 14),
                        new Point(17, 14)
                    };
                    g.FillPolygon(bolt, pts);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }
}
