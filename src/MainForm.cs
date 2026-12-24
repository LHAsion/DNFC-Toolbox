using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace Dnfclf
{
    public sealed class MainForm : Form
    {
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
        private readonly DpsOverlayForm overlay;
        private readonly KeySpec dpsHotkey;
        private readonly KeySpec repeaterHotkey;
        private readonly Icon applicationIcon;
        private readonly NotifyIcon trayIcon;
        private readonly ContextMenuStrip trayMenu;

        private Label headerStatus;
        private Label lblDps;
        private Label lblTracked;
        private Label lblTotal;
        private Label lblElapsed;
        private Label lblMonsters;
        private Label lblDpsStatus;
        private Label lblRepeaterState;
        private Label lblInputSource;
        private Panel dpsStatusDot;
        private Button btnResetDps;
        private Button btnToggleDps;
        private CheckBox chkOverlay;
        private CheckBox chkRepeaterEnabled;
        private DataGridView gridPlayers;
        private DataGridView gridBindings;
        private Button btnAddBinding;
        private Button btnRemoveBinding;
        private ToolStripStatusLabel stripAdmin;
        private ToolStripStatusLabel stripBackend;
        private ToolStripStatusLabel stripRepeater;
        private ToolStripStatusLabel stripData;

        private DpsState currentState;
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

        public MainForm()
        {
            settings = new AppSettings();
            KeySpec configuredHotkey = null;
            KeyCatalog.TryGet(settings.Current.DpsHotkeyKeyCode, out configuredHotkey);
            dpsHotkey = configuredHotkey ??
                KeyCatalog.GetOrDefault(AppSettings.DefaultDpsHotkeyCode);
            repeaterHotkey = KeyCatalog.GetOrDefault(
                AppSettings.DefaultRepeaterHotkeyCode);
            repeater = new RepeaterEngine();
            dpsBackend = new DpsBackendClient();
            overlay = new DpsOverlayForm();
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
            trayIcon.Text = "DNFCLF 连发与 DPS";
            trayIcon.ContextMenuStrip = trayMenu;
            trayIcon.DoubleClick += OnTrayShow;
            trayIcon.Visible = false;
            dpsTimer = new System.Windows.Forms.Timer();
            currentState = DpsState.Offline("正在启动 DPS 采集…");

            Font = new Font("Microsoft YaHei UI", 9f);
            Text = "DNFCLF · 连发与 DPS";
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

            dpsTimer.Interval = 350;
            dpsTimer.Tick += OnDpsTimerTick;
            Shown += OnFormShown;
            FormClosing += OnFormClosing;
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
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 76;
            header.BackColor = HeaderColor;
            header.Padding = new Padding(24, 0, 24, 0);

            Label title = new Label();
            title.Text = "DNFCLF";
            title.Font = new Font("Segoe UI", 21f, FontStyle.Bold);
            title.ForeColor = Color.White;
            title.AutoSize = true;
            title.Location = new Point(24, 11);
            header.Controls.Add(title);

            Label subtitle = new Label();
            subtitle.Text = "原生连发引擎  ·  只读内存 DPS 采集";
            subtitle.Font = new Font("Microsoft YaHei UI", 9f);
            subtitle.ForeColor = Color.FromArgb(157, 173, 201);
            subtitle.AutoSize = true;
            subtitle.Location = new Point(163, 28);
            header.Controls.Add(subtitle);

            headerStatus = new Label();
            headerStatus.Text = "管理员模式";
            headerStatus.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            headerStatus.ForeColor = Color.FromArgb(112, 225, 212);
            headerStatus.TextAlign = ContentAlignment.MiddleRight;
            headerStatus.Dock = DockStyle.Right;
            headerStatus.Width = 280;
            header.Controls.Add(headerStatus);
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
            stripRepeater = new ToolStripStatusLabel("连发：关闭");
            stripData = new ToolStripStatusLabel("数据目录：" + settings.DataDirectory);
            stripData.Spring = true;
            stripData.TextAlign = ContentAlignment.MiddleRight;
            strip.Items.Add(stripAdmin);
            strip.Items.Add(new ToolStripSeparator());
            strip.Items.Add(stripBackend);
            strip.Items.Add(new ToolStripSeparator());
            strip.Items.Add(stripRepeater);
            strip.Items.Add(stripData);
            return strip;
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
            root.RowCount = 3;
            root.Padding = new Padding(4, 8, 4, 4);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 132f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            TableLayoutPanel cards = new TableLayoutPanel();
            cards.Dock = DockStyle.Fill;
            cards.ColumnCount = 5;
            cards.RowCount = 1;
            cards.Margin = new Padding(0);
            for (int i = 0; i < 5; i++)
                cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
            cards.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            cards.Controls.Add(CreateMetricCard("全队实时 DPS", out lblDps, AccentColor), 0, 0);
            cards.Controls.Add(CreateMetricCard("追踪伤害", out lblTracked, Color.FromArgb(239, 143, 61)), 1, 0);
            cards.Controls.Add(CreateMetricCard("全队累计伤害", out lblTotal, Color.FromArgb(120, 93, 224)), 2, 0);
            cards.Controls.Add(CreateMetricCard("有效战斗时间", out lblElapsed, Color.FromArgb(50, 151, 111)), 3, 0);
            cards.Controls.Add(CreateMetricCard("怪物数量", out lblMonsters, Color.FromArgb(219, 83, 106)), 4, 0);
            root.Controls.Add(cards, 0, 0);

            Panel actionBar = new Panel();
            actionBar.Dock = DockStyle.Fill;
            actionBar.BackColor = Color.White;
            actionBar.Margin = new Padding(6, 6, 6, 6);

            dpsStatusDot = new Panel();
            dpsStatusDot.Size = new Size(10, 10);
            dpsStatusDot.Location = new Point(18, 17);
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
            actions.Width = 410;
            actions.FlowDirection = FlowDirection.RightToLeft;
            actions.WrapContents = false;
            actions.Padding = new Padding(0, 8, 10, 0);
            actions.BackColor = Color.White;

            btnResetDps = CreateToolButton("重置统计");
            btnResetDps.Click += OnResetDps;
            actions.Controls.Add(btnResetDps);

            btnToggleDps = CreateToolButton("关闭 DPS（F12）");
            btnToggleDps.Width = 136;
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

            gridPlayers = CreatePlayersGrid();
            root.Controls.Add(gridPlayers, 0, 2);
            return root;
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
            valueLabel.Location = new Point(14, 46);
            valueLabel.Size = new Size(172, 55);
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
            grid.Columns.Add(CreateTextColumn("rank", "#", 48, DataGridViewContentAlignment.MiddleCenter));
            DataGridViewTextBoxColumn name = CreateTextColumn(
                "name", "玩家", 180, DataGridViewContentAlignment.MiddleLeft);
            name.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            name.MinimumWidth = 160;
            grid.Columns.Add(name);
            grid.Columns.Add(CreateTextColumn("damage", "累计伤害", 128, DataGridViewContentAlignment.MiddleRight));
            grid.Columns.Add(CreateTextColumn("share", "伤害占比", 86, DataGridViewContentAlignment.MiddleRight));
            grid.Columns.Add(CreateTextColumn("maxHit", "最高单次", 110, DataGridViewContentAlignment.MiddleRight));
            grid.Columns.Add(CreateTextColumn("combo", "最高连击", 86, DataGridViewContentAlignment.MiddleRight));
            grid.Columns.Add(CreateTextColumn("kills", "击杀", 68, DataGridViewContentAlignment.MiddleRight));
            grid.Columns.Add(CreateTextColumn("self", "本机", 58, DataGridViewContentAlignment.MiddleCenter));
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
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 118f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Panel intro = new Panel();
            intro.Dock = DockStyle.Fill;
            intro.BackColor = Color.White;
            intro.Margin = new Padding(6, 0, 6, 8);
            Label introTitle = new Label();
            introTitle.Text = "全局物理键连发";
            introTitle.Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
            introTitle.ForeColor = TextColor;
            introTitle.AutoSize = true;
            introTitle.Location = new Point(20, 16);
            intro.Controls.Add(introTitle);
            Label introText = new Label();
            introText.Text = "Raw Input 监听物理键，独立高精度线程定时，通过 Win32 SendInput 以扫描码发往当前前台窗口。\r\n" +
                             "仅 DNFC 在前台且绑定键按住约 200ms 后连发；点按、聊天或切到浏览器不会触发。F11 可开关连发。";
            introText.ForeColor = MutedColor;
            introText.AutoSize = false;
            introText.Location = new Point(22, 49);
            introText.Size = new Size(900, 54);
            introText.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            intro.Controls.Add(introText);
            root.Controls.Add(intro, 0, 0);

            Panel controlBar = new Panel();
            controlBar.Dock = DockStyle.Fill;
            controlBar.BackColor = Color.White;
            controlBar.Margin = new Padding(6, 0, 6, 8);
            chkRepeaterEnabled = new CheckBox();
            chkRepeaterEnabled.Text = "启用全局连发（F11 开关 · 启动默认开启）";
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
            root.Controls.Add(controlBar, 0, 1);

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
            gridBindings.Columns.Add(CreateTextColumn("key", "物理按键", 160, DataGridViewContentAlignment.MiddleLeft));
            DataGridViewTextBoxColumn intervalColumn = CreateTextColumn(
                "interval", "连发间隔（ms）", 220, DataGridViewContentAlignment.MiddleLeft);
            intervalColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            intervalColumn.MinimumWidth = 180;
            gridBindings.Columns.Add(intervalColumn);
            gridBindings.ReadOnly = false;
            gridBindings.Columns[0].ReadOnly = true;
            gridBindings.Columns[1].ReadOnly = false;
            gridBindings.CellEndEdit += OnBindingCellEndEdit;
            editor.Controls.Add(gridBindings);
            editor.Controls.SetChildIndex(gridBindings, 0);

            Panel tips = new Panel();
            tips.Dock = DockStyle.Bottom;
            tips.Height = 64;
            tips.Padding = new Padding(0, 10, 0, 0);
            Label tip = new Label();
            tip.Dock = DockStyle.Fill;
            tip.ForeColor = MutedColor;
            tip.Text = "间隔 ≤ 1 ms：按下与抬起在同一次 SendInput 中提交。\r\n" +
                       "间隔 > 1 ms：按住时长自动取 min(3 ms, max(1 ms, 间隔 ÷ 2))，相位漂移超过一周期时重新排程。";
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
            StartBackendEnsure();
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
                dpsStatusDot.BackColor = Color.FromArgb(230, 155, 50);
                lblDpsStatus.Text = progress;
                headerStatus.Text = "DPS 正在快速定位";
                headerStatus.ForeColor = Color.FromArgb(247, 202, 117);
                stripBackend.Text = "DPS：准备类型缓存";
                overlay.UpdateProgress(progress);
            });
        }

        private void ApplyDpsState(DpsState state)
        {
            if (state == null)
                state = DpsState.Offline("无 DPS 数据");
            currentState = state;
            UpdateOverlayPlacement(state);
            double teamTotal = CalculateTeamTotal(state);

            if (hiddenToTray)
            {
                overlay.UpdateState(state);
                UpdateOverlayVisibility(state);
                return;
            }

            lblDps.Text = FormatDps(state.dps);
            lblTracked.Text = FormatCompact(state.trackedDamage);
            lblTotal.Text = FormatCompact(teamTotal);
            lblElapsed.Text = FormatElapsed(state.elapsedSec);
            lblMonsters.Text = "已屏蔽";

            if (state.status == "disabled")
            {
                dpsStatusDot.BackColor = Color.FromArgb(106, 120, 140);
                lblDpsStatus.Text = string.IsNullOrEmpty(state.message)
                    ? "DPS 已关闭，按 F12 或点击“开启 DPS”重新开启" : state.message;
                headerStatus.Text = "DPS 已关闭";
                headerStatus.ForeColor = Color.FromArgb(157, 173, 201);
                stripBackend.Text = "DPS：关闭";
                stripBackend.ForeColor = Color.FromArgb(110, 121, 140);
            }
            else if (!state.ok)
            {
                bool waiting = state.status == "waiting" || state.status == "starting";
                if (waiting)
                {
                    dpsStatusDot.BackColor = Color.FromArgb(230, 155, 50);
                    lblDpsStatus.Text = string.IsNullOrEmpty(state.message)
                        ? "DPS 后端已连接，正在等待游戏数据…" : state.message;
                    bool gameNotRunning = state.status == "waiting";
                    headerStatus.Text = gameNotRunning
                        ? "DPS 等待游戏启动" : "DPS 已连接 · 正在定位";
                    headerStatus.ForeColor = Color.FromArgb(247, 202, 117);
                    stripBackend.Text = gameNotRunning
                        ? "DPS：等待游戏" : "DPS：已连接，正在定位";
                }
                else
                {
                    dpsStatusDot.BackColor = Color.FromArgb(224, 91, 104);
                    lblDpsStatus.Text = string.IsNullOrEmpty(state.message)
                        ? "DPS 后端未就绪" : state.message;
                    headerStatus.Text = "DPS 后端未就绪";
                    headerStatus.ForeColor = Color.FromArgb(255, 154, 146);
                    stripBackend.Text = "DPS：未连接";
                }
            }
            else if (!DpsModePolicy.IsDungeonActive(state))
            {
                dpsStatusDot.BackColor = Color.FromArgb(106, 120, 140);
                lblDpsStatus.Text = "城镇中 · DPS 已自动关闭，进入副本后自动开启";
                headerStatus.Text = "DPS 已自动关闭 · 城镇待机";
                headerStatus.ForeColor = Color.FromArgb(157, 173, 201);
                stripBackend.Text = "DPS：城镇待机";
                stripBackend.ForeColor = Color.FromArgb(110, 121, 140);
            }
            else
            {
                string timer = TimerStateLabel(state);
                if (state.totalDamage > 0)
                {
                    dpsStatusDot.BackColor = Color.FromArgb(35, 184, 117);
                    lblDpsStatus.Text = "实时读取中 · " + timer +
                        (state.processId > 0 ? " · DNFC PID " + state.processId : string.Empty);
                    headerStatus.Text = "DPS 实时连接 · " + timer;
                    headerStatus.ForeColor = Color.FromArgb(112, 225, 212);
                }
                else
                {
                    dpsStatusDot.BackColor = Color.FromArgb(48, 157, 205);
                    lblDpsStatus.Text = "已进入副本 · " + timer;
                    headerStatus.Text = "DPS 已自动开启";
                    headerStatus.ForeColor = Color.FromArgb(155, 204, 242);
                }
                stripBackend.Text = state.processId > 0
                    ? "DPS：已连接（PID " + state.processId + "）" : "DPS：已连接";
            }

            UpdatePlayerRows(state, teamTotal);
            overlay.UpdateState(state);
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
            bool show = IsDpsEnabled() &&
                settings.Current.OverlayEnabled &&
                DpsModePolicy.IsDungeonActive(state);
            if (show)
            {
                if (!overlay.Visible)
                    overlay.Show();
            }
            else if (overlay.Visible)
            {
                overlay.Hide();
            }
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

        private void OnGlobalPhysicalKey(int vk, int scan, bool extended, bool down)
        {
            if (repeaterHotkey != null &&
                repeaterHotkey.MatchesPhysical(vk, scan, extended))
            {
                if (!down)
                {
                    Interlocked.Exchange(ref repeaterHotkeyDown, 0);
                    return;
                }
                if (Interlocked.Exchange(ref repeaterHotkeyDown, 1) == 0)
                    PostUi(ToggleRepeaterFromHotkey);
                return;
            }
            if (dpsHotkey == null ||
                !dpsHotkey.MatchesPhysical(vk, scan, extended))
                return;
            if (!down)
            {
                Interlocked.Exchange(ref dpsHotkeyDown, 0);
                return;
            }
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
                            ? "DPS 已关闭，按 F12 或点击“开启 DPS”重新开启"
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
            btnToggleDps.Text = enabled
                ? "关闭 DPS（" + dpsHotkey.Label + "）"
                : "开启 DPS（" + dpsHotkey.Label + "）";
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
                gridBindings.Rows.Add(spec.Label, binding.IntervalMs.ToString(CultureInfo.InvariantCulture));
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
                if (string.Equals(selected.Code, dpsHotkey.Code,
                    StringComparison.OrdinalIgnoreCase))
                {
                    SetStatus(selected.Label + " 已用于关闭 DPS，不能再绑定连发");
                    return;
                }
                if (string.Equals(selected.Code, repeaterHotkey.Code,
                    StringComparison.OrdinalIgnoreCase))
                {
                    SetStatus(selected.Label + " 已用于开关连发，不能再绑定为连发键位");
                    return;
                }
                for (int i = 0; i < settings.Current.Bindings.Count; i++)
                {
                    if (string.Equals(settings.Current.Bindings[i].KeyCode, selected.Code,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        SetStatus("按键 " + selected.Label + " 已经绑定");
                        return;
                    }
                }
                BindingConfig binding = new BindingConfig();
                binding.KeyCode = selected.Code;
                binding.IntervalMs = AppSettings.DefaultIntervalMs;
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

        private void OnBindingCellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (loadingUi || e.RowIndex < 0 || e.ColumnIndex != 1 ||
                e.RowIndex >= settings.Current.Bindings.Count)
                return;
            object raw = gridBindings.Rows[e.RowIndex].Cells[1].Value;
            int value;
            if (!int.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                value = settings.Current.Bindings[e.RowIndex].IntervalMs;
            value = AppSettings.ClampInterval(value);
            gridBindings.Rows[e.RowIndex].Cells[1].Value =
                value.ToString(CultureInfo.InvariantCulture);
            if (settings.Current.Bindings[e.RowIndex].IntervalMs == value)
                return;
            settings.Current.Bindings[e.RowIndex].IntervalMs = value;
            SaveAndApplyBindings();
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

        private void ApplyRepeaterEnabled(bool requested)
        {
            if (!repeater.SetEnabled(requested))
            {
                loadingUi = true;
                chkRepeaterEnabled.Checked = false;
                loadingUi = false;
                SetStatus("连发无法启用：" + repeater.GetStatus().LastError);
            }
            settings.Current.Enabled = chkRepeaterEnabled.Checked;
            try
            {
                settings.Save();
            }
            catch (Exception ex)
            {
                SetStatus("保存连发开关失败：" + ex.Message);
            }
            UpdateRepeaterSummary();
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
                lblInputSource.Text = "输入监听：" + status.InputSource + " · 已就绪";
                lblInputSource.ForeColor = Color.FromArgb(38, 137, 104);
            }
            else
            {
                lblInputSource.Text = "输入监听：" + status.InputSource;
                lblInputSource.ForeColor = Color.FromArgb(201, 82, 88);
            }
            if (!string.IsNullOrEmpty(status.LastError))
                lblRepeaterState.Text = status.LastError;
            else
                lblRepeaterState.Text = status.Enabled
                    ? "连发运行中 · 监听 " + status.BindingCount + " 个键位 · 已注入 " +
                      status.PulseCount.ToString("N0") + " 次"
                    : "按 " + repeaterHotkey.Label + " 开关连发 · 键位与间隔（1–1000 ms）";
            stripRepeater.Text = status.Enabled
                ? "连发：开启 · " + status.InputSource + "（" + repeaterHotkey.Label + " 关闭）"
                : "连发：关闭（" + repeaterHotkey.Label + " 开启）";
            stripRepeater.ForeColor = status.Enabled
                ? Color.FromArgb(21, 140, 92) : Color.FromArgb(110, 121, 140);
            btnAddBinding.Enabled = settings.Current.Bindings.Count < AppSettings.MaxBindings;
            btnRemoveBinding.Enabled = settings.Current.Bindings.Count > 1;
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
            int minutes = (int)(safe / 60.0);
            double remain = safe - minutes * 60.0;
            return minutes.ToString("00", CultureInfo.InvariantCulture) + ":" +
                   remain.ToString("00.0", CultureInfo.InvariantCulture);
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
            Interlocked.Exchange(ref dpsEnabled, 0);
            dpsTimer.Stop();
            overlay.Hide();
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
            base.Dispose(disposing);
            if (disposing && applicationIcon != null)
                applicationIcon.Dispose();
        }
    }
}
