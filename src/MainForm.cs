using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Dnfclf
{
    public sealed class MainForm : Form
    {
        private const string AppVersion = "1.0.2";
        private static readonly Color CanvasColor = Color.FromArgb(244, 247, 251);
        private static readonly Color CardColor = Color.White;
        private static readonly Color TextColor = Color.FromArgb(28, 38, 58);
        private static readonly Color MutedColor = Color.FromArgb(101, 115, 140);
        private static readonly Color AccentColor = Color.FromArgb(25, 154, 177);
        private static readonly Color HeaderColor = Color.FromArgb(20, 29, 47);

        private readonly AppSettings settings;
        private readonly RepeaterEngine repeater;
        private readonly DpsBackendClient dpsBackend;
        private readonly System.Windows.Forms.Timer dpsTimer;
        private readonly System.Windows.Forms.Timer jobTimer;
        private readonly System.Windows.Forms.Timer overlayVisibilityTimer;
        private readonly System.Windows.Forms.Timer hotkeyCaptureTimer;
        private readonly System.Windows.Forms.Timer hotkeyFeedbackTimer;
        private int hotkeyCaptureSecondsLeft;
        private string hotkeyPendingText;
        private readonly CurrentJobReader jobReader;
        private readonly DpsOverlayForm overlay;
        private readonly StatusToastForm statusToast;
        private bool uiInitialized;
        private enum HotkeyCaptureTarget
        {
            None,
            Repeater,
            Dps
        }

        private sealed class HotkeyBinding
        {
            public readonly KeySpec Key;
            public readonly int Modifiers;

            public HotkeyBinding(KeySpec key, int modifiers)
            {
                Key = key;
                Modifiers = modifiers;
            }
        }

        private KeySpec dpsHotkey;
        private int dpsHotkeyModifiers;
        private volatile HotkeyBinding dpsHotkeySnapshot;
        private KeySpec repeaterHotkey;
        private int repeaterHotkeyModifiers;
        private volatile HotkeyBinding repeaterHotkeySnapshot;
        private volatile HotkeyCaptureTarget capturingHotkeyTarget;
        private readonly Font dropdownBoldFont;
        private readonly Font dropdownNormalFont;
        private string lastPlayerTableSignature = string.Empty;
        private string lastOverlaySignature = string.Empty;
        private IntPtr cachedGameHwnd;
        private int cachedGameHwndPid;
        private readonly Icon applicationIcon;
        private readonly NotifyIcon trayIcon;
        private readonly ContextMenuStrip trayMenu;
        private readonly BindingEditMessageFilter bindingEditFilter;

        private Label headerDpsStatus;
        private Label headerRepeaterStatus;
        private Label lblDps;
        private Label lblTracked;
        private Label lblTotal;
        private Label lblElapsed;
        private Label lblDpsStatus;
        private Label lblRepeaterState;
        private Label lblInputSource;
        private Panel dpsStatusDot;
        private Button btnResetDps;
        private Button btnToggleDps;
        private CheckBox chkOverlay;
        private CheckBox chkRepeaterEnabled;
        private Button btnRepeaterHotkey;
        private Button btnDpsHotkey;
        private DataGridView gridPlayers;
        private DataGridView gridBindings;
        private Button btnAddBinding;
        private Button btnRemoveBinding;
        private ToolStripStatusLabel stripAdmin;
        private ToolStripStatusLabel stripBackend;
        private ToolStripStatusLabel stripRepeater;

        private DpsState currentState;
        private volatile CurrentCharacterSnapshot currentCharacter = new CurrentCharacterSnapshot();
        private int jobPolling;
        private int polling;
        private bool loadingUi;
        private int backendStarting;
        private int dpsEnabled = 1;
        private int dpsTransitioning;
        private int dpsHotkeyDown;
        private int repeaterHotkeyDown;
        private bool exitConfirmed;
        private bool closePromptOpen;
        private bool cleanedUp;
        private bool hiddenToTray;
        private bool committingBindingEdit;

        private const uint GW_HWNDPREV = 3;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int DWMWA_CLOAKED = 14;

        [StructLayout(LayoutKind.Sequential)]
        private struct WINRECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private delegate bool EnumOverlayWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumOverlayWindowsProc callback, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out WINRECT lpRect);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        public MainForm()
        {
            settings = new AppSettings();
            KeySpec configuredHotkey = null;
            KeyCatalog.TryGet(settings.Current.DpsHotkeyKeyCode, out configuredHotkey);
            dpsHotkey = configuredHotkey ??
                KeyCatalog.GetOrDefault(AppSettings.DefaultDpsHotkeyCode);
            dpsHotkeyModifiers = settings.Current.DpsHotkeyModifiers;
            dpsHotkeySnapshot = new HotkeyBinding(dpsHotkey, dpsHotkeyModifiers);
            repeaterHotkey = KeyCatalog.GetOrDefault(
                settings.Current.RepeaterHotkeyKeyCode);
            repeaterHotkeyModifiers = settings.Current.RepeaterHotkeyModifiers;
            repeaterHotkeySnapshot = new HotkeyBinding(repeaterHotkey, repeaterHotkeyModifiers);
            dropdownBoldFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            dropdownNormalFont = new Font("Microsoft YaHei UI", 9f);
            repeater = new RepeaterEngine();
            dpsBackend = new DpsBackendClient();
            overlay = new DpsOverlayForm();
            statusToast = new StatusToastForm();
            trayMenu = new ContextMenuStrip();
            applicationIcon = LoadApplicationIcon();
            Icon = applicationIcon;
            ToolStripMenuItem showTrayItem = new ToolStripMenuItem("显示主界面");
            showTrayItem.Click += OnTrayShow;
            ToolStripMenuItem exitTrayItem = new ToolStripMenuItem("退出软件");
            exitTrayItem.Click += OnTrayExit;
            trayMenu.Items.Add(showTrayItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(exitTrayItem);
            trayIcon = new NotifyIcon();
            trayIcon.Icon = applicationIcon;
            trayIcon.Text = "团团DNFC工具箱";
            trayIcon.ContextMenuStrip = trayMenu;
            trayIcon.DoubleClick += OnTrayShow;
            trayIcon.Visible = false;
            dpsTimer = new System.Windows.Forms.Timer();
            jobTimer = new System.Windows.Forms.Timer();
            overlayVisibilityTimer = new System.Windows.Forms.Timer();
            hotkeyCaptureTimer = new System.Windows.Forms.Timer();
            hotkeyFeedbackTimer = new System.Windows.Forms.Timer();
            jobReader = new CurrentJobReader();
            currentState = DpsState.Offline("正在启动 DPS 采集…");

            Font = new Font("Microsoft YaHei UI", 9f);
            Text = "团团DNFC工具箱";
            BackColor = CanvasColor;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1040, 740);
            MinimumSize = new Size(900, 650);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            KeyPreview = true;

            BuildUi();
            loadingUi = true;
            chkOverlay.Checked = settings.Current.OverlayEnabled;
            chkRepeaterEnabled.Checked = settings.Current.Enabled;
            loadingUi = false;
            UpdateDpsControls();

            repeater.SafetyDisabled += OnRepeaterSafetyDisabled;
            repeater.PhysicalKeyChanged += OnGlobalPhysicalKey;
            repeater.Initialize();
            repeater.UpdateBindings(settings.Current.Bindings);
            dpsBackend.CacheProgress += OnDpsCacheProgress;
            LoadBindingGrid();
            ApplyDpsState(currentState);
            ApplyRepeaterEnabled(settings.Current.Enabled);
            uiInitialized = true;

            dpsTimer.Interval = 350;
            dpsTimer.Tick += OnDpsTimerTick;
            jobTimer.Interval = 1000;
            jobTimer.Tick += OnJobTimerTick;
            overlayVisibilityTimer.Interval = 150;
            overlayVisibilityTimer.Tick += OnOverlayVisibilityTimerTick;
            hotkeyCaptureTimer.Interval = 1000;
            hotkeyCaptureTimer.Tick += OnHotkeyCaptureTimerTick;
            hotkeyFeedbackTimer.Interval = 1500;
            hotkeyFeedbackTimer.Tick += OnHotkeyFeedbackTimerTick;
            Shown += OnFormShown;
            FormClosing += OnFormClosing;
            bindingEditFilter = new BindingEditMessageFilter(this);
            Application.AddMessageFilter(bindingEditFilter);
        }

        private void BuildUi()
        {
            SuspendLayout();
            Controls.Add(BuildTabs());
            Controls.Add(BuildHeader());
            Controls.Add(BuildStatusStrip());
            ResumeLayout(true);
        }

        private Control BuildHeader()
        {
            TableLayoutPanel header = new TableLayoutPanel();
            header.Dock = DockStyle.Top;
            header.Height = 76;
            header.BackColor = HeaderColor;
            header.Padding = new Padding(24, 0, 24, 0);
            header.ColumnCount = 5;
            header.RowCount = 1;
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label title = new Label();
            title.Text = "团团DNFC工具箱";
            title.Font = new Font("Microsoft YaHei UI", 19f, FontStyle.Bold);
            title.ForeColor = Color.White;
            title.AutoSize = true;
            title.Anchor = AnchorStyles.Left;
            title.Margin = new Padding(0);
            header.Controls.Add(title, 0, 0);

            headerDpsStatus = new Label();
            headerDpsStatus.Text = "DPS：启动中";
            headerDpsStatus.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            headerDpsStatus.ForeColor = Color.FromArgb(247, 202, 117);
            headerDpsStatus.AutoSize = true;
            headerDpsStatus.Anchor = AnchorStyles.Right;
            headerDpsStatus.Margin = new Padding(0);
            headerDpsStatus.Padding = new Padding(6, 2, 6, 2);
            header.Controls.Add(headerDpsStatus, 2, 0);

            Panel divider = new Panel();
            divider.Width = 1;
            divider.Height = 16;
            divider.BackColor = Color.FromArgb(62, 76, 102);
            divider.Anchor = AnchorStyles.None;
            divider.Margin = new Padding(14, 0, 14, 0);
            header.Controls.Add(divider, 3, 0);

            headerRepeaterStatus = new Label();
            headerRepeaterStatus.Text = "连发：启动中";
            headerRepeaterStatus.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            headerRepeaterStatus.ForeColor = Color.FromArgb(157, 173, 201);
            headerRepeaterStatus.AutoSize = true;
            headerRepeaterStatus.Anchor = AnchorStyles.Right;
            headerRepeaterStatus.Margin = new Padding(0);
            headerRepeaterStatus.Padding = new Padding(6, 2, 6, 2);
            header.Controls.Add(headerRepeaterStatus, 4, 0);
            return header;
        }

        private Control BuildStatusStrip()
        {
            StatusStrip strip = new StatusStrip();
            strip.Dock = DockStyle.Bottom;
            strip.SizingGrip = false;
            strip.BackColor = Color.White;
            strip.Padding = new Padding(12, 0, 12, 0);
            stripAdmin = new ToolStripStatusLabel("管理员模式");
            stripBackend = new ToolStripStatusLabel("DPS：启动中");
            stripBackend.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            stripRepeater = new ToolStripStatusLabel("连发：关闭");
            stripRepeater.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            strip.Items.Add(stripAdmin);
            strip.Items.Add(new ToolStripSeparator());
            strip.Items.Add(stripBackend);
            strip.Items.Add(new ToolStripSeparator());
            strip.Items.Add(stripRepeater);
            ToolStripStatusLabel stripSpacer = new ToolStripStatusLabel();
            stripSpacer.Spring = true;
            strip.Items.Add(stripSpacer);

            ToolStripStatusLabel stripAbout = new ToolStripStatusLabel("关于 / 免责声明");
            stripAbout.IsLink = true;
            stripAbout.LinkColor = Color.FromArgb(25, 154, 177);
            stripAbout.ActiveLinkColor = Color.FromArgb(18, 120, 140);
            stripAbout.VisitedLinkColor = Color.FromArgb(25, 154, 177);
            stripAbout.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            stripAbout.Click += OnAboutClick;
            strip.Items.Add(stripAbout);

            strip.Items.Add(new ToolStripSeparator());

            ToolStripStatusLabel stripVersion = new ToolStripStatusLabel("版本 " + AppVersion);
            stripVersion.ForeColor = Color.Black;
            stripVersion.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            stripVersion.Click += OnAboutClick;
            strip.Items.Add(stripVersion);
            return strip;
        }

        private void OnAboutClick(object sender, EventArgs e)
        {
            using (AboutDialog dialog = new AboutDialog(AppVersion))
            {
                dialog.ShowDialog(this);
            }
        }

        private Control BuildTabs()
        {
            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Font = new Font("Microsoft YaHei UI", 10f);
            tabs.Padding = new Point(20, 7);
            tabs.Appearance = TabAppearance.Normal;

            TabPage dpsPage = new TabPage("实时 DPS");
            dpsPage.BackColor = CanvasColor;
            dpsPage.Padding = new Padding(10);
            dpsPage.Controls.Add(BuildDpsPage());
            tabs.TabPages.Add(dpsPage);

            TabPage repeaterPage = new TabPage("连发设置");
            repeaterPage.BackColor = CanvasColor;
            repeaterPage.Padding = new Padding(10);
            repeaterPage.Controls.Add(BuildRepeaterPage());
            tabs.TabPages.Add(repeaterPage);
            return tabs;
        }

        private Control BuildDpsPage()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.Padding = new Padding(4, 8, 4, 4);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 132f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            TableLayoutPanel cards = new TableLayoutPanel();
            cards.Dock = DockStyle.Fill;
            cards.ColumnCount = 4;
            cards.RowCount = 1;
            cards.Margin = new Padding(0);
            for (int i = 0; i < 4; i++)
                cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            cards.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            cards.Controls.Add(CreateMetricCard("全队实时 DPS", out lblDps, AccentColor), 0, 0);
            cards.Controls.Add(CreateMetricCard("追踪伤害", out lblTracked, Color.FromArgb(239, 143, 61)), 1, 0);
            cards.Controls.Add(CreateMetricCard("全队累计伤害", out lblTotal, Color.FromArgb(120, 93, 224)), 2, 0);
            cards.Controls.Add(CreateMetricCard("有效战斗时间", out lblElapsed, Color.FromArgb(50, 151, 111)), 3, 0);
            root.Controls.Add(cards, 0, 0);

            Panel actionBar = new Panel();
            actionBar.Dock = DockStyle.Fill;
            actionBar.BackColor = Color.White;
            actionBar.Margin = new Padding(6, 6, 6, 6);

            dpsStatusDot = new Panel();
            dpsStatusDot.Size = new Size(10, 10);
            dpsStatusDot.Location = new Point(18, 19);
            dpsStatusDot.BackColor = Color.FromArgb(230, 155, 50);
            actionBar.Controls.Add(dpsStatusDot);

            lblDpsStatus = new Label();
            lblDpsStatus.Text = "正在启动 DPS 采集…";
            lblDpsStatus.ForeColor = TextColor;
            lblDpsStatus.Dock = DockStyle.Fill;
            lblDpsStatus.Padding = new Padding(34, 0, 0, 0);
            lblDpsStatus.TextAlign = ContentAlignment.MiddleLeft;
            actionBar.Controls.Add(lblDpsStatus);

            FlowLayoutPanel actions = new FlowLayoutPanel();
            actions.Dock = DockStyle.Right;
            actions.AutoSize = true;
            actions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            actions.FlowDirection = FlowDirection.RightToLeft;
            actions.WrapContents = false;
            actions.Padding = new Padding(0, 7, 10, 7);
            actions.BackColor = Color.White;

            btnResetDps = CreateToolButton("重置统计");
            btnResetDps.Click += OnResetDps;
            actions.Controls.Add(btnResetDps);

            btnToggleDps = CreateToolButton("关闭 DPS");
            btnToggleDps.AutoSize = false;
            btnToggleDps.Width = 104;
            btnToggleDps.Height = 32;
            btnToggleDps.Click += OnToggleDpsClick;
            actions.Controls.Add(btnToggleDps);

            chkOverlay = new CheckBox();
            chkOverlay.Text = "显示悬浮窗";
            chkOverlay.AutoSize = true;
            chkOverlay.ForeColor = TextColor;
            chkOverlay.Margin = new Padding(12, 7, 6, 0);
            chkOverlay.CheckedChanged += OnOverlayChanged;
            actions.Controls.Add(chkOverlay);
            actionBar.Controls.Add(actions);
            actionBar.Controls.SetChildIndex(actions, 0);
            root.Controls.Add(actionBar, 0, 1);

            root.Controls.Add(
                CreateHotkeyBar(
                    "开启/关闭热键（支持组合键）",
                    out btnDpsHotkey,
                    FormatDpsHotkey(),
                    OnDpsHotkeyButtonClick),
                0, 2);

            gridPlayers = CreatePlayersGrid();
            root.Controls.Add(gridPlayers, 0, 3);
            return root;
        }

        private Panel CreateHotkeyBar(
            string labelText,
            out Button button,
            string initialText,
            EventHandler onClick)
        {
            Panel hotkeyBar = new Panel();
            hotkeyBar.Dock = DockStyle.Fill;
            hotkeyBar.BackColor = Color.White;
            hotkeyBar.Margin = new Padding(6, 0, 6, 8);
            hotkeyBar.Padding = new Padding(20, 0, 18, 0);

            Label lblHotkeyTitle = new Label();
            lblHotkeyTitle.Text = labelText;
            lblHotkeyTitle.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            lblHotkeyTitle.ForeColor = TextColor;
            lblHotkeyTitle.AutoSize = true;
            lblHotkeyTitle.Location = new Point(20, 13);
            hotkeyBar.Controls.Add(lblHotkeyTitle);

            TableLayoutPanel hotkeyRight = new TableLayoutPanel();
            hotkeyRight.Dock = DockStyle.Right;
            hotkeyRight.AutoSize = true;
            hotkeyRight.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            hotkeyRight.ColumnCount = 2;
            hotkeyRight.RowCount = 1;
            hotkeyRight.Padding = new Padding(0, 7, 0, 7);
            hotkeyRight.Margin = Padding.Empty;
            hotkeyRight.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            hotkeyRight.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 196f));
            hotkeyRight.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label lblHotkeyHint = new Label();
            lblHotkeyHint.Text = "点击可自定义按键";
            lblHotkeyHint.AutoSize = true;
            lblHotkeyHint.Anchor = AnchorStyles.Right;
            lblHotkeyHint.Font = new Font("Microsoft YaHei UI", 8.5f);
            lblHotkeyHint.ForeColor = MutedColor;
            lblHotkeyHint.Margin = new Padding(0, 0, 10, 0);

            button = new Button();
            button.Dock = DockStyle.Fill;
            button.Margin = Padding.Empty;
            button.FlatStyle = FlatStyle.Flat;
            button.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            button.Cursor = Cursors.Hand;
            button.TabStop = false;
            button.Click += onClick;
            ApplyHotkeyButtonIdleStyle(button, initialText);
            hotkeyRight.Controls.Add(lblHotkeyHint, 0, 0);
            hotkeyRight.Controls.Add(button, 1, 0);
            hotkeyBar.Controls.Add(hotkeyRight);
            return hotkeyBar;
        }

        private Panel CreateMetricCard(string caption, out Label valueLabel, Color accent)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = CardColor;
            card.Margin = new Padding(6, 0, 6, 4);

            Panel stripe = new Panel();
            stripe.BackColor = accent;
            stripe.Dock = DockStyle.Left;
            stripe.Width = 4;
            card.Controls.Add(stripe);

            Label title = new Label();
            title.Text = caption;
            title.ForeColor = MutedColor;
            title.Font = new Font("Microsoft YaHei UI", 8.5f);
            title.AutoSize = true;
            title.Location = new Point(16, 17);
            card.Controls.Add(title);

            valueLabel = new Label();
            valueLabel.Text = "0";
            valueLabel.ForeColor = TextColor;
            valueLabel.Font = new Font("Segoe UI", 19f, FontStyle.Bold);
            valueLabel.AutoEllipsis = true;
            valueLabel.AutoSize = false;
            valueLabel.Location = new Point(16, 46);
            valueLabel.Size = new Size(Math.Max(100, card.Width - 28), 55);
            valueLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            valueLabel.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(valueLabel);
            return card;
        }

        private DataGridView CreatePlayersGrid()
        {
            DataGridView grid = new DataGridView();
            StyleGrid(grid);
            grid.Dock = DockStyle.Fill;
            grid.Margin = new Padding(6, 0, 6, 4);
            grid.AutoGenerateColumns = false;
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.Columns.Add(CreateTextColumn("rank", "#", 48, DataGridViewContentAlignment.MiddleCenter));
            DataGridViewTextBoxColumn name = CreateTextColumn(
                "name", "玩家", 180, DataGridViewContentAlignment.MiddleCenter);
            name.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            name.MinimumWidth = 160;
            grid.Columns.Add(name);
            grid.Columns.Add(CreateTextColumn("damage", "累计伤害", 128, DataGridViewContentAlignment.MiddleCenter));
            grid.Columns.Add(CreateTextColumn("share", "伤害占比", 86, DataGridViewContentAlignment.MiddleCenter));
            grid.Columns.Add(CreateTextColumn("maxHit", "最高单次", 110, DataGridViewContentAlignment.MiddleCenter));
            grid.Columns.Add(CreateTextColumn("combo", "最高连击", 86, DataGridViewContentAlignment.MiddleCenter));
            grid.Columns.Add(CreateTextColumn("kills", "击杀", 68, DataGridViewContentAlignment.MiddleCenter));
            grid.Columns.Add(CreateTextColumn("self", "本机", 58, DataGridViewContentAlignment.MiddleCenter));
            foreach (DataGridViewColumn col in grid.Columns)
                col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            return grid;
        }

        private Control BuildRepeaterPage()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.Padding = new Padding(4, 8, 4, 4);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Panel controlBar = new Panel();
            controlBar.Dock = DockStyle.Fill;
            controlBar.BackColor = Color.White;
            controlBar.Margin = new Padding(6, 0, 6, 8);
            chkRepeaterEnabled = new CheckBox();
            chkRepeaterEnabled.Text = BuildRepeaterToggleText();
            chkRepeaterEnabled.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            chkRepeaterEnabled.ForeColor = TextColor;
            chkRepeaterEnabled.AutoSize = true;
            chkRepeaterEnabled.Location = new Point(20, 14);
            chkRepeaterEnabled.CheckedChanged += OnRepeaterEnabledChanged;
            controlBar.Controls.Add(chkRepeaterEnabled);
            lblInputSource = new Label();
            lblInputSource.Text = "输入监听：初始化中";
            lblInputSource.ForeColor = MutedColor;
            lblInputSource.TextAlign = ContentAlignment.MiddleRight;
            lblInputSource.Dock = DockStyle.Right;
            lblInputSource.Width = 390;
            lblInputSource.Padding = new Padding(0, 0, 18, 0);
            controlBar.Controls.Add(lblInputSource);
            root.Controls.Add(controlBar, 0, 0);

            root.Controls.Add(
                CreateHotkeyBar(
                    "开启/关闭热键（支持组合键）",
                    out btnRepeaterHotkey,
                    FormatRepeaterHotkey(),
                    OnRepeaterHotkeyButtonClick),
                0, 1);

            Panel editor = new Panel();
            editor.Dock = DockStyle.Fill;
            editor.BackColor = Color.White;
            editor.Margin = new Padding(6, 0, 6, 4);
            editor.Padding = new Padding(14);

            lblRepeaterState = new Label();
            lblRepeaterState.Dock = DockStyle.Top;
            lblRepeaterState.Height = 34;
            lblRepeaterState.ForeColor = MutedColor;
            lblRepeaterState.Text = "键位与间隔（1–1000 ms）";
            lblRepeaterState.TextAlign = ContentAlignment.MiddleLeft;
            editor.Controls.Add(lblRepeaterState);

            Panel buttons = new Panel();
            buttons.Dock = DockStyle.Right;
            buttons.Width = 148;
            buttons.Padding = new Padding(14, 42, 0, 0);
            btnAddBinding = CreateToolButton("添加按键");
            btnAddBinding.Dock = DockStyle.Top;
            btnAddBinding.Click += OnAddBinding;
            btnRemoveBinding = CreateToolButton("移除所选");
            btnRemoveBinding.Dock = DockStyle.Top;
            btnRemoveBinding.Margin = new Padding(0, 8, 0, 0);
            btnRemoveBinding.Click += OnRemoveBinding;
            Panel removeHost = new Panel();
            removeHost.Dock = DockStyle.Top;
            removeHost.Height = 44;
            removeHost.Padding = new Padding(0, 8, 0, 0);
            btnRemoveBinding.Dock = DockStyle.Fill;
            removeHost.Controls.Add(btnRemoveBinding);
            buttons.Controls.Add(removeHost);
            buttons.Controls.Add(btnAddBinding);
            editor.Controls.Add(buttons);

            gridBindings = new DataGridView();
            StyleGrid(gridBindings);
            gridBindings.Dock = DockStyle.Fill;
            gridBindings.MultiSelect = false;
            gridBindings.EditMode = DataGridViewEditMode.EditOnEnter;
            DataGridViewTextBoxColumn keyColumn = CreateTextColumn(
                "key", "物理按键", 160, DataGridViewContentAlignment.MiddleCenter);
            keyColumn.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            gridBindings.Columns.Add(keyColumn);
            DataGridViewTextBoxColumn intervalColumn = CreateTextColumn(
                "interval", "连发间隔（ms）", 180, DataGridViewContentAlignment.MiddleCenter);
            intervalColumn.MinimumWidth = 140;
            intervalColumn.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            gridBindings.Columns.Add(intervalColumn);
            DataGridViewTextBoxColumn jobsColumn = CreateTextColumn(
                "jobs", "适用职业", 260, DataGridViewContentAlignment.MiddleCenter);
            jobsColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            jobsColumn.MinimumWidth = 180;
            jobsColumn.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            gridBindings.Columns.Add(jobsColumn);
            gridBindings.ReadOnly = false;
            gridBindings.Columns[0].ReadOnly = true;
            gridBindings.Columns[1].ReadOnly = false;
            gridBindings.Columns[2].ReadOnly = true;
            gridBindings.CellEndEdit += OnBindingCellEndEdit;
            gridBindings.CellClick += OnBindingCellClick;
            gridBindings.EditingControlShowing += OnBindingEditingControlShowing;
            editor.Controls.Add(gridBindings);
            editor.Controls.SetChildIndex(gridBindings, 0);

            Panel tips = new Panel();
            tips.Dock = DockStyle.Bottom;
            tips.Height = 36;
            tips.Padding = new Padding(0, 10, 0, 0);
            Label tip = new Label();
            tip.Dock = DockStyle.Fill;
            tip.ForeColor = MutedColor;
            tip.Text = "连发间隔设置值1-1000ms";
            tips.Controls.Add(tip);
            editor.Controls.Add(tips);

            root.Controls.Add(editor, 0, 2);
            return root;
        }

        private static DataGridViewTextBoxColumn CreateTextColumn(
            string name, string header, int width, DataGridViewContentAlignment alignment)
        {
            DataGridViewTextBoxColumn column = new DataGridViewTextBoxColumn();
            column.Name = name;
            column.HeaderText = header;
            column.Width = width;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            column.DefaultCellStyle.Alignment = alignment;
            return column;
        }

        private static void StyleGrid(DataGridView grid)
        {
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 240, 247);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(70, 84, 110);
            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(235, 240, 247);
            grid.ColumnHeadersHeight = 38;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.DefaultCellStyle.BackColor = Color.White;
            grid.DefaultCellStyle.ForeColor = TextColor;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(218, 239, 244);
            grid.DefaultCellStyle.SelectionForeColor = TextColor;
            grid.DefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9f);
            grid.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
            grid.EnableHeadersVisualStyles = false;
            grid.GridColor = Color.FromArgb(229, 234, 242);
            grid.MultiSelect = false;
            grid.ReadOnly = true;
            grid.RowHeadersVisible = false;
            grid.RowTemplate.Height = 36;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.ShowCellToolTips = true;
        }

        private static Button CreateToolButton(string text)
        {
            Button button = new Button();
            button.Text = text;
            button.AutoSize = false;
            button.Width = 112;
            button.Height = 32;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.FromArgb(192, 202, 218);
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(232, 242, 248);
            button.BackColor = Color.FromArgb(248, 250, 253);
            button.ForeColor = TextColor;
            button.Cursor = Cursors.Hand;
            return button;
        }

        private void OnFormShown(object sender, EventArgs e)
        {
            overlay.UpdateState(currentState);
            UpdateOverlayVisibility(currentState);
            dpsTimer.Start();
            jobTimer.Start();
            StartBackendEnsure();
            PollCurrentJob();
        }

        private void OnJobTimerTick(object sender, EventArgs e)
        {
            PollCurrentJob();
        }

        private void PollCurrentJob()
        {
            if (Interlocked.Exchange(ref jobPolling, 1) != 0)
                return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                CurrentCharacterSnapshot snapshot = null;
                try
                {
                    snapshot = jobReader.ReadCurrent();
                }
                catch
                {
                    snapshot = new CurrentCharacterSnapshot();
                }
                Interlocked.Exchange(ref jobPolling, 0);
                if (snapshot == null)
                    snapshot = new CurrentCharacterSnapshot();

                repeater.SetCurrentJob(snapshot.Valid ? snapshot.JobId : -1);

                bool changed = currentCharacter == null ||
                    currentCharacter.Valid != snapshot.Valid ||
                    currentCharacter.JobId != snapshot.JobId ||
                    currentCharacter.GrowType != snapshot.GrowType ||
                    !string.Equals(currentCharacter.Name, snapshot.Name, StringComparison.Ordinal);
                if (changed)
                {
                    currentCharacter = snapshot;
                    PostUi(delegate
                    {
                        UpdateRepeaterSummary();
                        ApplyDpsState(currentState);
                    });
                }
            });
        }

        private void StartBackendEnsure()
        {
            if (!IsDpsEnabled())
                return;
            if (Interlocked.Exchange(ref backendStarting, 1) != 0)
                return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (!IsDpsEnabled())
                {
                    Interlocked.Exchange(ref backendStarting, 0);
                    return;
                }
                string error;
                bool started = dpsBackend.EnsureStarted(out error);
                bool waitingForGame = dpsBackend.LastWaitingForGame;
                Interlocked.Exchange(ref backendStarting, 0);
                if (!IsDpsEnabled())
                    return;
                if (!started && !string.IsNullOrEmpty(error))
                {
                    PostUi(delegate
                    {
                        if (currentState == null || !currentState.ok)
                            ApplyDpsState(waitingForGame
                                ? DpsState.Waiting(error) : DpsState.Offline(error));
                    });
                }
            });
        }

        private void OnDpsTimerTick(object sender, EventArgs e)
        {
            if (!IsDpsEnabled())
                return;
            if (Interlocked.Exchange(ref polling, 1) != 0)
                return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (!IsDpsEnabled())
                {
                    Interlocked.Exchange(ref polling, 0);
                    return;
                }
                DpsState nextState = null;
                string error = string.Empty;
                bool got = dpsBackend.TryGetState(750, out nextState, out error);
                if (!IsDpsEnabled())
                {
                    Interlocked.Exchange(ref polling, 0);
                    return;
                }
                if (!got || nextState == null || !nextState.ok)
                {
                    string launchError;
                    bool started = dpsBackend.EnsureStarted(out launchError);
                    bool waitingForGame = dpsBackend.LastWaitingForGame;
                    if (!string.IsNullOrEmpty(launchError))
                        error = launchError;
                    if (got && started)
                    {
                        DpsState refreshed;
                        string refreshError;
                        if (dpsBackend.TryGetState(250, out refreshed, out refreshError))
                            nextState = refreshed;
                        else
                            nextState = DpsState.Offline("正在启动 DPS 读取后端…");
                    }
                    else if (!started)
                    {
                        nextState = waitingForGame
                            ? DpsState.Waiting(string.IsNullOrEmpty(error)
                                ? "未检测到 DNFC，启动游戏后会自动连接" : error)
                            : DpsState.Offline(string.IsNullOrEmpty(error)
                                ? "正在启动 DPS 采集…" : error);
                    }
                    else
                    {
                        nextState = DpsState.Offline("正在启动 DPS 读取后端…");
                    }
                }
                Interlocked.Exchange(ref polling, 0);
                if (!IsDpsEnabled())
                    return;
                DpsState captured = nextState;
                PostUi(delegate { ApplyDpsState(captured); });
            });
        }

        private void OnDpsCacheProgress(string progress)
        {
            if (!IsDpsEnabled() || string.IsNullOrWhiteSpace(progress))
                return;
            PostUi(delegate
            {
                if (!IsDpsEnabled())
                    return;
                if (currentState != null && currentState.ok)
                    return;
                dpsStatusDot.Visible = true;
                dpsStatusDot.BackColor = Color.FromArgb(230, 155, 50);
                lblDpsStatus.Text = progress;
                ApplyHeaderStatus(headerDpsStatus, "DPS：定位中", Color.FromArgb(247, 202, 117));
                stripBackend.Text = "DPS：准备类型缓存";
                stripBackend.ForeColor = Color.FromArgb(180, 110, 16);
                overlay.UpdateProgress(progress);
            });
        }

        private void ApplyDpsState(DpsState state)
        {
            if (state == null)
                state = DpsState.Offline("无 DPS 数据");
            currentState = state;
            bool showOverlay = IsDpsEnabled() &&
                settings.Current.OverlayEnabled &&
                DpsModePolicy.IsDungeonActive(state);
            double teamTotal = CalculateTeamTotal(state);

            if (hiddenToTray)
            {
                if (showOverlay)
                    UpdateOverlayPlacement(state);
                string hiddenOverlaySig = BuildOverlaySignature(state);
                if (hiddenOverlaySig != lastOverlaySignature)
                {
                    lastOverlaySignature = hiddenOverlaySig;
                    overlay.UpdateState(state);
                }
                UpdateOverlayVisibility(state);
                return;
            }

            lblDps.Text = FormatDps(state.dps);
            lblTracked.Text = FormatCompact(state.trackedDamage);
            lblTotal.Text = FormatCompact(teamTotal);
            lblElapsed.Text = FormatElapsed(state.elapsedSec);

            if (state.status == "disabled")
            {
                dpsStatusDot.Visible = true;
                dpsStatusDot.BackColor = Color.FromArgb(106, 120, 140);
                lblDpsStatus.Text = string.IsNullOrEmpty(state.message)
                    ? "DPS 已关闭，按 " + FormatDpsHotkey() + " 或点击“开启 DPS”重新开启" : state.message;
                ApplyHeaderStatus(headerDpsStatus, "DPS：已关闭", Color.FromArgb(157, 173, 201));
                stripBackend.Text = "DPS：关闭";
                stripBackend.ForeColor = Color.FromArgb(125, 140, 165);
            }
            else if (!state.ok)
            {
                dpsStatusDot.Visible = true;
                bool waiting = state.status == "waiting" || state.status == "starting";
                if (waiting)
                {
                    dpsStatusDot.BackColor = Color.FromArgb(230, 155, 50);
                    lblDpsStatus.Text = string.IsNullOrEmpty(state.message)
                        ? "DPS 后端已连接，正在等待游戏数据…" : state.message;
                    bool gameNotRunning = state.status == "waiting";
                    ApplyHeaderStatus(
                        headerDpsStatus,
                        gameNotRunning ? "DPS：等待游戏" : "DPS：定位中",
                        Color.FromArgb(247, 202, 117));
                    stripBackend.Text = gameNotRunning
                        ? "DPS：等待游戏" : "DPS：已连接，正在定位";
                    stripBackend.ForeColor = Color.FromArgb(180, 110, 16);
                }
                else
                {
                    dpsStatusDot.BackColor = Color.FromArgb(224, 91, 104);
                    lblDpsStatus.Text = string.IsNullOrEmpty(state.message)
                        ? "DPS 后端未就绪" : state.message;
                    ApplyHeaderStatus(headerDpsStatus, "DPS：未连接", Color.FromArgb(255, 154, 146));
                    stripBackend.Text = "DPS：未连接";
                    stripBackend.ForeColor = Color.FromArgb(196, 52, 64);
                }
            }
            else if (!DpsModePolicy.IsDungeonActive(state))
            {
                bool inCharacterSelect = currentCharacter == null || !currentCharacter.Valid;
                if (inCharacterSelect)
                {
                    dpsStatusDot.Visible = true;
                    dpsStatusDot.BackColor = Color.FromArgb(230, 155, 50);
                    lblDpsStatus.Text = "等待选择角色";
                    ApplyHeaderStatus(headerDpsStatus, "DPS：等待选择角色", Color.FromArgb(247, 202, 117));
                    stripBackend.Text = "DPS：等待选择角色";
                    stripBackend.ForeColor = Color.FromArgb(180, 110, 16);
                }
                else
                {
                    dpsStatusDot.Visible = true;
                    dpsStatusDot.BackColor = Color.FromArgb(106, 120, 140);
                    lblDpsStatus.Text = "城镇中 · DPS 已自动关闭，进入副本后自动开启";
                    ApplyHeaderStatus(headerDpsStatus, "DPS：城镇待机", Color.FromArgb(157, 173, 201));
                    stripBackend.Text = "DPS：城镇待机";
                    stripBackend.ForeColor = Color.FromArgb(125, 140, 165);
                }
            }
            else
            {
                dpsStatusDot.Visible = true;
                string timer = TimerStateLabel(state);
                if (state.totalDamage > 0)
                {
                    dpsStatusDot.BackColor = Color.FromArgb(35, 184, 117);
                    lblDpsStatus.Text = "实时读取中 · " + timer +
                        (state.processId > 0 ? " · DNFC PID " + state.processId : string.Empty);
                    ApplyHeaderStatus(headerDpsStatus, "DPS：运行中", Color.FromArgb(74, 222, 128));
                }
                else
                {
                    dpsStatusDot.BackColor = Color.FromArgb(48, 157, 205);
                    lblDpsStatus.Text = "已进入副本 · " + timer;
                    ApplyHeaderStatus(headerDpsStatus, "DPS：运行中", Color.FromArgb(74, 222, 128));
                }
                stripBackend.Text = state.processId > 0
                    ? "DPS：已连接（PID " + state.processId + "）" : "DPS：已连接";
                stripBackend.ForeColor = Color.FromArgb(21, 140, 92);
            }

            if (showOverlay)
                UpdateOverlayPlacement(state);

            UpdatePlayerRows(state, teamTotal);
            string overlaySig = BuildOverlaySignature(state);
            if (overlaySig != lastOverlaySignature)
            {
                lastOverlaySignature = overlaySig;
                overlay.UpdateState(state);
            }
            UpdateOverlayVisibility(state);
            UpdateDpsControls();
            UpdateRepeaterSummary();
        }

        private void UpdateOverlayPlacement(DpsState state)
        {
            Rectangle viewport;
            if (state != null &&
                state.processId > 0 &&
                DpsGameViewport.TryResolve(state.processId, out viewport))
            {
                overlay.UpdateGameViewport(viewport);
            }
            else
            {
                overlay.UpdateGameViewport(Rectangle.Empty);
            }
        }

        private void UpdateOverlayVisibility(DpsState state)
        {
            bool canShow = IsDpsEnabled() &&
                settings.Current.OverlayEnabled &&
                DpsModePolicy.IsDungeonActive(state);
            if (!canShow)
            {
                if (overlayVisibilityTimer.Enabled)
                    overlayVisibilityTimer.Stop();
                if (overlay.Visible)
                    overlay.Hide();
                return;
            }
            if (!overlayVisibilityTimer.Enabled)
                overlayVisibilityTimer.Start();
            bool shouldShow = ShouldShowOverlayOverGame(state);
            if (shouldShow)
            {
                if (!overlay.Visible)
                {
                    UpdateOverlayPlacement(state);
                    overlay.Show();
                }
            }
            else if (overlay.Visible)
            {
                overlay.Hide();
            }
        }

        private void OnOverlayVisibilityTimerTick(object sender, EventArgs e)
        {
            UpdateOverlayVisibility(currentState);
        }

        private bool ShouldShowOverlayOverGame(DpsState state)
        {
            int gamePid = state != null ? state.processId : 0;
            if (gamePid <= 0 && currentCharacter != null)
                gamePid = currentCharacter.ProcessId;
            if (gamePid <= 0)
                return false;

            IntPtr gameHwnd = ResolveGameMainWindow(gamePid);
            if (gameHwnd == IntPtr.Zero || !IsWindowVisible(gameHwnd) || IsIconic(gameHwnd))
                return false;

            Rectangle overlayBounds = new Rectangle(overlay.Location, overlay.Size);
            if (overlayBounds.Width <= 0 || overlayBounds.Height <= 0)
                return true;

            IntPtr overlayHandle = (!overlay.IsDisposed && overlay.IsHandleCreated)
                ? overlay.Handle : IntPtr.Zero;
            IntPtr h = GetWindow(gameHwnd, GW_HWNDPREV);
            int guard = 0;
            while (h != IntPtr.Zero && guard < 256)
            {
                guard++;
                if (h != overlayHandle && IsWindowVisible(h) && !IsIconic(h))
                {
                    if (!IsIgnoredOverlayBlocker(h, overlayBounds))
                        return false;
                }
                h = GetWindow(h, GW_HWNDPREV);
            }
            return true;
        }

        private IntPtr ResolveGameMainWindow(int gamePid)
        {
            if (cachedGameHwndPid == gamePid &&
                cachedGameHwnd != IntPtr.Zero &&
                IsWindow(cachedGameHwnd))
            {
                uint ownerPid;
                GetWindowThreadProcessId(cachedGameHwnd, out ownerPid);
                if (ownerPid == (uint)gamePid)
                    return cachedGameHwnd;
            }

            IntPtr bestHandle = IntPtr.Zero;
            long bestArea = 0;
            try
            {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    uint ownerPid;
                    GetWindowThreadProcessId(hWnd, out ownerPid);
                    if (ownerPid != (uint)gamePid || !IsWindowVisible(hWnd) || IsIconic(hWnd))
                        return true;
                    WINRECT rect;
                    if (!GetWindowRect(hWnd, out rect))
                        return true;
                    long w = Math.Max(0, rect.Right - rect.Left);
                    long h = Math.Max(0, rect.Bottom - rect.Top);
                    long area = w * h;
                    if (area > bestArea)
                    {
                        bestArea = area;
                        bestHandle = hWnd;
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch
            {
                bestHandle = IntPtr.Zero;
            }

            cachedGameHwnd = bestHandle;
            cachedGameHwndPid = bestHandle != IntPtr.Zero ? gamePid : 0;
            return bestHandle;
        }

        private static bool IsIgnoredOverlayBlocker(IntPtr hWnd, Rectangle overlayBounds)
        {
            int cloaked = 0;
            try
            {
                if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0)
                    return true;
            }
            catch
            {
            }

            int exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TRANSPARENT) != 0)
                return true;

            WINRECT r;
            if (!GetWindowRect(hWnd, out r))
                return true;
            int width = r.Right - r.Left;
            int height = r.Bottom - r.Top;
            if (width <= 2 || height <= 2)
                return true;

            Rectangle winRect = new Rectangle(r.Left, r.Top, width, height);
            if (!winRect.IntersectsWith(overlayBounds))
                return true;

            // 忽略桌面、任务栏和常见系统覆盖层。
            System.Text.StringBuilder classBuf = new System.Text.StringBuilder(64);
            GetClassName(hWnd, classBuf, classBuf.Capacity);
            string cls = classBuf.ToString();
            if (cls == "Progman" || cls == "WorkerW" ||
                cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" ||
                cls == "tooltips_class32" || cls == "SysShadow" ||
                cls == "UAC_InputIndicatorOverlayWnd" ||
                cls == "MSCTFIME UI" || cls == "IME")
                return true;

            if ((exStyle & WS_EX_TOOLWINDOW) != 0 && (width < 40 || height < 40))
                return true;

            return false;
        }

        private void UpdatePlayerRows(DpsState state, double teamTotal)
        {
            List<DpsPlayer> players = new List<DpsPlayer>();
            if (state.players != null)
            {
                for (int i = 0; i < state.players.Count; i++)
                {
                    if (state.players[i] != null)
                        players.Add(state.players[i]);
                }
            }
            players.Sort(delegate(DpsPlayer a, DpsPlayer b)
            {
                int byDamage = b.totalDamage.CompareTo(a.totalDamage);
                if (byDamage != 0)
                    return byDamage;
                return a.index.CompareTo(b.index);
            });

            string signature = BuildPlayerTableSignature(players, teamTotal);
            if (signature == lastPlayerTableSignature)
                return;
            lastPlayerTableSignature = signature;

            gridPlayers.SuspendLayout();
            gridPlayers.Rows.Clear();
            for (int i = 0; i < players.Count; i++)
            {
                DpsPlayer player = players[i];
                string name = string.IsNullOrWhiteSpace(player.name)
                    ? "玩家 " + (player.index + 1) : player.name.Trim();
                double share = teamTotal > 0 ? player.totalDamage / teamTotal * 100.0 : 0;
                gridPlayers.Rows.Add(
                    (i + 1).ToString(CultureInfo.InvariantCulture),
                    name,
                    FormatInteger(player.totalDamage),
                    share.ToString("0.0", CultureInfo.InvariantCulture) + "%",
                    FormatInteger(Math.Max(player.maxDamage, player.highestDamage)),
                    FormatInteger(player.maxCombo),
                    FormatInteger(player.monsterKillCount),
                    player.isSelf ? "是" : string.Empty);
                if (player.isSelf)
                    gridPlayers.Rows[gridPlayers.Rows.Count - 1].DefaultCellStyle.BackColor =
                        Color.FromArgb(241, 249, 251);
            }
            gridPlayers.ClearSelection();
            gridPlayers.ResumeLayout();
        }

        private static string BuildPlayerTableSignature(List<DpsPlayer> players, double teamTotal)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(128);
            sb.Append(Math.Round(teamTotal));
            sb.Append('|');
            sb.Append(players.Count);
            for (int i = 0; i < players.Count; i++)
            {
                DpsPlayer p = players[i];
                sb.Append(';');
                sb.Append(p.index);
                sb.Append(':');
                sb.Append(p.name ?? string.Empty);
                sb.Append(':');
                sb.Append(Math.Round(p.totalDamage));
                sb.Append(':');
                sb.Append(Math.Round(Math.Max(p.maxDamage, p.highestDamage)));
                sb.Append(':');
                sb.Append(Math.Round(p.maxCombo));
                sb.Append(':');
                sb.Append(Math.Round(p.monsterKillCount));
                sb.Append(':');
                sb.Append(p.isSelf ? '1' : '0');
            }
            return sb.ToString();
        }

        private static string BuildOverlaySignature(DpsState state)
        {
            if (state == null || state.players == null || state.players.Count == 0)
                return state == null ? "null" : (state.status + "|0");
            System.Text.StringBuilder sb = new System.Text.StringBuilder(96);
            sb.Append(state.status);
            sb.Append('|');
            sb.Append(state.players.Count);
            for (int i = 0; i < state.players.Count; i++)
            {
                DpsPlayer p = state.players[i];
                if (p == null) continue;
                sb.Append(';');
                sb.Append(p.index);
                sb.Append(':');
                sb.Append(p.name ?? string.Empty);
                sb.Append(':');
                sb.Append(Math.Round(p.totalDamage));
            }
            return sb.ToString();
        }

        private static double CalculateTeamTotal(DpsState state)
        {
            if (state.players != null && state.players.Count > 0)
            {
                double sum = 0;
                for (int i = 0; i < state.players.Count; i++)
                {
                    if (state.players[i] != null)
                        sum += Math.Max(0, state.players[i].totalDamage);
                }
                return sum;
            }
            return Math.Max(0, state.totalDamage);
        }

        private static string TimerStateLabel(DpsState state)
        {
            if (state.timerState == "running")
                return "计时中";
            if (state.timerState == "paused")
                return "已暂停";
            return "等待战斗数据";
        }

        private bool IsDpsEnabled()
        {
            return Thread.VolatileRead(ref dpsEnabled) != 0;
        }

        private void OnToggleDpsClick(object sender, EventArgs e)
        {
            if (Interlocked.CompareExchange(ref dpsTransitioning, 0, 0) != 0)
                return;
            SetDpsEnabled(!IsDpsEnabled());
        }

        private static int ReadCurrentModifierFlags()
        {
            int mods = 0;
            if ((GetAsyncKeyState(0x11) & 0x8000) != 0)
                mods |= AppSettings.HotkeyModCtrl;
            if ((GetAsyncKeyState(0x12) & 0x8000) != 0)
                mods |= AppSettings.HotkeyModAlt;
            if ((GetAsyncKeyState(0x10) & 0x8000) != 0)
                mods |= AppSettings.HotkeyModShift;
            return mods;
        }

        private string FormatDpsHotkey()
        {
            return AppSettings.FormatHotkey(dpsHotkeyModifiers, dpsHotkey.Code);
        }

        private string FormatRepeaterHotkey()
        {
            return AppSettings.FormatHotkey(repeaterHotkeyModifiers, repeaterHotkey.Code);
        }

        private string BuildRepeaterToggleText()
        {
            return "启用全局连发（" + FormatRepeaterHotkey() + " 开关 · 启动默认开启）";
        }

        private static void ApplyHotkeyButtonIdleStyle(Button button, string text)
        {
            if (button == null)
                return;
            button.Text = text;
            button.BackColor = Color.FromArgb(245, 248, 252);
            button.ForeColor = TextColor;
            button.FlatAppearance.BorderColor = Color.FromArgb(192, 202, 218);
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(232, 242, 248);
        }

        private static void ApplyHotkeyButtonCapturingStyle(Button button, string text)
        {
            if (button == null)
                return;
            button.Text = text;
            button.BackColor = Color.FromArgb(231, 246, 249);
            button.ForeColor = AccentColor;
            button.FlatAppearance.BorderColor = AccentColor;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(231, 246, 249);
        }

        private static void ApplyHotkeyButtonErrorStyle(Button button, string text)
        {
            if (button == null)
                return;
            button.Text = text;
            button.BackColor = Color.FromArgb(220, 53, 69);
            button.ForeColor = Color.White;
            button.FlatAppearance.BorderColor = Color.FromArgb(176, 42, 55);
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(220, 53, 69);
        }

        private void ShowHotkeyRejected(Button button, string message)
        {
            hotkeyCaptureTimer.Stop();
            capturingHotkeyTarget = HotkeyCaptureTarget.None;
            ApplyHotkeyButtonIdleStyle(btnRepeaterHotkey, FormatRepeaterHotkey());
            ApplyHotkeyButtonIdleStyle(btnDpsHotkey, FormatDpsHotkey());
            ApplyHotkeyButtonErrorStyle(button, message);
            hotkeyFeedbackTimer.Stop();
            hotkeyFeedbackTimer.Start();
        }

        private void OnHotkeyCaptureTimerTick(object sender, EventArgs e)
        {
            if (capturingHotkeyTarget == HotkeyCaptureTarget.None)
            {
                hotkeyCaptureTimer.Stop();
                return;
            }
            hotkeyCaptureSecondsLeft--;
            if (hotkeyCaptureSecondsLeft <= 0)
            {
                CancelHotkeyCapture();
                return;
            }
            Button activeBtn = ActiveHotkeyCaptureButton();
            if (activeBtn != null)
            {
                string prefix = string.IsNullOrEmpty(hotkeyPendingText)
                    ? "请按快捷键" : hotkeyPendingText;
                activeBtn.Text = prefix + "（" + hotkeyCaptureSecondsLeft + "s）";
            }
        }

        private void OnHotkeyFeedbackTimerTick(object sender, EventArgs e)
        {
            hotkeyFeedbackTimer.Stop();
            if (capturingHotkeyTarget == HotkeyCaptureTarget.None)
            {
                ApplyHotkeyButtonIdleStyle(btnRepeaterHotkey, FormatRepeaterHotkey());
                ApplyHotkeyButtonIdleStyle(btnDpsHotkey, FormatDpsHotkey());
            }
        }

        private Button ActiveHotkeyCaptureButton()
        {
            if (capturingHotkeyTarget == HotkeyCaptureTarget.Repeater)
                return btnRepeaterHotkey;
            if (capturingHotkeyTarget == HotkeyCaptureTarget.Dps)
                return btnDpsHotkey;
            return null;
        }

        private void OnRepeaterHotkeyButtonClick(object sender, EventArgs e)
        {
            ToggleHotkeyCapture(HotkeyCaptureTarget.Repeater);
        }

        private void OnDpsHotkeyButtonClick(object sender, EventArgs e)
        {
            ToggleHotkeyCapture(HotkeyCaptureTarget.Dps);
        }

        private void ToggleHotkeyCapture(HotkeyCaptureTarget target)
        {
            hotkeyFeedbackTimer.Stop();
            if (capturingHotkeyTarget == target)
            {
                CancelHotkeyCapture();
                return;
            }
            CancelHotkeyCapture();
            capturingHotkeyTarget = target;
            hotkeyCaptureSecondsLeft = 5;
            hotkeyPendingText = string.Empty;
            ApplyHotkeyButtonCapturingStyle(ActiveHotkeyCaptureButton(), "请按快捷键（5s）");
            hotkeyCaptureTimer.Stop();
            hotkeyCaptureTimer.Start();
        }

        private void CancelHotkeyCapture()
        {
            hotkeyCaptureTimer.Stop();
            hotkeyPendingText = string.Empty;
            if (capturingHotkeyTarget == HotkeyCaptureTarget.None)
                return;
            capturingHotkeyTarget = HotkeyCaptureTarget.None;
            ApplyHotkeyButtonIdleStyle(btnRepeaterHotkey, FormatRepeaterHotkey());
            ApplyHotkeyButtonIdleStyle(btnDpsHotkey, FormatDpsHotkey());
        }

        private bool HandleRepeaterHotkeyCaptureKey(int vk)
        {
            HotkeyCaptureTarget target = capturingHotkeyTarget;
            if (target == HotkeyCaptureTarget.None)
                return false;
            if (vk == (int)Keys.Escape)
            {
                CancelHotkeyCapture();
                return true;
            }
            Button activeBtn = ActiveHotkeyCaptureButton();
            // 单独按下修饰键时，重置 5 秒超时并实时显示当前组合。
            if (vk == 0x10 || vk == 0x11 || vk == 0x12 ||
                vk == 0xA0 || vk == 0xA1 || vk == 0xA2 || vk == 0xA3 ||
                vk == 0xA4 || vk == 0xA5)
            {
                int pendingMods = ReadCurrentModifierFlags();
                List<string> parts = new List<string>(4);
                if ((pendingMods & AppSettings.HotkeyModCtrl) != 0) parts.Add("CTRL");
                if ((pendingMods & AppSettings.HotkeyModAlt) != 0) parts.Add("ALT");
                if ((pendingMods & AppSettings.HotkeyModShift) != 0) parts.Add("SHIFT");
                hotkeyCaptureSecondsLeft = 5;
                hotkeyPendingText = parts.Count > 0 ? string.Join("+", parts) + "+…" : string.Empty;
                if (activeBtn != null)
                {
                    string prefix = string.IsNullOrEmpty(hotkeyPendingText)
                        ? "请按快捷键" : hotkeyPendingText;
                    activeBtn.Text = prefix + "（5s）";
                }
                hotkeyCaptureTimer.Stop();
                hotkeyCaptureTimer.Start();
                return true;
            }

            KeySpec spec = KeyCatalog.FromWinFormsKey((Keys)vk);
            if (spec == null)
            {
                ShowHotkeyRejected(activeBtn, "不可绑定该按键");
                return true;
            }
            int mods = ReadCurrentModifierFlags();

            if (target == HotkeyCaptureTarget.Repeater)
            {
                if (mods == dpsHotkeyModifiers &&
                    string.Equals(spec.Code, dpsHotkey.Code, StringComparison.OrdinalIgnoreCase))
                {
                    ShowHotkeyRejected(activeBtn, "按键冲突");
                    SetStatus(AppSettings.FormatHotkey(mods, spec.Code) + " 已用于开关 DPS，请换一个热键");
                    return true;
                }
                hotkeyCaptureTimer.Stop();
                capturingHotkeyTarget = HotkeyCaptureTarget.None;
                repeaterHotkey = spec;
                repeaterHotkeyModifiers = mods;
                repeaterHotkeySnapshot = new HotkeyBinding(spec, mods);
                settings.Current.RepeaterHotkeyKeyCode = spec.Code;
                settings.Current.RepeaterHotkeyModifiers = mods;
            }
            else
            {
                if (mods == repeaterHotkeyModifiers &&
                    string.Equals(spec.Code, repeaterHotkey.Code, StringComparison.OrdinalIgnoreCase))
                {
                    ShowHotkeyRejected(activeBtn, "按键冲突");
                    SetStatus(AppSettings.FormatHotkey(mods, spec.Code) + " 已用于开关连发，请换一个热键");
                    return true;
                }
                hotkeyCaptureTimer.Stop();
                capturingHotkeyTarget = HotkeyCaptureTarget.None;
                dpsHotkey = spec;
                dpsHotkeyModifiers = mods;
                dpsHotkeySnapshot = new HotkeyBinding(spec, mods);
                settings.Current.DpsHotkeyKeyCode = spec.Code;
                settings.Current.DpsHotkeyModifiers = mods;
            }

            settings.NormalizeCurrent();
            try
            {
                settings.Save();
            }
            catch (Exception ex)
            {
                SetStatus("保存热键失败：" + ex.Message);
            }
            ApplyHotkeyButtonIdleStyle(btnRepeaterHotkey, FormatRepeaterHotkey());
            ApplyHotkeyButtonIdleStyle(btnDpsHotkey, FormatDpsHotkey());
            chkRepeaterEnabled.Text = BuildRepeaterToggleText();
            repeater.UpdateBindings(settings.Current.Bindings);
            LoadBindingGrid();
            UpdateDpsControls();
            UpdateRepeaterSummary();
            return true;
        }

        private void OnGlobalPhysicalKey(int vk, int scan, bool extended, bool down)
        {
            if (capturingHotkeyTarget != HotkeyCaptureTarget.None)
                return;
            HotkeyBinding rep = repeaterHotkeySnapshot;
            if (rep != null && rep.Key != null &&
                rep.Key.MatchesPhysical(vk, scan, extended))
            {
                if (!down)
                {
                    Interlocked.Exchange(ref repeaterHotkeyDown, 0);
                    return;
                }
                if (ReadCurrentModifierFlags() != rep.Modifiers)
                    return;
                if (Interlocked.Exchange(ref repeaterHotkeyDown, 1) == 0)
                    PostUi(ToggleRepeaterFromHotkey);
                return;
            }
            HotkeyBinding dps = dpsHotkeySnapshot;
            if (dps == null || dps.Key == null ||
                !dps.Key.MatchesPhysical(vk, scan, extended))
                return;
            if (!down)
            {
                Interlocked.Exchange(ref dpsHotkeyDown, 0);
                return;
            }
            if (ReadCurrentModifierFlags() != dps.Modifiers)
                return;
            if (Interlocked.Exchange(ref dpsHotkeyDown, 1) != 0)
                return;
            PostUi(ToggleDps);
        }

        private void ToggleDps()
        {
            if (Interlocked.CompareExchange(ref dpsTransitioning, 0, 0) != 0)
                return;
            SetDpsEnabled(!IsDpsEnabled());
        }

        private void SetDpsEnabled(bool enable)
        {
            if (enable)
            {
                if (Interlocked.CompareExchange(ref dpsEnabled, 1, 0) != 0)
                    return;
                dpsBackend.Enable();
                UpdateDpsControls();
                ApplyDpsState(DpsState.Offline("正在开启 DPS 采集…"));
                ShowToggleToast("DPS 已开启", true);
                dpsTimer.Start();
                StartBackendEnsure();
                return;
            }

            if (Interlocked.CompareExchange(ref dpsEnabled, 0, 1) != 1)
                return;
            Interlocked.Exchange(ref dpsTransitioning, 1);
            dpsTimer.Stop();
            UpdateDpsControls();
            overlay.Hide();
            ShowToggleToast("DPS 已关闭", false);
            ApplyDpsState(DpsState.Disabled("DPS 已关闭，正在停止采集后端…"));
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error;
                bool stopped = dpsBackend.Stop(out error);
                PostUi(delegate
                {
                    Interlocked.Exchange(ref dpsTransitioning, 0);
                    UpdateDpsControls();
                    if (!IsDpsEnabled())
                    {
                        ApplyDpsState(DpsState.Disabled(stopped
                            ? "DPS 已关闭，按 " + FormatDpsHotkey() + " 或点击“开启 DPS”重新开启"
                            : "DPS 已关闭，但采集后端未能完全停止：" + error));
                    }
                });
            });
        }

        private void UpdateDpsControls()
        {
            if (btnToggleDps == null)
                return;
            bool enabled = IsDpsEnabled();
            bool transitioning = Interlocked.CompareExchange(
                ref dpsTransitioning, 0, 0) != 0;
            btnToggleDps.Text = enabled ? "关闭 DPS" : "开启 DPS";
            btnToggleDps.Enabled = !transitioning;
            btnToggleDps.BackColor = enabled
                ? Color.FromArgb(255, 241, 238) : Color.FromArgb(231, 247, 239);
            btnToggleDps.FlatAppearance.BorderColor = enabled
                ? Color.FromArgb(222, 113, 96) : Color.FromArgb(64, 165, 121);
            btnToggleDps.FlatAppearance.MouseOverBackColor = enabled
                ? Color.FromArgb(255, 228, 223) : Color.FromArgb(214, 241, 228);
            btnToggleDps.ForeColor = enabled
                ? Color.FromArgb(166, 55, 47) : Color.FromArgb(22, 120, 84);
            btnResetDps.Enabled = enabled && !transitioning &&
                DpsModePolicy.IsDungeonActive(currentState);
            chkOverlay.Enabled = enabled && !transitioning;
        }

        private void OnResetDps(object sender, EventArgs e)
        {
            if (!IsDpsEnabled())
                return;
            btnResetDps.Enabled = false;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error;
                bool ok = dpsBackend.Reset(out error);
                PostUi(delegate
                {
                    btnResetDps.Enabled = IsDpsEnabled() &&
                        Interlocked.CompareExchange(ref dpsTransitioning, 0, 0) == 0;
                    if (!IsDpsEnabled())
                        return;
                    if (!ok)
                        SetStatus(error);
                    else
                        lblDpsStatus.Text = "统计已重置，当前累计伤害成为新基线";
                });
            });
        }

        private void OnOverlayChanged(object sender, EventArgs e)
        {
            if (loadingUi || !IsDpsEnabled())
                return;
            bool enabled = chkOverlay.Checked;
            settings.Current.OverlayEnabled = enabled;
            try
            {
                settings.Save();
            }
            catch (Exception ex)
            {
                SetStatus("保存悬浮窗设置失败：" + ex.Message);
            }
            if (enabled)
            {
                overlay.UpdateState(currentState);
                UpdateOverlayVisibility(currentState);
            }
            else
            {
                overlay.Hide();
            }
        }

        private void LoadBindingGrid()
        {
            loadingUi = true;
            gridBindings.Rows.Clear();
            for (int i = 0; i < settings.Current.Bindings.Count; i++)
            {
                BindingConfig binding = settings.Current.Bindings[i];
                KeySpec spec = KeyCatalog.GetOrDefault(binding.KeyCode);
                gridBindings.Rows.Add(
                    spec.Label,
                    binding.IntervalMs.ToString(CultureInfo.InvariantCulture),
                    FormatJobsCellText(binding.Jobs));
            }
            gridBindings.ClearSelection();
            loadingUi = false;
            UpdateBindingButtons();
        }

        private void SaveAndApplyBindings()
        {
            settings.NormalizeCurrent();
            settings.Current.Enabled = chkRepeaterEnabled.Checked;
            try
            {
                settings.Save();
            }
            catch (Exception ex)
            {
                SetStatus("保存连发配置失败：" + ex.Message);
            }
            repeater.UpdateBindings(settings.Current.Bindings);
            UpdateRepeaterSummary();
        }

        private void OnAddBinding(object sender, EventArgs e)
        {
            if (settings.Current.Bindings.Count >= AppSettings.MaxBindings)
                return;
            using (KeyCaptureForm capture = new KeyCaptureForm())
            {
                if (capture.ShowDialog(this) != DialogResult.OK || capture.SelectedKey == null)
                    return;
                KeySpec selected = capture.SelectedKey;
                if (dpsHotkeyModifiers == 0 &&
                    string.Equals(selected.Code, dpsHotkey.Code,
                        StringComparison.OrdinalIgnoreCase))
                {
                    SetStatus(selected.Label + " 已用于关闭 DPS，不能再绑定连发");
                    return;
                }
                if (repeaterHotkeyModifiers == 0 &&
                    string.Equals(selected.Code, repeaterHotkey.Code,
                        StringComparison.OrdinalIgnoreCase))
                {
                    SetStatus(selected.Label + " 已用于开关连发，不能再绑定为连发键位");
                    return;
                }
                BindingConfig binding = new BindingConfig();
                binding.KeyCode = selected.Code;
                binding.IntervalMs = AppSettings.DefaultIntervalMs;
                binding.Jobs = new List<int>();
                // 允许同一物理键在不同职业下分别生效；仅当与“全部”重复时提醒。
                for (int i = 0; i < settings.Current.Bindings.Count; i++)
                {
                    BindingConfig existing = settings.Current.Bindings[i];
                    List<int> existingJobs = JobCatalog.NormalizeJobs(existing.Jobs);
                    if (string.Equals(existing.KeyCode, selected.Code,
                        StringComparison.OrdinalIgnoreCase) &&
                        existingJobs.Count == 0)
                    {
                        SetStatus("按键 " + selected.Label + " 已存在“全部”职业配置，请先为其指定职业后再添加");
                        return;
                    }
                }
                settings.Current.Bindings.Add(binding);
                LoadBindingGrid();
                SaveAndApplyBindings();
                int row = gridBindings.Rows.Count - 1;
                if (row >= 0)
                {
                    gridBindings.Rows[row].Selected = true;
                    gridBindings.CurrentCell = gridBindings.Rows[row].Cells[1];
                }
            }
        }

        private void OnRemoveBinding(object sender, EventArgs e)
        {
            if (gridBindings.SelectedRows.Count == 0)
            {
                SetStatus("请先选择要移除的键位");
                return;
            }
            if (settings.Current.Bindings.Count <= 1)
            {
                SetStatus("至少保留一个连发键位");
                return;
            }
            int index = gridBindings.SelectedRows[0].Index;
            if (index < 0 || index >= settings.Current.Bindings.Count)
                return;
            settings.Current.Bindings.RemoveAt(index);
            LoadBindingGrid();
            SaveAndApplyBindings();
        }

        private void OnBindingEditingControlShowing(
            object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            TextBox textBox = e.Control as TextBox;
            if (textBox != null)
                textBox.TextAlign = HorizontalAlignment.Center;
        }

        private void OnBindingCellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (loadingUi || e.RowIndex < 0 || e.ColumnIndex != 1 ||
                e.RowIndex >= settings.Current.Bindings.Count)
                return;
            ApplyBindingInterval(e.RowIndex, gridBindings.Rows[e.RowIndex].Cells[1].Value);
        }

        private void ApplyBindingInterval(int rowIndex, object raw)
        {
            if (loadingUi || rowIndex < 0 || rowIndex >= settings.Current.Bindings.Count)
                return;
            int value;
            if (!int.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                value = settings.Current.Bindings[rowIndex].IntervalMs;
            value = AppSettings.ClampInterval(value);
            gridBindings.Rows[rowIndex].Cells[1].Value =
                value.ToString(CultureInfo.InvariantCulture);
            if (settings.Current.Bindings[rowIndex].IntervalMs == value)
                return;
            settings.Current.Bindings[rowIndex].IntervalMs = value;
            SaveAndApplyBindings();
        }

        private static string FormatJobsCellText(IList<int> jobs)
        {
            return JobCatalog.FormatSelection(jobs) + "  ▾";
        }

        private void OnBindingCellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (loadingUi || e.RowIndex < 0 || e.ColumnIndex != 2 ||
                e.RowIndex >= settings.Current.Bindings.Count)
                return;
            ShowJobSelectorDropDown(e.RowIndex);
        }

        private void ShowJobSelectorDropDown(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= settings.Current.Bindings.Count)
                return;

            BindingConfig binding = settings.Current.Bindings[rowIndex];
            List<int> normalized = JobCatalog.NormalizeJobs(binding.Jobs);
            bool allSelected = normalized.Count == 0;
            HashSet<int> selectedIds = new HashSet<int>(normalized);

            Panel panel = new Panel();
            panel.BackColor = Color.White;
            panel.BorderStyle = BorderStyle.FixedSingle;
            panel.Padding = new Padding(14, 10, 14, 10);
            panel.Size = new Size(372, 86);

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Fill;
            grid.ColumnCount = 4;
            grid.RowCount = 2;
            for (int c = 0; c < 4; c++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            for (int r = 0; r < 2; r++)
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            panel.Controls.Add(grid);

            bool updating = true;
            bool dirty = false;
            CheckBox chkAll = new CheckBox();
            chkAll.Text = "全部";
            chkAll.Font = dropdownBoldFont;
            chkAll.ForeColor = TextColor;
            chkAll.AutoSize = true;
            chkAll.Anchor = AnchorStyles.Left;
            chkAll.Checked = allSelected;
            grid.Controls.Add(chkAll, 0, 0);

            List<CheckBox> jobChecks = new List<CheckBox>(JobCatalog.All.Count);
            Action syncFromChecks = delegate
            {
                if (updating)
                    return;
                List<int> chosen = new List<int>();
                for (int i = 0; i < jobChecks.Count; i++)
                {
                    if (jobChecks[i].Checked)
                        chosen.Add((int)jobChecks[i].Tag);
                }
                List<int> clean = JobCatalog.NormalizeJobs(chosen);
                binding.Jobs = clean;
                if (rowIndex < gridBindings.Rows.Count)
                    gridBindings.Rows[rowIndex].Cells[2].Value = FormatJobsCellText(clean);
                updating = true;
                chkAll.Checked = (clean.Count == 0 && chosen.Count > 0);
                updating = false;
                dirty = true;
            };

            chkAll.CheckedChanged += delegate
            {
                if (updating)
                    return;
                updating = true;
                bool check = chkAll.Checked;
                for (int i = 0; i < jobChecks.Count; i++)
                    jobChecks[i].Checked = check;
                updating = false;
                if (check)
                {
                    binding.Jobs = new List<int>();
                    if (rowIndex < gridBindings.Rows.Count)
                        gridBindings.Rows[rowIndex].Cells[2].Value = FormatJobsCellText(binding.Jobs);
                    dirty = true;
                }
            };

            for (int i = 0; i < JobCatalog.All.Count; i++)
            {
                JobSpec spec = JobCatalog.All[i];
                CheckBox chk = new CheckBox();
                chk.Text = spec.Name;
                chk.Tag = spec.Id;
                chk.Font = dropdownNormalFont;
                chk.ForeColor = TextColor;
                chk.AutoSize = true;
                chk.Anchor = AnchorStyles.Left;
                chk.Checked = allSelected || selectedIds.Contains(spec.Id);
                chk.CheckedChanged += delegate { syncFromChecks(); };
                jobChecks.Add(chk);
                int slot = i + 1;
                grid.Controls.Add(chk, slot % 4, slot / 4);
            }
            updating = false;

            ToolStripDropDown dropDown = new ToolStripDropDown();
            dropDown.AutoClose = true;
            dropDown.Padding = Padding.Empty;
            dropDown.Margin = Padding.Empty;
            dropDown.DropShadowEnabled = true;
            ToolStripControlHost host = new ToolStripControlHost(panel);
            host.Padding = Padding.Empty;
            host.Margin = Padding.Empty;
            host.AutoSize = false;
            host.Size = panel.Size;
            dropDown.Items.Add(host);
            dropDown.Closed += delegate
            {
                if (binding.Jobs != null && binding.Jobs.Count == 0 && !chkAll.Checked)
                {
                    // 如果用户把“全部”取消后一个都没选，回退为“全部”避免死绑定。
                    binding.Jobs = new List<int>();
                    if (rowIndex < gridBindings.Rows.Count)
                        gridBindings.Rows[rowIndex].Cells[2].Value = FormatJobsCellText(binding.Jobs);
                    dirty = true;
                }
                if (dirty)
                    SaveAndApplyBindings();
                PostUi(delegate
                {
                    if (!dropDown.IsDisposed)
                        dropDown.Dispose();
                });
            };

            Rectangle cellRect = gridBindings.GetCellDisplayRectangle(2, rowIndex, true);
            Point screenPoint = gridBindings.PointToScreen(new Point(cellRect.Left, cellRect.Bottom + 2));
            Screen screen = Screen.FromControl(this);
            if (screen != null && screenPoint.X + panel.Width > screen.WorkingArea.Right)
                screenPoint.X = Math.Max(screen.WorkingArea.Left, screen.WorkingArea.Right - panel.Width);
            if (screen != null && screenPoint.Y + panel.Height > screen.WorkingArea.Bottom)
                screenPoint.Y = Math.Max(screen.WorkingArea.Top,
                    gridBindings.PointToScreen(new Point(cellRect.Left, cellRect.Top)).Y - panel.Height - 2);
            dropDown.Show(screenPoint);
        }

        private bool HandleBindingEditEnter()
        {
            if (gridBindings == null || gridBindings.IsDisposed ||
                !gridBindings.IsCurrentCellInEditMode)
                return false;
            CommitBindingEdit(true);
            return true;
        }

        private bool HandleBindingEditOutsideClick(IntPtr targetHandle, IntPtr lParam)
        {
            if (gridBindings == null || gridBindings.IsDisposed ||
                !gridBindings.IsCurrentCellInEditMode)
                return false;
            int clickX = (short)(lParam.ToInt64() & 0xFFFF);
            int clickY = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            Control editingControl = gridBindings.EditingControl;
            Control target = Control.FromHandle(targetHandle);
            if (editingControl != null &&
                (targetHandle == editingControl.Handle ||
                 (target != null && editingControl.Contains(target))))
            {
                int textWidth = TextRenderer.MeasureText(
                    editingControl.Text ?? string.Empty,
                    editingControl.Font).Width;
                int activeWidth = Math.Max(70, textWidth + 32);
                int center = editingControl.ClientSize.Width / 2;
                int left = center - activeWidth / 2;
                int right = center + activeWidth / 2;
                if (clickX >= left && clickX <= right)
                    return false;
                CommitBindingEdit(true);
                return true;
            }
            if (target != null && target != this && !Contains(target))
                return false;
            if (target == btnRemoveBinding)
            {
                CommitBindingEdit(false);
                return false;
            }
            if (target == gridBindings)
            {
                DataGridView.HitTestInfo hit = gridBindings.HitTest(clickX, clickY);
                if (hit.Type == DataGridViewHitTestType.Cell)
                {
                    CommitBindingEdit(false);
                    return false;
                }
                CommitBindingEdit(true);
                return true;
            }
            CommitBindingEdit(true);
            return false;
        }

        private void CommitBindingEdit(bool clearSelection)
        {
            if (committingBindingEdit || gridBindings == null || gridBindings.IsDisposed ||
                !gridBindings.IsCurrentCellInEditMode)
                return;
            committingBindingEdit = true;
            try
            {
                int rowIndex = gridBindings.CurrentCell != null
                    ? gridBindings.CurrentCell.RowIndex : -1;
                int columnIndex = gridBindings.CurrentCell != null
                    ? gridBindings.CurrentCell.ColumnIndex : -1;
                Control editingControl = gridBindings.EditingControl;
                string rawText = editingControl != null
                    ? editingControl.Text
                    : (gridBindings.CurrentCell != null
                        ? Convert.ToString(gridBindings.CurrentCell.Value, CultureInfo.InvariantCulture)
                        : string.Empty);
                gridBindings.CommitEdit(DataGridViewDataErrorContexts.Commit);
                gridBindings.EndEdit();
                if (columnIndex == 1 && rowIndex >= 0 &&
                    rowIndex < settings.Current.Bindings.Count)
                    ApplyBindingInterval(rowIndex, rawText);
                if (clearSelection)
                {
                    gridBindings.ClearSelection();
                    gridBindings.CurrentCell = null;
                }
            }
            finally
            {
                committingBindingEdit = false;
            }
        }

        private bool HandleHotkeyCaptureOutsideClick(IntPtr targetHandle)
        {
            if (capturingHotkeyTarget == HotkeyCaptureTarget.None)
                return false;
            Button activeBtn = ActiveHotkeyCaptureButton();
            Control target = Control.FromHandle(targetHandle);
            if (activeBtn != null &&
                (targetHandle == activeBtn.Handle || target == activeBtn))
                return false;
            CancelHotkeyCapture();
            return false;
        }

        private sealed class BindingEditMessageFilter : IMessageFilter
        {
            private const int WM_KEYDOWN = 0x0100;
            private const int WM_SYSKEYDOWN = 0x0104;
            private const int WM_LBUTTONDOWN = 0x0201;
            private const int WM_NCLBUTTONDOWN = 0x00A1;
            private const int VK_RETURN = 0x0D;
            private readonly MainForm owner;

            public BindingEditMessageFilter(MainForm owner)
            {
                this.owner = owner;
            }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg == WM_KEYDOWN || m.Msg == WM_SYSKEYDOWN)
                {
                    int vk = m.WParam.ToInt32();
                    if (owner.HandleRepeaterHotkeyCaptureKey(vk))
                        return true;
                    if (m.Msg == WM_KEYDOWN && vk == VK_RETURN)
                        return owner.HandleBindingEditEnter();
                    return false;
                }
                if (m.Msg == WM_LBUTTONDOWN || m.Msg == WM_NCLBUTTONDOWN)
                {
                    owner.HandleHotkeyCaptureOutsideClick(m.HWnd);
                    return owner.HandleBindingEditOutsideClick(m.HWnd, m.LParam);
                }
                return false;
            }
        }

        private void UpdateBindingButtons()
        {
            bool canAdd = settings.Current.Bindings.Count < AppSettings.MaxBindings;
            btnAddBinding.Enabled = canAdd;
            btnRemoveBinding.Enabled = settings.Current.Bindings.Count > 1;
            btnAddBinding.Text = canAdd ? "添加按键" : "已达 32 个上限";
        }

        private void OnRepeaterEnabledChanged(object sender, EventArgs e)
        {
            if (loadingUi)
                return;
            ApplyRepeaterEnabled(chkRepeaterEnabled.Checked);
        }

        private void ShowToggleToast(string text, bool isEnabled)
        {
            if (statusToast == null || statusToast.IsDisposed)
                return;
            int gamePid = currentState != null ? currentState.processId : 0;
            if (gamePid <= 0 && currentCharacter != null)
                gamePid = currentCharacter.ProcessId;
            if (gamePid <= 0)
                return;
            Rectangle viewport;
            if (DpsGameViewport.TryResolve(gamePid, out viewport))
                statusToast.ShowToast(text, isEnabled, viewport);
        }

        private void ApplyRepeaterEnabled(bool requested)
        {
            bool succeeded = repeater.SetEnabled(requested);
            if (!succeeded)
            {
                loadingUi = true;
                chkRepeaterEnabled.Checked = false;
                loadingUi = false;
                SetStatus("连发无法启用：" + repeater.GetStatus().LastError);
            }
            bool actualEnabled = chkRepeaterEnabled.Checked;
            settings.Current.Enabled = actualEnabled;
            try
            {
                settings.Save();
            }
            catch (Exception ex)
            {
                SetStatus("保存连发开关失败：" + ex.Message);
            }
            UpdateRepeaterSummary();
            if (uiInitialized && (succeeded || !actualEnabled))
                ShowToggleToast(actualEnabled ? "连发已开启" : "连发已关闭", actualEnabled);
        }

        private void ToggleRepeaterFromHotkey()
        {
            bool requested = !repeater.GetStatus().Enabled;
            loadingUi = true;
            chkRepeaterEnabled.Checked = requested;
            loadingUi = false;
            ApplyRepeaterEnabled(requested);
        }

        private void OnRepeaterSafetyDisabled(string reason)
        {
            PostUi(delegate
            {
                loadingUi = true;
                chkRepeaterEnabled.Checked = false;
                loadingUi = false;
                settings.Current.Enabled = false;
                try
                {
                    settings.Save();
                }
                catch
                {
                }
                SetStatus(reason);
                UpdateRepeaterSummary();
            });
        }

        private void UpdateRepeaterSummary()
        {
            RepeaterStatus status = repeater.GetStatus();
            if (status.InputReady)
            {
                lblInputSource.Text = "输入监听：已就绪";
                lblInputSource.ForeColor = Color.FromArgb(38, 137, 104);
            }
            else
            {
                lblInputSource.Text = "输入监听：未就绪";
                lblInputSource.ForeColor = Color.FromArgb(201, 82, 88);
            }
            if (!string.IsNullOrEmpty(status.LastError))
                lblRepeaterState.Text = status.LastError;
            else
            {
                string roleText = (currentCharacter != null && currentCharacter.Valid)
                    ? ("当前角色：" + currentCharacter.Name + "（" + JobCatalog.GetName(currentCharacter.JobId) + "）")
                    : "当前角色：未识别";
                lblRepeaterState.Text = status.Enabled
                    ? roleText + " · 连发运行中 · 生效 " + status.ActiveBindingCount + "/" + status.BindingCount +
                      " 个键位"
                    : roleText + " · 按 " + FormatRepeaterHotkey() + " 开关连发 · 键位与间隔（1–1000 ms）";
            }
            if (!status.InputReady)
            {
                ApplyHeaderStatus(headerRepeaterStatus, "连发：未就绪", Color.FromArgb(255, 154, 146));
            }
            else if (status.Enabled)
            {
                ApplyHeaderStatus(headerRepeaterStatus, "连发：运行中", Color.FromArgb(74, 222, 128));
            }
            else
            {
                ApplyHeaderStatus(headerRepeaterStatus, "连发：已关闭", Color.FromArgb(157, 173, 201));
            }
            stripRepeater.Text = status.Enabled
                ? "连发：开启（" + FormatRepeaterHotkey() + " 关闭）"
                : "连发：关闭（" + FormatRepeaterHotkey() + " 开启）";
            stripRepeater.ForeColor = status.Enabled
                ? Color.FromArgb(21, 140, 92) : Color.FromArgb(125, 140, 165);
            btnAddBinding.Enabled = settings.Current.Bindings.Count < AppSettings.MaxBindings;
            btnRemoveBinding.Enabled = settings.Current.Bindings.Count > 1;
        }

        private static void ApplyHeaderStatus(
            Label label,
            string text,
            Color foreColor)
        {
            if (label.Text != text)
                label.Text = text;
            if (label.ForeColor != foreColor)
                label.ForeColor = foreColor;
            if (label.BackColor != HeaderColor)
                label.BackColor = HeaderColor;
        }

        private void PostUi(Action action)
        {
            if (IsDisposed || Disposing)
                return;
            try
            {
                if (InvokeRequired)
                    BeginInvoke(action);
                else
                    action();
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void SetStatus(string message)
        {
            lblDpsStatus.Text = message ?? string.Empty;
        }

        private static string FormatInteger(double value)
        {
            double safe = SafeNonNegative(value);
            return Math.Round(safe).ToString("N0", CultureInfo.InvariantCulture);
        }

        private static string FormatCompact(double value)
        {
            double safe = SafeNonNegative(value);
            if (safe >= 100000000)
                return (safe / 100000000.0).ToString("0.00", CultureInfo.InvariantCulture) + "亿";
            if (safe >= 10000000)
                return (safe / 10000.0).ToString("0.0", CultureInfo.InvariantCulture) + "万";
            return Math.Round(safe).ToString("N0", CultureInfo.InvariantCulture);
        }

        private static string FormatDps(double value)
        {
            double safe = SafeNonNegative(value);
            if (safe >= 100000000)
                return (safe / 100000000.0).ToString("0.00", CultureInfo.InvariantCulture) + "亿";
            if (safe >= 10000000)
                return (safe / 10000.0).ToString("0.0", CultureInfo.InvariantCulture) + "万";
            if (safe >= 1000)
                return Math.Round(safe).ToString("N0", CultureInfo.InvariantCulture);
            return safe.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string FormatElapsed(double seconds)
        {
            double safe = SafeNonNegative(seconds);
            int totalSeconds = (int)Math.Floor(safe);
            int minutes = totalSeconds / 60;
            int remainSeconds = totalSeconds % 60;
            return minutes.ToString("00", CultureInfo.InvariantCulture) + ":" +
                   remainSeconds.ToString("00", CultureInfo.InvariantCulture);
        }

        private static double SafeNonNegative(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0)
                return 0;
            return value;
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!exitConfirmed && ShouldPromptForClose(e.CloseReason))
            {
                e.Cancel = true;
                if (closePromptOpen)
                    return;
                if (IsHandleCreated)
                    BeginInvoke(new Action(ShowCloseChoice));
                else
                    ShowCloseChoice();
                return;
            }
            CleanupForExit();
        }

        private static bool ShouldPromptForClose(CloseReason reason)
        {
            return reason != CloseReason.WindowsShutDown &&
                   reason != CloseReason.TaskManagerClosing &&
                   reason != CloseReason.ApplicationExitCall;
        }

        private void ShowCloseChoice()
        {
            if (closePromptOpen || IsDisposed || Disposing)
                return;
            closePromptOpen = true;
            CloseChoice choice = CloseChoice.Cancel;
            try
            {
                using (CloseChoiceDialog dialog = new CloseChoiceDialog())
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        choice = dialog.Choice;
                }
            }
            finally
            {
                closePromptOpen = false;
            }

            if (IsDisposed || Disposing)
                return;
            if (choice == CloseChoice.Exit)
            {
                exitConfirmed = true;
                Close();
            }
            else if (choice == CloseChoice.MinimizeToTray)
            {
                MinimizeToTray();
            }
        }

        private void MinimizeToTray()
        {
            if (!Visible)
                return;
            // Keep ShowInTaskbar unchanged while the form is visible. Toggling it
            // recreates the window handle and causes a visible flash before Hide.
            hiddenToTray = true;
            Hide();
            trayIcon.Visible = true;
        }

        private void OnTrayShow(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing)
                return;
            trayIcon.Visible = false;
            hiddenToTray = false;
            if (!Visible)
                Show();
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            ApplyDpsState(currentState);
        }

        private void OnTrayExit(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing || closePromptOpen)
                return;
            exitConfirmed = true;
            Close();
        }

        private void CleanupForExit()
        {
            if (cleanedUp)
                return;
            cleanedUp = true;
            Application.RemoveMessageFilter(bindingEditFilter);
            Interlocked.Exchange(ref dpsEnabled, 0);
            dpsTimer.Stop();
            jobTimer.Stop();
            overlayVisibilityTimer.Stop();
            hotkeyCaptureTimer.Stop();
            hotkeyFeedbackTimer.Stop();
            overlay.Hide();
            if (statusToast != null && !statusToast.IsDisposed)
                statusToast.Hide();
            trayIcon.Visible = false;
            trayIcon.DoubleClick -= OnTrayShow;
            trayIcon.Dispose();
            trayMenu.Dispose();
            repeater.PhysicalKeyChanged -= OnGlobalPhysicalKey;
            repeater.Dispose();
            settings.DisableOnExit();
            dpsBackend.CacheProgress -= OnDpsCacheProgress;
            dpsBackend.Dispose();
            overlay.Dispose();
            if (statusToast != null && !statusToast.IsDisposed)
                statusToast.Dispose();
        }

        private static Icon LoadApplicationIcon()
        {
            try
            {
                Icon extracted = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (extracted != null)
                    return extracted;
            }
            catch
            {
            }
            return (Icon)SystemIcons.Application.Clone();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && bindingEditFilter != null)
                Application.RemoveMessageFilter(bindingEditFilter);
            if (disposing && dropdownBoldFont != null)
                dropdownBoldFont.Dispose();
            if (disposing && dropdownNormalFont != null)
                dropdownNormalFont.Dispose();
            base.Dispose(disposing);
            if (disposing && applicationIcon != null)
                applicationIcon.Dispose();
        }
    }
}
