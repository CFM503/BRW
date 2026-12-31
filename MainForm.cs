using System;
using System.Drawing;
using System.Windows.Forms;

namespace EBSBrowser
{
    public class MainForm : Form
    {
        public const string AppVersion = "1.1.5";
        private AppConfig config;
        private TabControl tabControl;

        private ToolStripButton btnBack;
        private ToolStripButton btnForward;
        private ToolStripButton btnRefresh;
        private ToolStripButton btnHome;
        private ToolStripButton btnNewTab;
        private ToolStripTextBox txtUrl;
        private ToolStripButton btnGo;
        private ToolStripButton btnZoomOut;
        private ToolStripButton btnZoomReset;
        private ToolStripButton btnZoomIn;
        private ToolStripButton btnClearSession;
        private ToolStripButton btnKeepAlive;
        private ToolStripButton btnSettings;
        private ProgressBar progressBar;
        private Panel pnlSessionAlert;
        private Label lblSessionAlert;
        private Button btnReauthEbs;
        private Button btnDismissAlert;
        private bool sessionAlertDismissed = false;
        private StatusStrip statusStrip;
        private ToolStripStatusLabel lblStatus;
        private ToolStripStatusLabel lblZoom;
        private ToolStripStatusLabel lblKeepAlive;
        private ToolStripStatusLabel lblArch;

        private int currentZoom = 100;
        private Timer keepAliveTimer;
        private bool isKeepAliveEnabled = true;
        private readonly System.Collections.Generic.Dictionary<TabPage, bool> tabKeepAliveOverrides = new System.Collections.Generic.Dictionary<TabPage, bool>();
        private NotifyIcon trayIcon;
        private Font boldTabFont;
        private DateTime lastUserScCloseTime = DateTime.MinValue;

        public MainForm(string initialUrl = null)
        {
            try
            {
                this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch {}
            config = ConfigManager.Load();
            if (!string.IsNullOrEmpty(initialUrl))
            {
                config.HomeUrl = initialUrl;
            }
            currentZoom = config.DefaultZoom;
            InitializeComponent();
        }

        private void UpdateWindowTitle(string docTitle = null)
        {
            if (string.IsNullOrEmpty(docTitle))
            {
                this.Text = string.Format("{0} - [版本: v{1}]", config.AppTitle, AppVersion);
            }
            else
            {
                this.Text = string.Format("{0} - {1} [版本: v{2}]", docTitle, config.AppTitle, AppVersion);
            }
        }

        private void InitializeComponent()
        {
            UpdateWindowTitle();
            this.AutoScaleMode = AutoScaleMode.Font;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            this.Size = new Size(Math.Min(1300, Math.Max(900, wa.Width - 40)), Math.Min(850, Math.Max(640, wa.Height - 40)));
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point, 134);
            this.boldTabFont = new Font(this.Font, FontStyle.Bold);
            this.KeyPreview = true;
            this.KeyDown += MainForm_KeyDown;

            // --- Top Toolbar ---
            ToolStrip toolStrip = new ToolStrip();
            toolStrip.GripStyle = ToolStripGripStyle.Hidden;
            toolStrip.Padding = new Padding(8, 6, 8, 6);
            toolStrip.BackColor = Color.FromArgb(248, 250, 252);
            toolStrip.RenderMode = ToolStripRenderMode.System;

            btnBack = new ToolStripButton("◀ 后退");
            btnBack.ToolTipText = "后退 (Alt+Left)";
            btnBack.Enabled = false;
            btnBack.Click += delegate { ExtendedWebBrowser b = GetCurrentBrowser(); if (b != null && b.CanGoBack) b.GoBack(); };

            btnForward = new ToolStripButton("▶ 前进");
            btnForward.ToolTipText = "前进 (Alt+Right)";
            btnForward.Enabled = false;
            btnForward.Click += delegate { ExtendedWebBrowser b = GetCurrentBrowser(); if (b != null && b.CanGoForward) b.GoForward(); };

            btnRefresh = new ToolStripButton("🔄 刷新");
            btnRefresh.ToolTipText = "刷新页面 (F5)";
            btnRefresh.Click += delegate { RefreshBrowserSafely(GetCurrentBrowser()); };

            btnHome = new ToolStripButton("🏠 燃气门户");
            btnHome.ToolTipText = "返回登录门户首页（若当前页签承载 Java 表单则自动切换/新建页签保护表单）";
            btnHome.Font = new Font(this.Font, FontStyle.Bold);
            btnHome.ForeColor = Color.FromArgb(0, 91, 172);
            btnHome.Click += delegate { OpenOrSwitchToHomeTab(); };

            btnNewTab = new ToolStripButton("➕ 新页签");
            btnNewTab.ToolTipText = "新建标签页 (Ctrl+T)";
            btnNewTab.Click += delegate { CreateNewTab("新页签", config.HomeUrl, true); };

            ToolStripLabel lblAddress = new ToolStripLabel("地址:");
            lblAddress.ForeColor = Color.FromArgb(100, 116, 139);

            txtUrl = new ToolStripTextBox();
            txtUrl.Size = new Size(420, 26);
            txtUrl.ToolTipText = "输入网址后按回车跳转";
            txtUrl.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    NavigateTo(txtUrl.Text);
                    e.SuppressKeyPress = true;
                }
            };

            btnGo = new ToolStripButton("转到");
            btnGo.Click += delegate { NavigateTo(txtUrl.Text); };

            btnZoomOut = new ToolStripButton("🔍-");
            btnZoomOut.ToolTipText = "缩小页面 (Ctrl+ -)";
            btnZoomOut.Click += delegate { ChangeZoom(-10); };

            btnZoomReset = new ToolStripButton("100%");
            btnZoomReset.ToolTipText = "重置缩放 (Ctrl+ 0)";
            btnZoomReset.Click += delegate { SetZoom(100); };

            btnZoomIn = new ToolStripButton("🔍+");
            btnZoomIn.ToolTipText = "放大页面 (Ctrl+ +)";
            btnZoomIn.Click += delegate { ChangeZoom(10); };

            btnKeepAlive = new ToolStripButton("⚡ 防超时: 开");
            btnKeepAlive.ToolTipText = "自动在后台刷新会话与防挂机心跳，防止 EBS 登录失效（点击可开启/关闭）";
            btnKeepAlive.ForeColor = Color.FromArgb(16, 128, 64);
            btnKeepAlive.Font = new Font(this.Font, FontStyle.Bold);
            btnKeepAlive.Click += BtnKeepAlive_Click;

            btnClearSession = new ToolStripButton("🧹 清理会话");
            btnClearSession.ToolTipText = "重置浏览器会话与Cookie（当EBS登录失效或Token卡住时点击）";
            btnClearSession.Click += BtnClearSession_Click;

            btnSettings = new ToolStripButton("⚙ 设置");
            btnSettings.ToolTipText = "修改首页网址与默认缩放";
            btnSettings.Click += BtnSettings_Click;

            toolStrip.Items.Add(btnBack);
            toolStrip.Items.Add(btnForward);
            toolStrip.Items.Add(btnRefresh);
            toolStrip.Items.Add(btnHome);
            toolStrip.Items.Add(btnNewTab);
            toolStrip.Items.Add(new ToolStripSeparator());
            toolStrip.Items.Add(lblAddress);
            toolStrip.Items.Add(txtUrl);
            toolStrip.Items.Add(btnGo);
            toolStrip.Items.Add(new ToolStripSeparator());
            toolStrip.Items.Add(btnZoomOut);
            toolStrip.Items.Add(btnZoomReset);
            toolStrip.Items.Add(btnZoomIn);
            toolStrip.Items.Add(new ToolStripSeparator());
            toolStrip.Items.Add(btnKeepAlive);
            toolStrip.Items.Add(btnClearSession);
            toolStrip.Items.Add(btnSettings);

            ToolStripLabel lblVersionBadge = new ToolStripLabel(string.Format("版本: v{0}", AppVersion));
            lblVersionBadge.ForeColor = Color.FromArgb(40, 110, 40);
            lblVersionBadge.Font = new Font(this.Font, FontStyle.Bold);
            lblVersionBadge.Alignment = ToolStripItemAlignment.Right;
            lblVersionBadge.Padding = new Padding(0, 0, 10, 0);
            toolStrip.Items.Add(lblVersionBadge);

            // --- Progress Bar ---
            progressBar = new ProgressBar();
            progressBar.Dock = DockStyle.Top;
            progressBar.Height = 3;
            progressBar.Visible = false;
            progressBar.Style = ProgressBarStyle.Continuous;

            // --- Session Expired Alert Banner (hidden unless KeepAlive confirms Expired) ---
            pnlSessionAlert = new Panel();
            pnlSessionAlert.Dock = DockStyle.Top;
            pnlSessionAlert.Height = 38;
            pnlSessionAlert.BackColor = Color.FromArgb(254, 243, 199);
            pnlSessionAlert.Padding = new Padding(10, 4, 10, 4);
            pnlSessionAlert.Visible = false;

            btnDismissAlert = new Button();
            btnDismissAlert.Dock = DockStyle.Right;
            btnDismissAlert.Width = 64;
            btnDismissAlert.Text = "忽略";
            btnDismissAlert.FlatStyle = FlatStyle.System;
            btnDismissAlert.Click += delegate
            {
                sessionAlertDismissed = true;
                pnlSessionAlert.Visible = false;
            };

            btnReauthEbs = new Button();
            btnReauthEbs.Dock = DockStyle.Right;
            btnReauthEbs.Width = 152;
            btnReauthEbs.Text = "🔑 一键重新认证 EBS";
            btnReauthEbs.FlatStyle = FlatStyle.System;
            btnReauthEbs.Click += delegate { OpenReauthTab(); };

            lblSessionAlert = new Label();
            lblSessionAlert.Dock = DockStyle.Fill;
            lblSessionAlert.TextAlign = ContentAlignment.MiddleLeft;
            lblSessionAlert.ForeColor = Color.FromArgb(146, 64, 14);
            lblSessionAlert.Font = this.boldTabFont;
            lblSessionAlert.Text = "⚠ EBS 会话已失效（可能已达服务器 4 小时上限）。请先保存当前表单数据，再点击右侧重新认证，避免直接新开表单触发 FRM-92101 退出！";

            pnlSessionAlert.Controls.Add(lblSessionAlert);
            pnlSessionAlert.Controls.Add(btnReauthEbs);
            pnlSessionAlert.Controls.Add(btnDismissAlert);

            // --- Bottom Status Strip ---
            statusStrip = new StatusStrip();
            statusStrip.BackColor = Color.FromArgb(241, 245, 249);
            statusStrip.Padding = new Padding(4, 2, 4, 2);

            lblStatus = new ToolStripStatusLabel("初始化中...");
            lblStatus.Spring = true;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;

            lblZoom = new ToolStripStatusLabel(string.Format("缩放: {0}%", currentZoom));
            lblZoom.BorderSides = ToolStripStatusLabelBorderSides.Left;
            lblZoom.Padding = new Padding(8, 0, 8, 0);

            lblKeepAlive = new ToolStripStatusLabel("⚡ 防超时: 激活");
            lblKeepAlive.BorderSides = ToolStripStatusLabelBorderSides.Left;
            lblKeepAlive.ForeColor = Color.FromArgb(16, 128, 64);
            lblKeepAlive.Padding = new Padding(8, 0, 8, 0);
            lblKeepAlive.ToolTipText = "点击可立即手动触发一次保活检测并查看状态";
            lblKeepAlive.Click += delegate { SendKeepAlive(); };

            lblArch = new ToolStripStatusLabel(string.Format("当前版本: v{0} (32位 IE11)", AppVersion));
            lblArch.BorderSides = ToolStripStatusLabelBorderSides.Left;
            lblArch.ForeColor = Color.FromArgb(40, 110, 40);
            lblArch.Font = new Font(this.Font, FontStyle.Bold);
            lblArch.Padding = new Padding(8, 0, 8, 0);

            statusStrip.Items.Add(lblStatus);
            statusStrip.Items.Add(lblArch);
            statusStrip.Items.Add(lblZoom);
            statusStrip.Items.Add(lblKeepAlive);

            // --- Tab Control ---
            tabControl = new TabControl();
            tabControl.Dock = DockStyle.Fill;
            tabControl.DrawMode = TabDrawMode.OwnerDrawFixed;
            tabControl.ItemSize = new Size(180, 28);
            tabControl.SizeMode = TabSizeMode.Fixed;
            tabControl.Padding = new Point(14, 4);
            tabControl.DrawItem += TabControl_DrawItem;
            tabControl.MouseDown += TabControl_MouseDown;
            tabControl.SelectedIndexChanged += TabControl_SelectedIndexChanged;

            // Layout assembly
            this.Controls.Add(tabControl);
            this.Controls.Add(pnlSessionAlert);
            this.Controls.Add(progressBar);
            this.Controls.Add(toolStrip);
            this.Controls.Add(statusStrip);

            this.Load += MainForm_Load;
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            NativeMethods.PreventSleep();
            KeepAliveService.Initialize(this, delegate { return config; });

            // Create first tab
            CreateNewTab("中国燃气门户", config.HomeUrl, true);

            // Initialize Keep-Alive timer
            keepAliveTimer = new Timer();
            keepAliveTimer.Interval = KeepAliveIntervalMs();
            keepAliveTimer.Tick += KeepAliveTimer_Tick;
            keepAliveTimer.Start();

            // Tray icon used for balloon alerts when the session state changes
            try
            {
                trayIcon = new NotifyIcon();
                trayIcon.Icon = this.Icon ?? SystemIcons.Application;
                trayIcon.Text = "EBS 专用工作台";
                trayIcon.Visible = true;
                trayIcon.DoubleClick += delegate { this.WindowState = FormWindowState.Normal; this.Activate(); };
            }
            catch {}

            // Real keep-alive verdicts -> status bar
            KeepAliveService.StateChecked += KeepAliveService_StateChecked;

            // Start Tier 3 Intelligent Session Guard
            SessionGuard.OnSessionRescued += SessionGuard_OnSessionRescued;
            SessionGuard.OnSessionExpired += SessionGuard_OnSessionExpired;
            SessionGuard.Start(config);
            NativeMethods.Log("Startup", string.Format("v{0} keep-alive every {1} min, AutoRescue={2}", AppVersion, KeepAliveIntervalMs() / 60000, config.AutoRescue));
        }

        private int KeepAliveIntervalMs()
        {
            return Math.Max(1, Math.Min(10, config.KeepAliveMinutes)) * 60 * 1000;
        }

        private void ShowBalloon(string title, string text, ToolTipIcon icon)
        {
            try
            {
                if (trayIcon != null) trayIcon.ShowBalloonTip(8000, title, text, icon);
            }
            catch {}
        }

        private void KeepAliveService_StateChecked(SessionState oldState, SessionState newState)
        {
            try
            {
                if (this.IsDisposed || !this.IsHandleCreated) return;
                this.BeginInvoke(new Action(UpdateKeepAliveStatus));
            }
            catch {}
        }

        private void UpdateKeepAliveStatus()
        {
            if (!isKeepAliveEnabled) return;
            KeepAliveSnapshot snap = KeepAliveService.GetSnapshot();
            SessionState s = snap.State;
            string tip = string.Format("上次检测: {0:yyyy-MM-dd HH:mm:ss}\r\n上次确认在线: {1}\r\nEBS 地址: {2}\r\nEBS 结果: {3}\r\n门户状态: {4} ({5})\r\n（点击可立即检测一次）",
                snap.LastCheckTime,
                snap.LastAliveTime == DateTime.MinValue ? "无" : snap.LastAliveTime.ToString("yyyy-MM-dd HH:mm:ss"),
                snap.EbsBase + (snap.EbsSeen ? "" : " (默认, 尚未打开 EBS)"),
                snap.LastDetail,
                snap.PortalState,
                snap.LastPortalDetail ?? "未知");
            lblKeepAlive.ToolTipText = tip;
            if (snap.SilentRecoveryInProgress)
            {
                lblKeepAlive.Text = "⚡ 正在后台静默续期 EBS…";
                lblKeepAlive.ForeColor = Color.FromArgb(0, 102, 204);
                if (pnlSessionAlert != null) pnlSessionAlert.Visible = false;
                return;
            }
            switch (s)
            {
                case SessionState.Alive:
                    lblKeepAlive.Text = string.Format("⚡ EBS 会话在线 (已确认 {0:HH:mm})", snap.LastAliveTime);
                    lblKeepAlive.ForeColor = Color.FromArgb(16, 128, 64);
                    sessionAlertDismissed = false;
                    if (pnlSessionAlert != null) pnlSessionAlert.Visible = false;
                    break;
                case SessionState.Expired:
                    lblKeepAlive.Text = string.Format("⛔ EBS 会话已失效 ({0:HH:mm})", snap.LastCheckTime);
                    lblKeepAlive.ForeColor = Color.FromArgb(200, 30, 30);
                    if (pnlSessionAlert != null && !sessionAlertDismissed) pnlSessionAlert.Visible = true;
                    break;
                default:
                    if (!snap.EbsSeen && snap.PortalState == SessionState.Alive)
                    {
                        lblKeepAlive.Text = "⚡ 门户在线 (待进入 EBS)";
                        lblKeepAlive.ForeColor = Color.FromArgb(16, 128, 64);
                    }
                    else if (snap.LastCheckTime == DateTime.MinValue)
                    {
                        lblKeepAlive.Text = "⚡ 防超时: 守护中";
                        lblKeepAlive.ForeColor = Color.FromArgb(16, 128, 64);
                    }
                    else
                    {
                        lblKeepAlive.Text = string.Format("⚡ 防超时: 待确认 ({0:HH:mm})", snap.LastCheckTime);
                        lblKeepAlive.ForeColor = Color.FromArgb(160, 110, 0);
                    }
                    break;
            }
        }

        private void SessionGuard_OnSessionExpired(string msg)
        {
            try
            {
                this.BeginInvoke(new Action(delegate
                {
                    sessionAlertDismissed = false;
                    UpdateKeepAliveStatus();
                    lblStatus.Text = msg;
                    ShowBalloon("EBS 会话已失效", "已达会话有效期上限。请先保存表单数据，再点击工作台上方【一键重新认证 EBS】恢复会话，避免触发 FRM-92101。", ToolTipIcon.Warning);
                }));
            }
            catch {}
        }

        private void OpenReauthTab()
        {
            try
            {
                string targetUrl = KeepAliveService.EbsSeen
                    ? (KeepAliveService.EbsBase + "/OA_HTML/ssologin")
                    : config.HomeUrl;
                if (config.AutoFillLogin && !string.IsNullOrEmpty(config.SavedUsername) && !string.IsNullOrEmpty(config.SavedPasswordCipher))
                {
                    SessionGuard.ActivateRescueWindow(5);
                }
                NativeMethods.Log("Auth", "User triggered 1-click re-auth: " + targetUrl);
                CreateNewTab("重新登录 EBS", targetUrl, true);
            }
            catch (Exception ex)
            {
                NativeMethods.Log("Auth_Error", ex.Message);
            }
        }

        private void RefreshBrowserSafely(ExtendedWebBrowser b)
        {
            if (b == null || b.IsDisposed) return;
            string curUrl = b.Url != null ? b.Url.ToString() : "";
            if (curUrl.IndexOf("frmservlet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                curUrl.IndexOf("runforms.jsp", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                DialogResult dr = MessageBox.Show(
                    "该页签为 Oracle Forms 启动页（一次性 ticket）。直接刷新会重复提交已失效凭证，容易触发 FRM-92101 弹窗并导致 Forms 退出！\r\n\r\n是否改为打开一个新的 EBS 主页标签页？\r\n（点击【是】打开新主页，【否】取消本次刷新）",
                    "防 FRM-92101 刷新保护",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button1);
                if (dr == DialogResult.Yes)
                {
                    string home = KeepAliveService.EbsSeen
                        ? (KeepAliveService.EbsBase + "/OA_HTML/OA.jsp?OAFunc=OANEWHOMEPAGE")
                        : config.HomeUrl;
                    CreateNewTab("EBS 主页", home, true);
                }
                return;
            }
            b.Refresh();
        }

        private void SessionGuard_OnSessionRescued(string msg)
        {
            try
            {
                this.BeginInvoke(new Action(delegate
                {
                    lblKeepAlive.Text = "⚡ " + msg;
                    lblKeepAlive.ForeColor = Color.FromArgb(0, 102, 204);
                    lblStatus.Text = msg;
                    ShowBalloon("EBS 会话看护", msg, ToolTipIcon.Info);
                }));
            }
            catch
            {
            }
        }

        #region Tab Management

        public ExtendedWebBrowser GetCurrentBrowser()
        {
            if (tabControl.SelectedTab != null && tabControl.SelectedTab.Tag is ExtendedWebBrowser)
            {
                return (ExtendedWebBrowser)tabControl.SelectedTab.Tag;
            }
            return null;
        }

        public ExtendedWebBrowser CreateNewTab(string title, string url, bool selectImmediately)
        {
            TabPage page = new TabPage(title);
            ExtendedWebBrowser b = new ExtendedWebBrowser();
            b.Dock = DockStyle.Fill;
            page.Tag = b;
            page.Controls.Add(b);
            b.CreateControl();

            // Wire browser events
            b.Navigated += delegate(object s, WebBrowserNavigatedEventArgs args)
            {
                if (args.Url != null)
                {
                    NativeMethods.Log("Navigated", string.Format("Tab '{0}' navigated to: {1}", page.Text, args.Url));
                    KeepAliveService.ObserveUrl(args.Url);
                    if (tabControl.SelectedTab == page)
                    {
                        txtUrl.Text = args.Url.ToString();
                    }
                }
            };

            b.DocumentCompleted += delegate(object s, WebBrowserDocumentCompletedEventArgs args)
            {
                if (tabControl.SelectedTab == page)
                {
                    if (b.Url != null) txtUrl.Text = b.Url.ToString();
                    lblStatus.Text = "完成";
                    progressBar.Visible = false;
                }
                if (currentZoom != 100)
                {
                    b.SetZoom(currentZoom);
                }

                // Attempt auto-filling saved login credentials (with SPA retry for IAM login pages)
                TryAutoFillCredentials(b);

                // Immediately re-verify EBS state when a tab lands on EBS OA.jsp while not Alive
                string completedUrl = args.Url != null ? args.Url.ToString() : "";
                if (completedUrl.IndexOf("/OA_HTML/OA.jsp", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    completedUrl.IndexOf("Login", StringComparison.OrdinalIgnoreCase) < 0 &&
                    KeepAliveService.State != SessionState.Alive)
                {
                    KeepAliveService.CheckNowAsync("navigated-to-ebs");
                }

                // Auto-close orphan tabs that were only opened to trigger an EBS/file download (e.g. FNDWRR.exe)
                // and ended up on IE's "导航已取消" (navcancl.htm) page, or EBS's close.jsp helper tab.
                string docTitleNow = b.DocumentTitle ?? "";
                bool isFndCloseHelper = completedUrl.IndexOf("/OA_HTML/jsp/fnd/close.jsp", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isNavCanceled =
                    docTitleNow == "导航已取消" ||
                    docTitleNow == "Navigation Canceled" ||
                    completedUrl.IndexOf("navcancl.htm", StringComparison.OrdinalIgnoreCase) >= 0;

                if ((isNavCanceled || isFndCloseHelper) && page != tabControl.TabPages[0] && tabControl.TabPages.Count > 1 && (!b.CanGoBack || isFndCloseHelper))
                {
                    Timer closeTimer = new Timer();
                    closeTimer.Interval = 600;
                    closeTimer.Tick += delegate
                    {
                        closeTimer.Stop();
                        closeTimer.Dispose();
                        try
                        {
                            if (!b.IsDisposed && tabControl.TabPages.Contains(page) &&
                                page != tabControl.TabPages[0] && tabControl.TabPages.Count > 1)
                            {
                                string curTitle = b.DocumentTitle ?? "";
                                string curU = b.Url != null ? b.Url.ToString() : "";
                                if (curU.IndexOf("/OA_HTML/jsp/fnd/close.jsp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    (!b.CanGoBack && (curTitle == "导航已取消" || curTitle == "Navigation Canceled")))
                                {
                                    NativeMethods.Log("TabCleanup", "Auto-closed helper/canceled tab: " + curU);
                                    CloseTab(page, false);
                                }
                            }
                        }
                        catch {}
                    };
                    closeTimer.Start();
                }
            };

            b.DocumentTitleChanged += delegate(object s, EventArgs args)
            {
                string docTitle = b.DocumentTitle;
                if (!string.IsNullOrEmpty(docTitle))
                {
                    // Truncate tab text if too long
                    string tabText = docTitle.Length > 12 ? docTitle.Substring(0, 12) + ".." : docTitle;
                    page.Text = tabText;
                    if (tabControl.SelectedTab == page)
                    {
                        UpdateWindowTitle(docTitle);
                    }
                }
            };

            b.StatusTextChanged += delegate(object s, EventArgs args)
            {
                if (tabControl.SelectedTab == page)
                {
                    lblStatus.Text = b.StatusText ?? "就绪";
                }
            };

            b.ProgressChangeEvent += delegate(object s, ProgressChangeEventArgs args)
            {
                if (tabControl.SelectedTab == page)
                {
                    if (args.ProgressMax > 0 && args.Progress >= 0 && args.Progress <= args.ProgressMax)
                    {
                        progressBar.Visible = true;
                        progressBar.Maximum = args.ProgressMax;
                        progressBar.Value = args.Progress;
                        if (args.Progress == args.ProgressMax)
                        {
                            progressBar.Visible = false;
                        }
                    }
                    else
                    {
                        progressBar.Visible = false;
                    }
                }
            };

            b.CanGoBackChanged += delegate
            {
                if (tabControl.SelectedTab == page) btnBack.Enabled = b.CanGoBack;
            };

            b.CanGoForwardChanged += delegate
            {
                if (tabControl.SelectedTab == page) btnForward.Enabled = b.CanGoForward;
            };

            DateTime tabCreatedTime = DateTime.Now;

            // Intercept popup windows and turn them into tabs!
            b.NewWindow3Event += delegate(object s, NewWindow3EventArgs args)
            {
                try
                {
                    NativeMethods.Log("NewWindow3", string.Format("Popup requested. Target URL: {0}, Context: {1}", args.Url, args.UrlContext));
                    if (!string.IsNullOrEmpty(args.Url) && !args.Url.Equals("about:blank", StringComparison.OrdinalIgnoreCase))
                    {
                        // Direct tab creation and navigation: 100% reliable across all IE/EBS versions!
                        args.Cancel = true;
                        string targetUrl = args.Url;
                        try
                        {
                            if (b.Url != null && !targetUrl.Contains("://"))
                            {
                                targetUrl = new Uri(b.Url, targetUrl).ToString();
                            }
                        }
                        catch {}
                        this.BeginInvoke(new Action(delegate
                        {
                            CreateNewTab("加载中...", targetUrl, true);
                        }));
                        NativeMethods.Log("NewWindow3", "Handled via direct tab navigation to: " + targetUrl);
                    }
                    else
                    {
                        ExtendedWebBrowser newTabBrowser = CreateNewTab("加载中...", null, true);
                        if (newTabBrowser != null)
                        {
                            args.PPDisp = newTabBrowser.ActiveXInstance;
                            NativeMethods.Log("NewWindow3", "Assigned PPDisp for blank popup.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    NativeMethods.Log("NewWindow3_Error", ex.Message);
                }
            };

            b.NewWindow2Event += delegate(object s, NewWindow2EventArgs args)
            {
                try
                {
                    NativeMethods.Log("NewWindow2", "Popup requested via NewWindow2");
                    ExtendedWebBrowser newTabBrowser = CreateNewTab("加载中...", null, true);
                    if (newTabBrowser != null)
                    {
                        args.PPDisp = newTabBrowser.ActiveXInstance;
                        NativeMethods.Log("NewWindow2", "Assigned PPDisp for NewWindow2.");
                    }
                }
                catch (Exception ex)
                {
                    NativeMethods.Log("NewWindow2_Error", ex.Message);
                }
            };

            b.WindowClosingEvent += delegate(object s, WindowClosingEventArgs args)
            {
                try
                {
                    NativeMethods.Log("WindowClosing", string.Format("window.close() called on tab: '{0}', URL: '{1}'", page.Text, b.Url));
                    // CRITICAL: Always keep Cancel = true for COM so MSHTML does not send WM_CLOSE to MainForm!
                    args.Cancel = true;

                    // NEVER close if it's the only tab or the primary home tab:
                    if (page == tabControl.TabPages[0] || tabControl.TabPages.Count <= 1)
                    {
                        NativeMethods.Log("WindowClosing", "Ignored close request for primary tab.");
                        return;
                    }

                    string tabUrl = (b.Url != null) ? b.Url.ToString() : "";
                    string tabTitle = b.DocumentTitle ?? "";
                    bool isFndCloseHelper = tabUrl.IndexOf("/OA_HTML/jsp/fnd/close.jsp", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isEbs = !isFndCloseHelper &&
                                 (tabUrl.IndexOf("/OA_HTML/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  tabUrl.IndexOf("frmservlet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  tabUrl.IndexOf("/forms/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  tabTitle.IndexOf("Oracle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  tabTitle.IndexOf("EBS", StringComparison.OrdinalIgnoreCase) >= 0);

                    // If it is an EBS Form or was created recently (< 30s, except explicit close.jsp) or is busy, NEVER auto-close it!
                    if (isEbs || (!isFndCloseHelper && (DateTime.Now - tabCreatedTime).TotalSeconds < 30) || b.IsBusy)
                    {
                        NativeMethods.Log("WindowClosing", "Ignored close request for active/recent EBS session.");
                        return;
                    }

                    // Only transient helper popups (e.g. intermediate OAuth / SSO popup that finished) can be closed:
                    this.BeginInvoke(new Action(delegate { CloseTab(page, false); }));
                }
                catch (Exception ex)
                {
                    NativeMethods.Log("WindowClosing_Error", ex.Message);
                }
            };

            tabControl.TabPages.Add(page);

            if (selectImmediately)
            {
                tabControl.SelectedTab = page;
            }

            if (!string.IsNullOrEmpty(url))
            {
                b.Navigate(url);
            }

            return b;
        }

        private void CloseTab(TabPage page, bool promptConfirm)
        {
            if (page == null) return;

            ExtendedWebBrowser b = page.Tag as ExtendedWebBrowser;
            if (promptConfirm && b != null)
            {
                string url = (b.Url != null) ? b.Url.ToString() : "";
                string title = b.DocumentTitle ?? "";
                bool isFormsHost = IsFormsAppletHostBrowser(b);
                if (isFormsHost ||
                    url.IndexOf("/OA_HTML/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    title.IndexOf("Oracle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    title.IndexOf("EBS", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string warnMsg = isFormsHost
                        ? "该页签承载着正在运行的 Oracle Forms Java 表单插件，关闭此页签将导致 Java 表单窗口立即强制退出！\r\n\r\n确定要关闭此页签吗？"
                        : "该页签正在运行 Oracle EBS 业务页面，确定要关闭此页签吗？";
                    DialogResult dr = MessageBox.Show(
                        warnMsg,
                        "安全关闭确认",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2);
                    if (dr != DialogResult.Yes) return;
                }
            }

            if (tabControl.TabPages.Count <= 1)
            {
                // If it's the last tab, don't close, reset to Home
                if (b != null) b.Navigate(config.HomeUrl);
                page.Text = "中国燃气门户";
            }
            else
            {
                tabKeepAliveOverrides.Remove(page);
                tabControl.TabPages.Remove(page);
                if (b != null)
                {
                    b.Dispose();
                }
            }
        }

        private void TabControl_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= tabControl.TabPages.Count) return;

            TabPage page = tabControl.TabPages[e.Index];
            Rectangle r = tabControl.GetTabRect(e.Index);
            bool isSelected = (e.Index == tabControl.SelectedIndex);

            // Tab background
            using (SolidBrush bgBrush = new SolidBrush(isSelected ? Color.White : Color.FromArgb(241, 245, 249)))
            {
                e.Graphics.FillRectangle(bgBrush, r);
            }

            // Top highlight line for selected tab
            if (isSelected)
            {
                using (Pen topPen = new Pen(Color.FromArgb(0, 91, 172), 3))
                {
                    e.Graphics.DrawLine(topPen, r.Left, r.Top + 1, r.Right, r.Top + 1);
                }
            }

            // Tab text
            Rectangle textRect = new Rectangle(r.Left + 8, r.Top + 4, r.Width - 32, r.Height - 6);
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis;
            Color textColor = isSelected ? Color.FromArgb(15, 23, 42) : Color.FromArgb(100, 116, 139);
            Font textFont = isSelected ? (boldTabFont ?? this.Font) : this.Font;
            TextRenderer.DrawText(e.Graphics, page.Text, textFont, textRect, textColor, flags);

            // Close button [x]
            Rectangle closeRect = new Rectangle(r.Right - 18, r.Top + (r.Height - 12) / 2, 12, 12);
            using (Font closeFont = new Font("Arial", 8.5f, FontStyle.Bold))
            {
                TextRenderer.DrawText(e.Graphics, "×", closeFont, closeRect, Color.FromArgb(148, 163, 184), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        private void TabControl_MouseDown(object sender, MouseEventArgs e)
        {
            for (int i = 0; i < tabControl.TabPages.Count; i++)
            {
                Rectangle r = tabControl.GetTabRect(i);
                Rectangle closeRect = new Rectangle(r.Right - 18, r.Top + (r.Height - 12) / 2, 14, 14);

                // Left click on close button
                if (e.Button == MouseButtons.Left && closeRect.Contains(e.Location))
                {
                    CloseTab(tabControl.TabPages[i], true);
                    return;
                }
                // Middle click on tab header
                if (e.Button == MouseButtons.Middle && r.Contains(e.Location))
                {
                    CloseTab(tabControl.TabPages[i], true);
                    return;
                }
                // Right click on tab header -> context menu
                if (e.Button == MouseButtons.Right && r.Contains(e.Location))
                {
                    ShowTabContextMenu(tabControl.TabPages[i], e.Location);
                    return;
                }
            }
        }

        private void ShowTabContextMenu(TabPage page, Point location)
        {
            if (page == null) return;
            ExtendedWebBrowser browser = page.Tag as ExtendedWebBrowser;
            bool currentlyAlive = ShouldKeepTabAlive(page, browser);

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem miKeepAlive = new ToolStripMenuItem("⚡ 此页签保持在线（防超时）");
            miKeepAlive.Checked = currentlyAlive;
            miKeepAlive.Click += delegate
            {
                tabKeepAliveOverrides[page] = !currentlyAlive;
            };

            ToolStripMenuItem miRefresh = new ToolStripMenuItem("🔄 刷新此页签");
            miRefresh.Click += delegate
            {
                RefreshBrowserSafely(browser);
            };

            ToolStripMenuItem miClose = new ToolStripMenuItem("❌ 关闭此页签");
            miClose.Click += delegate
            {
                CloseTab(page, true);
            };

            menu.Items.Add(miKeepAlive);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miRefresh);
            menu.Items.Add(miClose);
            menu.Closed += delegate { menu.Dispose(); };
            menu.Show(tabControl, location);
        }

        private void TabControl_SelectedIndexChanged(object sender, EventArgs e)
        {
            ExtendedWebBrowser b = GetCurrentBrowser();
            if (b != null)
            {
                txtUrl.Text = (b.Url != null) ? b.Url.ToString() : "";
                btnBack.Enabled = b.CanGoBack;
                btnForward.Enabled = b.CanGoForward;
                lblStatus.Text = b.StatusText ?? "就绪";
                UpdateWindowTitle(b.DocumentTitle);
            }
        }

        #endregion

        #region Navigation & Actions

        private static bool IsFormsAppletHostBrowser(ExtendedWebBrowser b)
        {
            if (b == null || b.IsDisposed || b.Url == null) return false;
            string u = b.Url.ToString();
            return u.IndexOf("frmservlet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   u.IndexOf("runforms.jsp", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void OpenOrSwitchToHomeTab()
        {
            ExtendedWebBrowser cur = GetCurrentBrowser();
            if (!IsFormsAppletHostBrowser(cur))
            {
                NavigateTo(config.HomeUrl);
                return;
            }

            // Never navigate a live Forms Applet host tab away (unloading the <object> tag kills Oracle Forms!).
            // Switch to an existing portal tab if present, otherwise open a new tab.
            Uri homeUri;
            string homeHost = Uri.TryCreate(config.HomeUrl, UriKind.Absolute, out homeUri) ? homeUri.Host : "portal.chinagasholdings.com";
            foreach (TabPage p in tabControl.TabPages)
            {
                ExtendedWebBrowser eb = p.Tag as ExtendedWebBrowser;
                if (eb != null && !eb.IsDisposed && eb.Url != null && !IsFormsAppletHostBrowser(eb) &&
                    string.Equals(eb.Url.Host, homeHost, StringComparison.OrdinalIgnoreCase))
                {
                    tabControl.SelectedTab = p;
                    lblStatus.Text = "已切换至门户页签（已保护 Java 表单宿主页签不被关闭）";
                    return;
                }
            }
            CreateNewTab("中国燃气门户", config.HomeUrl, true);
            lblStatus.Text = "已在新页签打开门户（已保护 Java 表单宿主页签不被卸载）";
        }

        private void NavigateTo(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            string target = url.Trim();
            if (!target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                target = "https://" + target;
            }

            ExtendedWebBrowser b = GetCurrentBrowser();
            if (IsFormsAppletHostBrowser(b))
            {
                CreateNewTab("新页签", target, true);
                lblStatus.Text = "已在新页签打开网址（保护运行中的 Java 表单宿主页签不被卸载）";
                return;
            }

            if (b != null)
            {
                try
                {
                    txtUrl.Text = target;
                    lblStatus.Text = "正在加载: " + target;
                    b.Navigate(target);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("网址跳转失败: " + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void ChangeZoom(int delta)
        {
            int target = currentZoom + delta;
            if (target >= 50 && target <= 250)
            {
                SetZoom(target);
            }
        }

        private void SetZoom(int zoom)
        {
            currentZoom = zoom;
            ExtendedWebBrowser b = GetCurrentBrowser();
            if (b != null)
            {
                b.SetZoom(zoom);
            }
            btnZoomReset.Text = zoom + "%";
            lblZoom.Text = string.Format("缩放: {0}%", zoom);
        }

        private void BtnClearSession_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show("是否确认清除当前浏览器会话与 Cookie？\r\n（清除后将关闭当前 JRE 6 表单进程并重新加载门户登录页面）", "重置会话确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            {
                KeepAliveService.ResetSessionState();
                NativeMethods.ClearSession();
                NativeMethods.CleanZombieJavaProcesses();
                if (pnlSessionAlert != null) pnlSessionAlert.Visible = false;
                ExtendedWebBrowser b = GetCurrentBrowser();
                if (b != null && !b.IsDisposed)
                {
                    txtUrl.Text = config.HomeUrl;
                    b.Navigate(config.HomeUrl);
                }
            }
        }

        private void BtnSettings_Click(object sender, EventArgs e)
        {
            using (SettingsForm sf = new SettingsForm(config))
            {
                if (sf.ShowDialog(this) == DialogResult.OK)
                {
                    config = ConfigManager.Load();
                    KeepAliveService.SetConfiguredHomeUrl(config.HomeUrl);
                    ExtendedWebBrowser cur = GetCurrentBrowser();
                    UpdateWindowTitle(cur != null ? cur.DocumentTitle : null);
                    SetZoom(config.DefaultZoom);
                    keepAliveTimer.Interval = KeepAliveIntervalMs();
                    SessionGuard.UpdateConfig(config);

                    // If credentials were just saved, attempt auto-fill on active browser
                    if (cur != null)
                    {
                        TryAutoFillCredentials(cur);
                    }
                }
            }
        }

        private void TryAutoFillCredentials(ExtendedWebBrowser targetBrowser)
        {
            bool rescue = SessionGuard.IsRescueActive;
            KeepAliveService.TryAutoFillBrowser(
                targetBrowser,
                config,
                rescue,
                rescue,
                SessionGuard.TryConsumeLoginSubmit,
                SessionGuard.NotifyLoginSubmitted);
        }

        #endregion

        #region Keep-Alive Logic

        private void KeepAliveTimer_Tick(object sender, EventArgs e)
        {
            if (!isKeepAliveEnabled) return;
            SendKeepAlive();
        }

        private void SendKeepAlive()
        {
            try
            {
                NativeMethods.PreventSleep();

                // 1. Verified keep-alive: native ping (with real result) + hidden EBS home page refresh (only when Alive)
                KeepAliveService.RunCycle(this, config != null && config.AutoRescue);

                // 2. Forms AWT Canvas and input message pump pulse
                int pulsedForms = NativeMethods.PulseFormsActivity();

                // 3. Tab browser dynamic script refresh
                int pingedTabs = 0;
                foreach (TabPage page in tabControl.TabPages)
                {
                    ExtendedWebBrowser b = page.Tag as ExtendedWebBrowser;
                    if (b != null && ExecuteKeepAlivePing(page, b))
                    {
                        pingedTabs++;
                    }
                }

                // Status text is updated with the REAL result when the ping completes (UpdateKeepAliveStatus)
                lblStatus.Text = string.Format("保活已执行 {0:HH:mm:ss}：页签 {1} 个，Forms 窗口 {2} 个，正在验证会话…", DateTime.Now, pingedTabs, pulsedForms);
            }
            catch
            {
            }
        }

        private static bool IsEbsOrPortalUri(Uri u)
        {
            if (u == null) return false;
            string host = u.Host ?? "";
            string abs = u.AbsoluteUri ?? "";
            return host.IndexOf("ebs.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   host.IndexOf("portal.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   abs.IndexOf("chinagas", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   abs.IndexOf("/OA_HTML/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   abs.IndexOf("/forms/", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private bool MatchesCustomKeepAliveDomain(Uri u)
        {
            if (u == null || string.IsNullOrEmpty(config.KeepAliveDomains)) return false;
            string[] patterns = config.KeepAliveDomains.Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string abs = u.AbsoluteUri ?? "";
            string host = u.Host ?? "";
            foreach (string raw in patterns)
            {
                string p = raw.Trim();
                if (string.IsNullOrEmpty(p)) continue;
                if (host.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    abs.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private bool ShouldKeepTabAlive(TabPage page, ExtendedWebBrowser targetBrowser)
        {
            if (targetBrowser == null || targetBrowser.IsDisposed || targetBrowser.Url == null) return false;
            Uri u = targetBrowser.Url;
            if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;

            bool manualOverride;
            if (page != null && tabKeepAliveOverrides.TryGetValue(page, out manualOverride))
            {
                return manualOverride;
            }

            if (config.KeepAliveAllTabs) return true;
            if (IsEbsOrPortalUri(u)) return true;
            return MatchesCustomKeepAliveDomain(u);
        }

        private bool ExecuteKeepAlivePing(TabPage page, ExtendedWebBrowser targetBrowser)
        {
            try
            {
                if (!ShouldKeepTabAlive(page, targetBrowser) || targetBrowser.Document == null)
                {
                    return false;
                }

                // Do NOT run eval() XHR scripts inside live Oracle Forms Applet host pages (frmservlet / runforms.jsp);
                // KeepAliveService + hiddenBrowser already maintain EBS ICX cookies without churning MSHTML/LiveConnect.
                if (IsFormsAppletHostBrowser(targetBrowser))
                {
                    return false;
                }

                string curUrl = targetBrowser.Url != null ? targetBrowser.Url.ToString() : "";
                if (curUrl.IndexOf("code=", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    curUrl.IndexOf("icx_ticket=", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    curUrl.IndexOf("logout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    curUrl.IndexOf("authnEngine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    curUrl.IndexOf("authenticate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    curUrl.IndexOf("ssologin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    curUrl.IndexOf("navcancl", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }

                KeepAliveSnapshot snap = KeepAliveService.GetSnapshot();
                string skipEbsXhr = (snap.State == SessionState.Expired || snap.SilentRecoveryInProgress) ? "true" : "false";
                string skipPortalXhr = snap.PortalState == SessionState.Expired ? "true" : "false";

                // Send dynamic XHR request to refresh EBS / portal / general web sessions
                string script = "(function(){" +
                    "try{" +
                    "  var host = window.location.protocol + '//' + window.location.host;" +
                    "  var href = window.location.href;" +
                    "  var isEbs = (host.indexOf('ebs.') !== -1 || href.indexOf('/OA_HTML/') !== -1 || href.indexOf('/forms/') !== -1);" +
                    "  var isPortal = (!isEbs && host.indexOf('portal.') !== -1);" +
                    "  var skipEbs = " + skipEbsXhr + ";" +
                    "  var skipPortal = " + skipPortalXhr + ";" +
                    "  if(isEbs && !skipEbs){" +
                    "    var xhr = new XMLHttpRequest();" +
                    "    xhr.open('GET', host + '/OA_HTML/OA.jsp?OAFunc=OANEWHOMEPAGE&_ka=' + (new Date()).getTime(), true);" +
                    "    xhr.withCredentials = true;" +
                    "    xhr.send(null);" +
                    "    var img = new Image();" +
                    "    img.src = host + '/OA_HTML/cabo/images/skyros/t.gif?_t=' + (new Date()).getTime();" +
                    "  }" +
                    "  if(isPortal && !skipPortal){" +
                    "    var xhr2 = new XMLHttpRequest();" +
                    "    xhr2.open('GET', host + '/group/frontend?_ka=' + (new Date()).getTime(), true);" +
                    "    xhr2.withCredentials = true;" +
                    "    xhr2.send(null);" +
                    "    var xhr3 = new XMLHttpRequest();" +
                    "    xhr3.open('GET', host + '/c/portal/extend_session?_t=' + (new Date()).getTime(), true);" +
                    "    xhr3.withCredentials = true;" +
                    "    xhr3.send(null);" +
                    "  }" +
                    "  if(!isEbs && !isPortal && host.indexOf('iam.') === -1 && (window.location.protocol === 'http:' || window.location.protocol === 'https:')){" +
                    "    var sep = href.indexOf('?') === -1 ? '?' : '&';" +
                    "    var pingUrl = href.split('#')[0] + sep + '_ka=' + (new Date()).getTime();" +
                    "    var xhrGen = new XMLHttpRequest();" +
                    "    xhrGen.open('HEAD', pingUrl, true);" +
                    "    xhrGen.withCredentials = true;" +
                    "    xhrGen.send(null);" +
                    "  }" +
                    "}catch(e){}" +
                    "})();";
                targetBrowser.Document.InvokeScript("eval", new object[] { script });
                return true;
            }
            catch
            {
            }
            return false;
        }

        private void BtnKeepAlive_Click(object sender, EventArgs e)
        {
            isKeepAliveEnabled = !isKeepAliveEnabled;
            if (isKeepAliveEnabled)
            {
                btnKeepAlive.Text = "⚡ 防超时: 开";
                btnKeepAlive.ForeColor = Color.FromArgb(16, 128, 64);
                lblKeepAlive.Text = "⚡ 防超时: 激活";
                keepAliveTimer.Start();
                SessionGuard.Start(config);
                SendKeepAlive();
            }
            else
            {
                btnKeepAlive.Text = "⚡ 防超时: 关";
                btnKeepAlive.ForeColor = Color.FromArgb(120, 120, 120);
                lblKeepAlive.Text = "⚡ 防超时: 已关闭";
                if (pnlSessionAlert != null) pnlSessionAlert.Visible = false;
                keepAliveTimer.Stop();
                SessionGuard.Stop();
            }
        }

        #endregion

        #region Keyboard Shortcuts

        private void MainForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.T)
            {
                CreateNewTab("新页签", config.HomeUrl, true);
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.W)
            {
                if (tabControl.SelectedTab != null)
                {
                    CloseTab(tabControl.SelectedTab, true);
                }
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.F5)
            {
                RefreshBrowserSafely(GetCurrentBrowser());
                e.Handled = true;
            }
            else if (e.Alt && e.KeyCode == Keys.Left)
            {
                ExtendedWebBrowser b = GetCurrentBrowser();
                if (b != null && b.CanGoBack) b.GoBack();
                e.Handled = true;
            }
            else if (e.Alt && e.KeyCode == Keys.Right)
            {
                ExtendedWebBrowser b = GetCurrentBrowser();
                if (b != null && b.CanGoForward) b.GoForward();
                e.Handled = true;
            }
            else if (e.Control && (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add))
            {
                ChangeZoom(10);
                e.Handled = true;
            }
            else if (e.Control && (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract))
            {
                ChangeZoom(-10);
                e.Handled = true;
            }
            else if (e.Control && (e.KeyCode == Keys.D0 || e.KeyCode == Keys.NumPad0))
            {
                SetZoom(100);
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.L)
            {
                txtUrl.Focus();
                txtUrl.SelectAll();
                e.Handled = true;
            }
        }

        #endregion

        #region Form Lifecycle & Protection

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            NativeMethods.Log("FormClosing", string.Format("OnFormClosing called, CloseReason: {0}", e.CloseReason));

            // Block external / COM / MSHTML initiated closures (e.g. CloseReason.None)
            if (e.CloseReason == CloseReason.None)
            {
                e.Cancel = true;
                NativeMethods.Log("FormClosing", "BLOCKED unexpected external CloseReason.None from closing MainForm.");
                return;
            }

            if (e.CloseReason == CloseReason.UserClosing)
            {
                bool isUserScClose = (DateTime.Now - lastUserScCloseTime).TotalSeconds < 5.0;
                bool hasActiveForms = SessionGuard.HasActiveFormsWindow();
                bool hasEbs = hasActiveForms;

                if (!hasEbs)
                {
                    foreach (TabPage p in tabControl.TabPages)
                    {
                        ExtendedWebBrowser eb = p.Tag as ExtendedWebBrowser;
                        if (eb != null)
                        {
                            string u = (eb.Url != null) ? eb.Url.ToString() : "";
                            string t = eb.DocumentTitle ?? "";
                            if (u.IndexOf("/OA_HTML/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                u.IndexOf("frmservlet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                t.IndexOf("Oracle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                t.IndexOf("EBS", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                hasEbs = true;
                                break;
                            }
                        }
                    }
                }

                // If WM_CLOSE arrived without WM_SYSCOMMAND(SC_CLOSE) while the screen is locked, block it outright
                if (!isUserScClose && NativeMethods.IsDesktopLocked())
                {
                    e.Cancel = true;
                    NativeMethods.Log("FormClosing", "BLOCKED unsolicited WM_CLOSE while desktop is locked.");
                    return;
                }

                if (hasEbs)
                {
                    DialogResult dr = MessageBox.Show(
                        "当前正在运行 Oracle EBS 业务或 Java 表单窗口，退出工作台将导致表单立即断开并可能丢失未保存数据！\r\n\r\n确定要退出吗？",
                        "退出确认",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2);
                    if (dr != DialogResult.Yes)
                    {
                        lastUserScCloseTime = DateTime.MinValue;
                        e.Cancel = true;
                        return;
                    }
                }
                else if (!isUserScClose)
                {
                    // Guard against unsolicited programmatic WM_CLOSE from ActiveX/scripts even when only Portal is open
                    NativeMethods.Log("FormClosing", "WM_CLOSE received without prior SC_CLOSE; prompting user confirmation.");
                    DialogResult dr = MessageBox.Show(
                        "收到外部或非标题栏触发的关闭请求，确定要退出 EBS 专用工作台吗？",
                        "防意外退出确认",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2);
                    if (dr != DialogResult.Yes)
                    {
                        e.Cancel = true;
                        return;
                    }
                }
            }

            // Legitimate exit allowed
            try
            {
                if (keepAliveTimer != null) { keepAliveTimer.Stop(); keepAliveTimer.Dispose(); keepAliveTimer = null; }
                SessionGuard.Stop();
                NativeMethods.RestoreSleep();
                if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); trayIcon = null; }
                KeepAliveService.DisposeHiddenBrowser();
            }
            catch {}
            NativeMethods.RestoreExitProcessHook();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && boldTabFont != null)
            {
                boldTabFont.Dispose();
                boldTabFont = null;
            }
            base.Dispose(disposing);
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_CLOSE = 0x0010;
            const int WM_SYSCOMMAND = 0x0112;
            const int SC_CLOSE = 0xF060;

            if (m.Msg == WM_SYSCOMMAND && ((int)m.WParam.ToInt64() & 0xFFF0) == SC_CLOSE)
            {
                lastUserScCloseTime = DateTime.Now;
            }
            else if (m.Msg == WM_CLOSE)
            {
                bool hasScClose = (DateTime.Now - lastUserScCloseTime).TotalSeconds < 5.0;
                NativeMethods.Log("WndProc", "WM_CLOSE message received. viaSysCommand=" + hasScClose);
            }
            base.WndProc(ref m);
        }

        #endregion
    }
}
