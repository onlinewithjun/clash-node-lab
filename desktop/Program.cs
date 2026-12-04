using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ClashNodeLabDesktop
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "应用无法启动。\r\n\r\n" + ex.Message,
                    "Clash 节点实验室",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private const string WindowTitle = "Clash 节点实验室";
        private readonly string _baseUrl;
        private readonly HttpClient _httpClient;
        private readonly JavaScriptSerializer _json;
        private readonly CancellationTokenSource _lifetime;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly System.Windows.Forms.Timer _searchDebounce;
        private readonly ToolTip _toolTip;
        private readonly Dictionary<string, RankingCardPanel> _rankingCards;
        private readonly HashSet<string> _selectedScanRegions;

        // Top bar & controls
        private Panel _topBar;
        private SegmentedControl _scopeSegment;
        private ModernComboBox _purposeCombo;
        private ModernComboBox _topKCombo;
        private ModernButton _scanButton;
        private ModernButton _stopButton;
        private ModernButton _refreshButton;
        private StageProgressPanel _progressPanel;
        private ModernNavBar _navBar;

        // Pages
        private Panel _pageHost;
        private Panel _resultsPage;
        private Panel _rankingsPage;
        private Panel _historyPage;

        // Results page controls
        private ModernComboBox _filterRegionCombo;
        private TextBox _searchBox;
        private ModernToggle _onlyUsableToggle;
        private Label _filterCountLabel;
        private ModernButton _toggleInspectorBtn;
        private BufferedDataGridView _resultsGrid;
        private NodeInspectorPanel _inspector;
        private ContextMenuStrip _gridMenu;
        private ToolStripMenuItem _menuCopy;
        private ContextMenuStrip _toolsMenu;
        private ToolStripMenuItem _menuTestSingle;
        private ToolStripMenuItem _menuSwitchNode;

        // Rankings & History controls
        private Label _rankingsHeaderLabel;
        private HistoryCardList _historyList;
        private BufferedDataGridView _historyGrid;

        // State
        private ApiState _state;
        private string _lastStateJson;
        private bool _connected;
        private bool _fullScanSupported;
        private bool _regionScanSupported;
        private bool _autoStartAttempted;
        private bool _closing;
        private bool _shown;
        private int _pollInFlight;
        private int _pollAgain;
        private int _mutationInFlight;
        private bool _updatingFilterCombo;
        private bool? _inspectorPreference;
        private Action _updateInspectorVisibility;
        private Label _resultsEmpty;
        private string _sortColumn = "latency";
        private bool _sortAscending = true;
        private double _maxBatchMbps = 1.0;
        private string _toastText;
        private DateTime _toastUntil = DateTime.MinValue;

        public MainForm()
        {
            _baseUrl = BuildBaseUrl();
            _json = new JavaScriptSerializer();
            _json.MaxJsonLength = int.MaxValue;
            _lifetime = new CancellationTokenSource();
            _pollTimer = new System.Windows.Forms.Timer { Interval = 1100 };
            _searchDebounce = new System.Windows.Forms.Timer { Interval = 180 };
            _toolTip = new ToolTip { AutoPopDelay = 16000, InitialDelay = 350, ReshowDelay = 120, ShowAlways = true };
            _rankingCards = new Dictionary<string, RankingCardPanel>(StringComparer.OrdinalIgnoreCase);
            _selectedScanRegions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _httpClient = CreateHttpClient();

            DoubleBuffered = true;
            BuildUi();

            _pollTimer.Tick += delegate { BeginPoll(); };
            _searchDebounce.Tick += delegate
            {
                _searchDebounce.Stop();
                RefreshResultsView();
            };
            Shown += MainFormShown;
            FormClosing += MainFormClosing;
            KeyDown += MainFormKeyDown;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyDarkTitleBar(Handle);
        }

        private static HttpClient CreateHttpClient()
        {
            HttpClientHandler handler = new HttpClientHandler
            {
                UseProxy = false,
                Proxy = null,
                UseCookies = false,
                AllowAutoRedirect = false
            };
            HttpClient client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ClashNodeLabDesktop", "2.0"));
            return client;
        }

        private static string BuildBaseUrl()
        {
            int port = 8765;
            string configured = Environment.GetEnvironmentVariable("CNL_PORT");
            int parsed;
            if (!string.IsNullOrWhiteSpace(configured)
                && int.TryParse(configured.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)
                && parsed > 0 && parsed <= 65535)
            {
                port = parsed;
            }
            return "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _closing = true;
                try { _pollTimer.Stop(); _pollTimer.Dispose(); } catch { }
                try { _searchDebounce.Stop(); _searchDebounce.Dispose(); } catch { }
                try { _lifetime.Cancel(); _lifetime.Dispose(); } catch { }
                try { _httpClient.Dispose(); } catch { }
                try { _toolTip.Dispose(); } catch { }
                if (_toolsMenu != null) _toolsMenu.Dispose();
            }
            base.Dispose(disposing);
        }

        private void BuildUi()
        {
            SuspendLayout();

            Text = WindowTitle;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1080, 700);
            ClientSize = new Size(1300, 840);
            BackColor = Theme.WindowBg;
            ForeColor = Theme.TextPrimary;
            Font = Theme.BodyFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            KeyPreview = true;

            _topBar = BuildTopBar();
            Panel controlBar = BuildControlBar();
            _progressPanel = new StageProgressPanel { Dock = DockStyle.Top };
            _progressPanel.ViewTop3Clicked += delegate { _navBar.SelectedIndex = 1; };

            _navBar = new ModernNavBar { Dock = DockStyle.Top };
            _navBar.SelectedIndexChanged += delegate { SwitchPage(_navBar.SelectedIndex); };

            _pageHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.ContentBg, Padding = new Padding(24, 14, 24, 20) };
            _resultsPage = BuildResultsPage();
            _rankingsPage = BuildRankingsPage();
            _historyPage = BuildHistoryPage();
            _pageHost.Controls.Add(_resultsPage);
            _pageHost.Controls.Add(_rankingsPage);
            _pageHost.Controls.Add(_historyPage);
            SwitchPage(0);

            Controls.Add(_pageHost);
            Controls.Add(_progressPanel);
            Controls.Add(controlBar);
            Controls.Add(_navBar);
            Controls.Add(_topBar);

            ResumeLayout(true);
        }

        private Panel BuildTopBar()
        {
            Panel bar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 66,
                BackColor = Theme.WindowBg
            };
            bar.Paint += TopBarPaint;
            return bar;
        }

        private void TopBarPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int w = _topBar.Width;
            int h = _topBar.Height;

            using (Pen border = new Pen(Theme.Border))
            {
                g.DrawLine(border, 0, h - 1, w, h - 1);
            }

            // A trace through three measured points.
            Rectangle logo = new Rectangle(24, (h - 32) / 2, 32, 32);
            Theme.FillRounded(g, logo, 9, Theme.SelectedBg);
            using (Pen trace = new Pen(Theme.Primary, 1.7F))
            using (SolidBrush point = new SolidBrush(Theme.Primary))
            {
                Point[] samples = { new Point(logo.X + 7, logo.Y + 21), new Point(logo.X + 14, logo.Y + 14), new Point(logo.X + 19, logo.Y + 17), new Point(logo.X + 25, logo.Y + 9) };
                g.DrawLines(trace, samples);
                foreach (Point sample in samples)
                    g.FillEllipse(point, sample.X - 2, sample.Y - 2, 4, 4);
            }

            Rectangle titleRect = new Rectangle(67, 0, 218, h);
            TextRenderer.DrawText(g, WindowTitle, Theme.AppTitleFont, titleRect, Theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // Service status pill
            BadgeSpec serviceBadge;
            if (_connected)
            {
                serviceBadge = new BadgeSpec("服务在线", SemanticTone.Success, string.Empty, true);
            }
            else if (_autoStartAttempted)
            {
                serviceBadge = new BadgeSpec("正在启动服务", SemanticTone.Warning, string.Empty, true);
            }
            else
            {
                serviceBadge = new BadgeSpec("连接中", SemanticTone.Neutral, string.Empty, true);
            }
            Theme.DrawPill(g, new Rectangle(274, (h - 24) / 2, 112, 24), serviceBadge, false);

            // Right-side live badges (Mode, TUN, Physical Interface)
            int rightX = w - 24;
            if (_state != null && _state.live != null)
            {
                LiveInfo live = _state.live;
                if (!string.IsNullOrWhiteSpace(live.@interface))
                {
                    rightX = DrawHeaderBadgeRight(g, rightX, h, "接口 " + live.@interface, SemanticTone.Neutral, false, true);
                }

                if (live.tun.HasValue)
                {
                    rightX = DrawHeaderBadgeRight(g, rightX, h, live.tun.Value ? "TUN 开" : "TUN 关", live.tun.Value ? SemanticTone.Success : SemanticTone.Neutral, live.tun.Value, false);
                }

                string mode = string.IsNullOrWhiteSpace(live.mode) ? "未知模式" : (live.mode == "rule" ? "规则模式" : (live.mode == "global" ? "全局模式" : live.mode));
                rightX = DrawHeaderBadgeRight(g, rightX, h, mode, SemanticTone.Info, false, false);
            }

            if (!string.IsNullOrEmpty(_toastText) && DateTime.UtcNow < _toastUntil)
            {
                int toastW = Math.Min(230, rightX - 410);
                Rectangle toastRect = new Rectangle(rightX - toastW - 12, (h - 24) / 2, toastW, 24);
                if (toastW > 80) Theme.DrawPill(g, toastRect, new BadgeSpec(_toastText, SemanticTone.Info, string.Empty, false), false);
            }
        }

        private static int DrawHeaderBadgeRight(Graphics g, int rightX, int barHeight, string text, SemanticTone tone, bool dot, bool mono)
        {
            Font font = mono ? Theme.MonoSmallFont : Theme.SmallBoldFont;
            int textW = TextRenderer.MeasureText(text, font).Width;
            int pillW = Math.Min(210, textW + (dot ? 36 : 24));
            int x = rightX - pillW;
            Rectangle rect = new Rectangle(x, (barHeight - 24) / 2, pillW, 24);
            Theme.FillRounded(g, rect, 12, Theme.SurfaceBg);
            Theme.DrawRounded(g, rect, 12, Theme.Border, 1F);
            int tx = x + 10;
            if (dot)
            {
                Color dotColor, bg, fg;
                Theme.GetSemanticColors(tone, out dotColor, out bg, out fg);
                using (SolidBrush b = new SolidBrush(dotColor))
                {
                    g.FillEllipse(b, tx, rect.Y + 9, 6, 6);
                }
                tx += 11;
            }
            TextRenderer.DrawText(g, text, font, new Rectangle(tx, rect.Y, rect.Right - tx - 8, rect.Height), Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return x - 8;
        }

        private Panel BuildControlBar()
        {
            Panel bar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 64,
                BackColor = Theme.ContentBg,
                Padding = new Padding(16, 13, 16, 13)
            };

            _scopeSegment = new SegmentedControl { Location = new Point(24, 14), Size = new Size(202, 36) };
            _scopeSegment.SegmentClicked += ScopeSegmentClicked;
            _scopeSegment.SelectedIndexChanged += delegate { UpdateScanButtonVisuals(); };

            Label purposeLbl = new Label
            {
                Text = "用途",
                ForeColor = Theme.TextSecondary,
                Font = Theme.SmallBoldFont,
                Location = new Point(248, 21),
                Size = new Size(34, 20),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _purposeCombo = new ModernComboBox { Location = new Point(286, 15), Size = new Size(124, 32) };
            _purposeCombo.Items.Add(new PurposeOption("overall", "综合"));
            _purposeCombo.Items.Add(new PurposeOption("chatgpt", "ChatGPT"));
            _purposeCombo.Items.Add(new PurposeOption("codex", "Codex"));
            _purposeCombo.Items.Add(new PurposeOption("antigravity", "Antigravity"));
            _purposeCombo.Items.Add(new PurposeOption("google", "Google"));
            _purposeCombo.Items.Add(new PurposeOption("download", "下载"));
            _purposeCombo.SelectedIndex = 0;

            Label topKLbl = new Label
            {
                Text = "复测上限",
                ForeColor = Theme.TextSecondary,
                Font = Theme.SmallBoldFont,
                Location = new Point(424, 21),
                Size = new Size(60, 20),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _topKCombo = new ModernComboBox { Location = new Point(488, 15), Size = new Size(64, 32) };
            _topKCombo.Items.AddRange(new object[] { 6, 8, 12, 16, 24 });
            _topKCombo.SelectedItem = 12;

            // Right-anchored action buttons
            _scanButton = new ModernButton
            {
                Text = "全地区测速",
                Variant = ButtonVariant.Primary,
                Size = new Size(184, 36),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Enabled = false
            };
            _scanButton.Click += delegate { StartScan(); };

            _stopButton = new ModernButton
            {
                Text = "停止测速",
                Variant = ButtonVariant.Danger,
                Size = new Size(78, 36),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Enabled = false
            };
            _stopButton.Click += delegate { StopActiveRun(); };

            _refreshButton = new ModernButton
            {
                Text = "刷新状态",
                Variant = ButtonVariant.Secondary,
                Size = new Size(88, 36),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _refreshButton.Click += delegate { BeginPoll(); };
            _toolsMenu = BuildToolsMenu();
            ModernButton tools = new ModernButton { Text = "更多操作", Size = new Size(88, 36) };
            tools.Click += delegate { _toolsMenu.Show(tools, new Point(0, tools.Height)); };
            bar.Controls.Add(tools);
            _toolTip.SetToolTip(_topKCombo, "全地区或按地区测速时，进入站点与下载复测的最多节点数。");

            bar.Resize += delegate
            {
                int r = bar.ClientSize.Width - 24;
                _scanButton.Location = new Point(r - _scanButton.Width, 13);
                _stopButton.Location = new Point(_scanButton.Left - 8 - _stopButton.Width, 13);
                _refreshButton.Location = new Point(_stopButton.Left - 8 - _refreshButton.Width, 13);
                tools.Location = new Point(_refreshButton.Left - 8 - tools.Width, 13);
            };

            bar.Controls.Add(_scopeSegment);
            bar.Controls.Add(purposeLbl);
            bar.Controls.Add(_purposeCombo);
            bar.Controls.Add(topKLbl);
            bar.Controls.Add(_topKCombo);
            bar.Controls.Add(_refreshButton);
            bar.Controls.Add(_stopButton);
            bar.Controls.Add(_scanButton);
            return bar;
        }

        private Panel BuildResultsPage()
        {
            Panel page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.ContentBg };

            Panel filterBar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Theme.ContentBg };
            Label heading = PageHeading("节点结果");

            Label regLbl = new Label
            {
                Text = "筛选地区",
                ForeColor = Theme.TextSecondary,
                Font = Theme.SmallBoldFont,
                Location = new Point(0, 10),
                Size = new Size(58, 24),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _filterRegionCombo = new ModernComboBox { Location = new Point(62, 6), Size = new Size(146, 30) };
            _filterRegionCombo.Items.Add(new PurposeOption(string.Empty, "全部地区"));
            _filterRegionCombo.SelectedIndex = 0;
            _filterRegionCombo.SelectedIndexChanged += delegate
            {
                if (!_updatingFilterCombo) RefreshResultsView();
            };

            Panel searchHost = new Panel
            {
                Location = new Point(220, 6),
                Size = new Size(216, 30),
                BackColor = Theme.SurfaceBg,
                Padding = new Padding(8, 5, 8, 5)
            };
            searchHost.Paint += delegate(object s, PaintEventArgs pe)
            {
                Theme.DrawRounded(pe.Graphics, searchHost.ClientRectangle, 6, _searchBox.Focused ? Theme.Primary : Theme.BorderStrong, 1F);
            };

            _searchBox = new TextBox
            {
                Dock = DockStyle.Fill,
                AccessibleName = "搜索节点名称",
                BorderStyle = BorderStyle.None,
                BackColor = Theme.SurfaceBg,
                ForeColor = Theme.TextPrimary,
                Font = Theme.BodyFont
            };
            _searchBox.HandleCreated += delegate { SendMessage(_searchBox.Handle, 0x1501, IntPtr.Zero, "搜索节点名称"); };
            _searchBox.TextChanged += delegate
            {
                _searchDebounce.Stop();
                _searchDebounce.Start();
            };
            _searchBox.KeyDown += delegate(object s, KeyEventArgs ke)
            {
                if (ke.KeyCode == Keys.Escape && !string.IsNullOrEmpty(_searchBox.Text))
                {
                    _searchBox.Text = string.Empty;
                    ke.SuppressKeyPress = true;
                }
            };
            _searchBox.GotFocus += delegate { searchHost.Invalidate(); };
            _searchBox.LostFocus += delegate { searchHost.Invalidate(); };
            searchHost.Controls.Add(_searchBox);

            _onlyUsableToggle = new ModernToggle
            {
                Text = "仅看可用",
                Location = new Point(450, 9),
                Size = new Size(106, 24)
            };
            _onlyUsableToggle.CheckedChanged += delegate { RefreshResultsView(); };

            _toggleInspectorBtn = new ModernButton
            {
                Text = "隐藏详情",
                Variant = ButtonVariant.Secondary,
                Size = new Size(84, 30),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _filterCountLabel = new Label
            {
                Text = "显示 0 / 0",
                ForeColor = Theme.TextMuted,
                Font = Theme.MonoSmallFont,
                TextAlign = ContentAlignment.MiddleRight,
                Size = new Size(150, 24),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };

            filterBar.Resize += delegate
            {
                _toggleInspectorBtn.Location = new Point(filterBar.ClientSize.Width - _toggleInspectorBtn.Width, 6);
                _filterCountLabel.Location = new Point(_toggleInspectorBtn.Left - 12 - _filterCountLabel.Width, 9);
            };

            filterBar.Controls.Add(regLbl);
            filterBar.Controls.Add(_filterRegionCombo);
            filterBar.Controls.Add(searchHost);
            filterBar.Controls.Add(_onlyUsableToggle);
            filterBar.Controls.Add(_filterCountLabel);
            filterBar.Controls.Add(_toggleInspectorBtn);

            // Split main area: Grid (Fill) + Inspector (Right)
            Panel mainArea = new Panel { Dock = DockStyle.Fill, BackColor = Theme.ContentBg };

            _inspector = new NodeInspectorPanel { Dock = DockStyle.Right, Width = 324 };
            _inspector.CopyRequested += delegate(object s, RowView v) { CopyNodeName(v); };
            _inspector.SwitchRequested += delegate(object s, RowView v) { SwitchToNode(v); };

            Panel spacer = new Panel { Dock = DockStyle.Right, Width = 14, BackColor = Theme.ContentBg };
            _updateInspectorVisibility = delegate
            {
                bool visible = _inspectorPreference ?? mainArea.ClientSize.Width >=
                    _inspector.Width + spacer.Width + 830;
                _inspector.Visible = spacer.Visible = visible;
                _toggleInspectorBtn.Text = visible ? "隐藏详情" : "显示详情";
            };
            mainArea.Resize += delegate { _updateInspectorVisibility(); };
            _toggleInspectorBtn.Click += delegate
            {
                _inspectorPreference = !_inspector.Visible;
                _updateInspectorVisibility();
            };

            Panel gridCard = new Panel { Dock = DockStyle.Fill, BackColor = Theme.SurfaceBg, Padding = new Padding(1) };
            gridCard.Paint += delegate(object s, PaintEventArgs pe)
            {
                Theme.DrawRounded(pe.Graphics, new Rectangle(0, 0, gridCard.Width, gridCard.Height), 10, Theme.Border, 1F);
            };

            _resultsGrid = CreateDarkGrid("resultsGrid", true);
            _resultsEmpty = new Label
            {
                Dock = DockStyle.Fill, BackColor = Theme.SurfaceBg, ForeColor = Theme.TextSecondary,
                Font = Theme.BodyFont, TextAlign = ContentAlignment.MiddleCenter, Text = "正在加载节点…"
            };
            _resultsGrid.SelectionChanged += delegate { SyncInspectorFromGrid(); };
            _resultsGrid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs ce)
            {
                if (ce.RowIndex >= 0 && ce.RowIndex < _resultsGrid.RowCount)
                {
                    RowView v = _resultsGrid.Rows[ce.RowIndex].Tag as RowView;
                    if (v != null) CopyNodeName(v);
                }
            };
            _resultsGrid.ColumnHeaderMouseClick += ResultsGridColumnHeaderClick;

            BuildGridContextMenu();
            _resultsGrid.ContextMenuStrip = _gridMenu;
            _resultsGrid.CellMouseDown += delegate(object s, DataGridViewCellMouseEventArgs me)
            {
                if (me.Button == MouseButtons.Right && me.RowIndex >= 0 && me.RowIndex < _resultsGrid.RowCount)
                {
                    _resultsGrid.ClearSelection();
                    _resultsGrid.Rows[me.RowIndex].Selected = true;
                    _resultsGrid.CurrentCell = _resultsGrid.Rows[me.RowIndex].Cells["node"];
                }
            };

            gridCard.Controls.Add(_resultsEmpty);
            gridCard.Controls.Add(_resultsGrid);
            _resultsEmpty.BringToFront();
            mainArea.Controls.Add(gridCard);
            mainArea.Controls.Add(spacer);
            mainArea.Controls.Add(_inspector);

            page.Controls.Add(mainArea);
            page.Controls.Add(filterBar);
            page.Controls.Add(heading);
            _updateInspectorVisibility();
            return page;
        }

        private static Label PageHeading(string text)
        {
            return new Label
            {
                Dock = DockStyle.Top, Height = 43, Text = text, Font = Theme.PageTitleFont,
                ForeColor = Theme.TextPrimary, TextAlign = ContentAlignment.MiddleLeft
            };
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, string text);

        private void BuildGridContextMenu()
        {
            _gridMenu = new ContextMenuStrip
            {
                BackColor = Theme.SurfaceBg,
                ForeColor = Theme.TextPrimary,
                ShowImageMargin = false
            };
            ToolStripMenuItem details = new ToolStripMenuItem("查看节点详情");
            details.Click += delegate { ShowInspector(); };
            _menuCopy = new ToolStripMenuItem("复制节点名");
            _menuCopy.Click += delegate { CopyNodeName(GetSelectedRowView(_resultsGrid)); };
            _menuTestSingle = new ToolStripMenuItem("仅测此节点（定向深测）");
            _menuTestSingle.Click += delegate { StartSingleNodeTest(GetSelectedRowView(_resultsGrid)); };
            _menuSwitchNode = new ToolStripMenuItem("切换到此节点");
            _menuSwitchNode.Click += delegate { SwitchToNode(GetSelectedRowView(_resultsGrid)); };

            _gridMenu.Items.Add(details);
            _gridMenu.Items.Add(_menuCopy);
            _gridMenu.Items.Add(_menuTestSingle);
            _gridMenu.Items.Add(_menuSwitchNode);
            _gridMenu.Opening += delegate
            {
                RowView selected = GetSelectedRowView(_resultsGrid);
                bool hasRow = selected != null;
                details.Enabled = hasRow;
                _menuCopy.Enabled = hasRow;
                _menuTestSingle.Enabled = hasRow && _connected && !IsRunActive();
                bool sw = _state != null && _state.live != null && _state.live.switchesEnabled.GetValueOrDefault();
                _menuSwitchNode.Visible = sw;
                _menuSwitchNode.Enabled = hasRow && sw && !IsRunActive();
            };
        }

        private Panel BuildRankingsPage()
        {
            Panel page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.ContentBg };

            _rankingsHeaderLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 30,
                Text = "完成测速后，这里会显示每个用途的前三名。",
                ForeColor = Theme.TextSecondary,
                Font = Theme.SmallFont,
                TextAlign = ContentAlignment.MiddleLeft
            };

            TableLayoutPanel grid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                RowCount = 3,
                BackColor = Theme.ContentBg,
                Padding = new Padding(0, 4, 0, 0)
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333F));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333F));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333F));

            AddRankingCard(grid, "overall", "综合表现", 0, 0);
            AddRankingCard(grid, "chatgpt", "ChatGPT", 1, 0);
            AddRankingCard(grid, "codex", "Codex", 0, 1);
            AddRankingCard(grid, "antigravity", "Antigravity", 1, 1);
            AddRankingCard(grid, "google", "Google", 0, 2);
            AddRankingCard(grid, "download", "下载速率", 1, 2);

            Panel scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            scroll.Controls.Add(grid);
            scroll.Resize += delegate { grid.Height = Math.Max(scroll.ClientSize.Height, 514); };
            grid.Height = 514;
            page.Controls.Add(scroll);
            page.Controls.Add(_rankingsHeaderLabel);
            page.Controls.Add(PageHeading("用途排行"));
            return page;
        }

        private void AddRankingCard(TableLayoutPanel grid, string purpose, string title, int col, int row)
        {
            RankingCardPanel card = new RankingCardPanel(purpose, title)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(col == 0 ? 0 : 8, row == 0 ? 0 : 8, col == 0 ? 8 : 0, row == 2 ? 0 : 8)
            };
            card.EntryClicked += delegate(object s, RankEntry entry)
            {
                if (entry != null && !string.IsNullOrEmpty(entry.nodeId))
                {
                    JumpToNode(entry.nodeId);
                }
            };
            card.EntryDoubleClicked += delegate(object s, RankEntry entry)
            {
                if (entry != null && !string.IsNullOrEmpty(entry.name))
                {
                    CopyText(entry.name);
                }
            };
            grid.Controls.Add(card, col, row);
            _rankingCards[purpose] = card;
        }

        private Panel BuildHistoryPage()
        {
            Panel page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.ContentBg };

            Panel leftPane = new Panel { Dock = DockStyle.Left, Width = 310, BackColor = Theme.ContentBg, Padding = new Padding(0, 0, 12, 0) };
            Label heading = new Label
            {
                Dock = DockStyle.Top,
                Height = 28,
                Text = "最近测速批次",
                Font = Theme.SectionTitleFont,
                ForeColor = Theme.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft
            };

            Panel historyScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            _historyList = new HistoryCardList { Dock = DockStyle.Top, Height = 76 };
            historyScroll.Controls.Add(_historyList);
            _historyList.BatchSelected += delegate(object s, BatchInfo b) { ShowHistoryBatch(b); };

            leftPane.Controls.Add(historyScroll);
            leftPane.Controls.Add(heading);

            Panel rightCard = new Panel { Dock = DockStyle.Fill, BackColor = Theme.SurfaceBg, Padding = new Padding(1) };
            rightCard.Paint += delegate(object s, PaintEventArgs pe)
            {
                Theme.DrawRounded(pe.Graphics, new Rectangle(0, 0, rightCard.Width, rightCard.Height), 10, Theme.Border, 1F);
            };
            _historyGrid = CreateDarkGrid("historyGrid", false);
            _historyGrid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs ce)
            {
                if (ce.RowIndex >= 0 && ce.RowIndex < _historyGrid.RowCount)
                {
                    RowView v = _historyGrid.Rows[ce.RowIndex].Tag as RowView;
                    if (v != null) CopyNodeName(v);
                }
            };
            rightCard.Controls.Add(_historyGrid);

            page.Controls.Add(rightCard);
            page.Controls.Add(leftPane);
            page.Controls.Add(PageHeading("测速历史"));
            return page;
        }

        private BufferedDataGridView CreateDarkGrid(string name, bool sortable)
        {
            BufferedDataGridView grid = new BufferedDataGridView
            {
                Name = name,
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToOrderColumns = false,
                AllowUserToResizeRows = false,
                AllowUserToResizeColumns = true,
                MultiSelect = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = Theme.SurfaceBg,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = Theme.Border,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                EnableHeadersVisualStyles = false,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = 34,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
                ScrollBars = ScrollBars.Both,
                ShowCellToolTips = true,
                ShowCellErrors = false,
                ShowRowErrors = false,
                EditMode = DataGridViewEditMode.EditProgrammatically
            };

            grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.ContentBg;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TextSecondary;
            grid.ColumnHeadersDefaultCellStyle.Font = Theme.SmallBoldFont;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(5, 0, 5, 0);
            grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.ContentBg;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Theme.TextPrimary;

            grid.DefaultCellStyle.BackColor = Theme.SurfaceBg;
            grid.DefaultCellStyle.ForeColor = Theme.TextPrimary;
            grid.DefaultCellStyle.SelectionBackColor = Theme.SelectedBg;
            grid.DefaultCellStyle.SelectionForeColor = Theme.TextPrimary;
            grid.DefaultCellStyle.Font = Theme.BodyFont;
            grid.DefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Theme.ZebraBg;
            grid.RowTemplate.Height = 32;

            AddGridCol(grid, "rank", "序", 36, 32F, DataGridViewContentAlignment.MiddleCenter);
            AddGridCol(grid, "node", "节点名称", 160, 210F, DataGridViewContentAlignment.MiddleLeft);
            AddGridCol(grid, "region", "地区", 52, 52F, DataGridViewContentAlignment.MiddleCenter);
            AddGridCol(grid, "latency", "延迟", 76, 72F, DataGridViewContentAlignment.MiddleRight);
            AddGridCol(grid, "download", "下载速率", 86, 84F, DataGridViewContentAlignment.MiddleRight);
            AddGridCol(grid, "chatgpt", "ChatGPT", 78, 76F, DataGridViewContentAlignment.MiddleCenter);
            AddGridCol(grid, "codex", "Codex", 76, 74F, DataGridViewContentAlignment.MiddleCenter);
            AddGridCol(grid, "antigravity", "Antigravity", 84, 82F, DataGridViewContentAlignment.MiddleCenter);
            AddGridCol(grid, "google", "Google", 76, 74F, DataGridViewContentAlignment.MiddleCenter);
            AddGridCol(grid, "status", "状态", 84, 82F, DataGridViewContentAlignment.MiddleCenter);

            foreach (string key in new string[] { "rank", "node" })
            {
                grid.Columns[key].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                grid.Columns[key].Width = key == "rank" ? 38 : 180;
                grid.Columns[key].Frozen = true;
            }
            grid.CellPainting += GridCellPainting;
            return grid;
        }

        private static void AddGridCol(DataGridView grid, string name, string header, int minW, float weight, DataGridViewContentAlignment align)
        {
            DataGridViewTextBoxColumn col = new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = header,
                MinimumWidth = minW,
                FillWeight = weight,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                SortMode = DataGridViewColumnSortMode.Programmatic,
                ReadOnly = true
            };
            col.DefaultCellStyle.Alignment = align;
            col.HeaderCell.Style.Alignment = align;
            grid.Columns.Add(col);
        }

        private void GridCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            BufferedDataGridView grid = sender as BufferedDataGridView;
            if (grid == null || e.RowIndex < 0 || e.ColumnIndex < 0) return;

            RowView view = grid.Rows[e.RowIndex].Tag as RowView;
            if (view == null) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            bool selected = grid.Rows[e.RowIndex].Selected;
            bool hovered = grid.HoveredRowIndex == e.RowIndex;
            Color bg = selected ? Theme.SelectedBg : (hovered ? Theme.HoverBg : (e.RowIndex % 2 == 1 ? Theme.ZebraBg : Theme.SurfaceBg));

            using (SolidBrush bgBrush = new SolidBrush(bg))
            {
                g.FillRectangle(bgBrush, e.CellBounds);
            }
            using (Pen sep = new Pen(Theme.Border))
            {
                g.DrawLine(sep, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);
            }

            if (selected && e.ColumnIndex == 0)
            {
                using (SolidBrush accent = new SolidBrush(Theme.Primary))
                {
                    g.FillRectangle(accent, e.CellBounds.Left, e.CellBounds.Top, 3, e.CellBounds.Height);
                }
            }

            string col = grid.Columns[e.ColumnIndex].Name;
            RowInfo row = view.Result;

            if (col == "rank")
            {
                if (view.IsCurrent)
                {
                    using (SolidBrush current = new SolidBrush(Theme.Cyan))
                        g.FillEllipse(current, e.CellBounds.X + (e.CellBounds.Width - 6) / 2, e.CellBounds.Y + (e.CellBounds.Height - 6) / 2, 6, 6);
                }
                else
                {
                    string rank = view.RankIndex.ToString(CultureInfo.InvariantCulture);
                    TextRenderer.DrawText(g, rank, Theme.MonoSmallFont, e.CellBounds, Theme.TextMuted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                e.Handled = true;
                return;
            }

            if (col == "node")
            {
                Rectangle tr = new Rectangle(e.CellBounds.X + 8, e.CellBounds.Y, e.CellBounds.Width - 12, e.CellBounds.Height);
                TextRenderer.DrawText(g, view.Name ?? "—", view.IsCurrent ? Theme.BodyBoldFont : Theme.BodyFont, tr, view.IsCurrent ? Theme.Cyan : Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                e.Handled = true;
                return;
            }

            if (col == "region")
            {
                Rectangle pill = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - 40) / 2, e.CellBounds.Y + (e.CellBounds.Height - 20) / 2, 40, 20);
                Theme.FillRounded(g, pill, 6, Theme.NeutralBg);
                TextRenderer.DrawText(g, LabFormat.RegionShortLabel(view.Region), Theme.MonoSmallFont, pill, Theme.TextSecondary, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                e.Handled = true;
                return;
            }

            if (col == "latency")
            {
                double? ms = row != null && row.health != null ? row.health.p50 : null;
                if (ms.HasValue)
                {
                    Color dotColor = Theme.LatencyColor(ms);
                    int barWidth = Math.Max(3, (int)Math.Round((e.CellBounds.Width - 16) * Math.Min(1, Math.Max(0, ms.Value) / 1500)));
                    Theme.FillRounded(g, new Rectangle(e.CellBounds.X + 8, e.CellBounds.Bottom - 6, barWidth, 3), 1, dotColor);
                    Rectangle tr = new Rectangle(e.CellBounds.X + 6, e.CellBounds.Y, e.CellBounds.Width - 14, e.CellBounds.Height - 4);
                    TextRenderer.DrawText(g, ms.Value.ToString("0", CultureInfo.InvariantCulture) + " ms", Theme.MonoFont, tr, Theme.TextPrimary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                else
                {
                    TextRenderer.DrawText(g, "—", Theme.MonoFont, e.CellBounds, Theme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                e.Handled = true;
                return;
            }

            if (col == "download")
            {
                double? mbps = row != null && row.download != null ? row.download.mbps : null;
                if (mbps.HasValue)
                {
                    Rectangle tr = new Rectangle(e.CellBounds.X + 6, e.CellBounds.Y, e.CellBounds.Width - 14, e.CellBounds.Height - 4);
                    TextRenderer.DrawText(g, mbps.Value.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps", Theme.MonoFont, tr, Theme.TextPrimary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    double ratio = Math.Min(1.0, mbps.Value / Math.Max(1.0, _maxBatchMbps));
                    int barW = Math.Max(4, (int)Math.Round((e.CellBounds.Width - 16) * ratio));
                    Theme.FillRounded(g, new Rectangle(e.CellBounds.X + 8, e.CellBounds.Bottom - 6, barW, 3), 1, Theme.Primary);
                }
                else
                {
                    TextRenderer.DrawText(g, "—", Theme.MonoFont, e.CellBounds, Theme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                e.Handled = true;
                return;
            }

            if (col == "chatgpt" || col == "codex" || col == "antigravity" || col == "google")
            {
                SitesInfo sites = row == null ? null : row.sites;
                SiteInfo site = col == "chatgpt" ? (sites == null ? null : sites.chatgpt)
                    : col == "codex" ? (sites == null ? null : sites.codex)
                    : col == "antigravity" ? (sites == null ? null : sites.antigravity)
                    : (sites == null ? null : sites.google);
                BadgeSpec badge = LabFormat.SiteBadge(LabFormat.PurposeLabel(col), site);
                if (badge.Text == "—")
                {
                    TextRenderer.DrawText(g, "—", Theme.MonoFont, e.CellBounds, Theme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                else
                {
                    int pw = Math.Min(e.CellBounds.Width - 10, 74);
                    Rectangle pill = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - pw) / 2, e.CellBounds.Y + (e.CellBounds.Height - 22) / 2, pw, 22);
                    Theme.DrawPill(g, pill, badge, badge.Tone == SemanticTone.Success);
                }
                e.Handled = true;
                return;
            }

            if (col == "status")
            {
                BadgeSpec badge = LabFormat.RowStatusBadge(view);
                int pw = Math.Min(e.CellBounds.Width - 10, 78);
                Rectangle pill = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - pw) / 2, e.CellBounds.Y + (e.CellBounds.Height - 22) / 2, pw, 22);
                Theme.DrawPill(g, pill, badge, false);
                e.Handled = true;
                return;
            }
        }

        private void SwitchPage(int index)
        {
            _resultsPage.Visible = index == 0;
            _rankingsPage.Visible = index == 1;
            _historyPage.Visible = index == 2;
        }

        private void MainFormShown(object sender, EventArgs e)
        {
            if (_shown) return;
            _shown = true;
            _pollTimer.Start();
            BeginPoll();
        }

        private void MainFormClosing(object sender, FormClosingEventArgs e)
        {
            _closing = true;
            _pollTimer.Stop();
            try { _lifetime.Cancel(); } catch { }
        }

        private void MainFormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F5)
            {
                e.SuppressKeyPress = true;
                StartScan();
                return;
            }
            if (e.KeyCode == Keys.Escape && !_searchBox.Focused)
            {
                e.SuppressKeyPress = true;
                StopActiveRun();
                return;
            }
            if (e.Control && e.KeyCode == Keys.F)
            {
                e.SuppressKeyPress = true;
                _navBar.SelectedIndex = 0;
                _searchBox.Focus();
                _searchBox.SelectAll();
                return;
            }
            if (e.Control && e.KeyCode == Keys.R)
            {
                e.SuppressKeyPress = true;
                BeginPoll();
                return;
            }
            if (e.Control && e.KeyCode == Keys.C && !_searchBox.Focused)
            {
                RowView v = GetSelectedRowView(_navBar.SelectedIndex == 2 ? _historyGrid : _resultsGrid);
                if (v != null)
                {
                    e.SuppressKeyPress = true;
                    CopyNodeName(v);
                }
                return;
            }
            if (e.Control && e.KeyCode == Keys.D1) { e.SuppressKeyPress = true; _navBar.SelectedIndex = 0; }
            if (e.Control && e.KeyCode == Keys.D2) { e.SuppressKeyPress = true; _navBar.SelectedIndex = 1; }
            if (e.Control && e.KeyCode == Keys.D3) { e.SuppressKeyPress = true; _navBar.SelectedIndex = 2; }
        }

        private void ScopeSegmentClicked(object sender, int index)
        {
            if (index == 1)
            {
                ShowRegionPicker();
            }
            else
            {
                UpdateScanButtonVisuals();
            }
        }

        private List<RegionBucket> BuildRegionBuckets()
        {
            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (_state != null && _state.nodes != null)
            {
                foreach (NodeInfo node in _state.nodes)
                {
                    if (node == null) continue;
                    string code = LabFormat.NormalizeRegion(node.region);
                    if (code == "HK") continue;
                    int c;
                    counts.TryGetValue(code, out c);
                    counts[code] = c + 1;
                }
            }

            string[] order = new string[] { "JP", "TW", "SG", "US", "OTHER", "UNKNOWN" };
            List<RegionBucket> buckets = new List<RegionBucket>();
            HashSet<string> added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string code in order)
            {
                int c;
                if (counts.TryGetValue(code, out c) && c > 0)
                {
                    buckets.Add(new RegionBucket { Code = code, Label = LabFormat.RegionFullLabel(code), Count = c });
                    added.Add(code);
                }
            }

            foreach (KeyValuePair<string, int> kv in counts.OrderByDescending(k => k.Value))
            {
                if (!added.Contains(kv.Key) && kv.Value > 0)
                {
                    buckets.Add(new RegionBucket { Code = kv.Key, Label = LabFormat.RegionFullLabel(kv.Key), Count = kv.Value });
                }
            }
            return buckets;
        }

        private void ShowRegionPicker()
        {
            List<RegionBucket> buckets = BuildRegionBuckets();
            if (buckets.Count == 0)
            {
                ShowToast("暂无可选地区");
                _scopeSegment.SelectedIndex = 0;
                return;
            }

            Point screenPt = _scopeSegment.PointToScreen(new Point(0, _scopeSegment.Height + 6));
            using (RegionPickerForm popup = new RegionPickerForm(buckets, _selectedScanRegions))
            {
                popup.Location = screenPt;
                popup.ShowDialog(this);
                _selectedScanRegions.Clear();
                foreach (string r in popup.SelectedRegions) _selectedScanRegions.Add(r);
            }

            if (_selectedScanRegions.Count == 0)
            {
                _scopeSegment.SelectedIndex = 0;
            }
            UpdateScanButtonVisuals();
        }

        private void UpdateScanButtonVisuals()
        {
            int totalNodes = _state != null && _state.nodes != null ? _state.nodes.Count : 0;
            bool running = IsRunActive();
            bool regionMode = _scopeSegment.SelectedIndex == 1 && _selectedScanRegions.Count > 0;

            if (regionMode)
            {
                int matched = 0;
                if (_state != null && _state.nodes != null)
                {
                    foreach (NodeInfo n in _state.nodes)
                    {
                        if (n != null && _selectedScanRegions.Contains(LabFormat.NormalizeRegion(n.region))) matched++;
                    }
                }
                string first = _selectedScanRegions.First();
                string segText = _selectedScanRegions.Count == 1
                    ? LabFormat.RegionChineseName(first) + " ▾"
                    : _selectedScanRegions.Count.ToString(CultureInfo.InvariantCulture) + " 地区 ▾";
                _scopeSegment.SetItems("全地区", segText);
                _scanButton.Text = running
                    ? "测速中…"
                    : (_selectedScanRegions.Count == 1
                        ? "测速 · " + LabFormat.RegionChineseName(first) + " (" + matched + ")"
                        : "测速 · " + _selectedScanRegions.Count + " 地区 (" + matched + ")");
            }
            else
            {
                _scopeSegment.SetItems("全地区", "按地区 ▾");
                _scanButton.Text = running
                    ? "测速中…"
                    : (totalNodes > 0 ? "全地区测速 (" + totalNodes + ")" : "全地区测速");
            }
        }

        private void BeginPoll()
        {
            if (_closing || IsDisposed) return;
            if (Interlocked.CompareExchange(ref _pollInFlight, 1, 0) != 0)
            {
                Interlocked.Exchange(ref _pollAgain, 1);
                return;
            }

            CancellationToken token = _lifetime.Token;
            Task.Factory.StartNew(delegate
            {
                StateFetchResult res = FetchState(token);
                Interlocked.Exchange(ref _pollInFlight, 0);
                PostToUi(delegate { HandleStateFetchResult(res); });
                if (Interlocked.Exchange(ref _pollAgain, 0) != 0) PostToUi(BeginPoll);
            }, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
        }

        private StateFetchResult FetchState(CancellationToken token)
        {
            StateFetchResult result = new StateFetchResult();
            try
            {
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, _baseUrl + "/api/state"))
                {
                    req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
                    using (HttpResponseMessage resp = _httpClient.SendAsync(req, token).Result)
                    {
                        string body = resp.Content.ReadAsStringAsync().Result;
                        if (!resp.IsSuccessStatusCode)
                        {
                            result.Error = "HTTP " + ((int)resp.StatusCode).ToString(CultureInfo.InvariantCulture);
                            return result;
                        }
                        result.Json = body;
                    }
                }
            }
            catch (Exception ex)
            {
                result.Error = UnwrapException(ex).Message;
            }
            return result;
        }

        private void HandleStateFetchResult(StateFetchResult result)
        {
            if (_closing || IsDisposed) return;

            if (!string.IsNullOrEmpty(result.Error))
            {
                _connected = false;
                if (!_autoStartAttempted) TryStartLocalService();
                _progressPanel.SetIdle("本机测速服务未连接，正在自动重连。若持续失败，请运行 Start.ps1 查看启动输出。", true);
                if (_resultsEmpty.Visible) _resultsEmpty.Text = "正在等待本机测速服务";
                _topBar.Invalidate();
                UpdateControlsEnabled();
                return;
            }

            ApiState state;
            try { state = _json.Deserialize<ApiState>(result.Json); }
            catch (Exception ex)
            {
                _connected = false;
                _progressPanel.SetIdle("状态解析失败：" + ex.Message, true);
                _topBar.Invalidate();
                return;
            }

            if (state == null) return;
            _connected = true;
            _fullScanSupported = state.capabilities != null && state.capabilities.fullScan.GetValueOrDefault();
            _regionScanSupported = state.capabilities != null && state.capabilities.regionScan.GetValueOrDefault();

            if (string.Equals(_lastStateJson, result.Json, StringComparison.Ordinal))
            {
                UpdateControlsEnabled();
                _topBar.Invalidate();
                return;
            }

            _state = state;
            _lastStateJson = result.Json;

            UpdateFilterRegions();
            UpdateScanButtonVisuals();
            UpdateProgressPresentation();
            RefreshResultsView();
            RefreshRankings();
            RefreshHistory();
            UpdateControlsEnabled();
            _topBar.Invalidate();
        }

        private void TryStartLocalService()
        {
            _autoStartAttempted = true;
            string appRoot = AppDomain.CurrentDomain.BaseDirectory;
            string scriptPath = Path.Combine(appRoot, "Start.ps1");
            if (!File.Exists(scriptPath)) return;

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\" -ServiceOnly",
                    WorkingDirectory = appRoot,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (Process p = Process.Start(psi)) { }
            }
            catch { }
        }

        private void UpdateControlsEnabled()
        {
            bool busy = Interlocked.CompareExchange(ref _mutationInFlight, 0, 0) != 0;
            bool active = IsRunActive();
            _scanButton.Enabled = _connected && _state != null && _fullScanSupported && !busy && !active && !_closing;
            _stopButton.Enabled = _connected && _state != null && _state.run != null
                && string.Equals(_state.run.status, "running", StringComparison.OrdinalIgnoreCase) && !busy && !_closing;
            _scopeSegment.Enabled = !busy && !active;
            _purposeCombo.Enabled = !busy && !active;
            _topKCombo.Enabled = !busy && !active;
            UpdateScanButtonVisuals();
        }

        private ContextMenuStrip BuildToolsMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;
            menu.BackColor = Theme.SurfaceBg;
            menu.ForeColor = Theme.TextPrimary;
            ToolStripMenuItem quick = new ToolStripMenuItem("快速测速");
            ToolStripMenuItem deep = new ToolStripMenuItem("深度测速");
            ToolStripMenuItem export = new ToolStripMenuItem("导出 Clash 规则脚本…");
            ToolStripMenuItem undo = new ToolStripMenuItem("撤回上次选线…");
            ToolStripMenuItem automatic = new ToolStripMenuItem("动态故障转移");
            quick.Click += delegate { StartSampleScan("quick", "已开始快速测速"); };
            deep.Click += delegate { StartSampleScan("deep", "已开始深度测速"); };
            export.Click += async delegate { await ExportRules(); };
            undo.Click += delegate
            {
                if (MessageBox.Show(this, "恢复上次切换前的策略组选线？", "撤回上次选线",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK)
                    BeginMutation("/api/undo", new Dictionary<string, object>(), "已撤回上次选线");
            };
            automatic.Click += delegate
            {
                bool enable = !automatic.Checked;
                if (enable && MessageBox.Show(this, "开启后，每 10 分钟巡检一个用途。连续两轮确认当前节点失效时，服务可切换到已验证的替代节点。",
                    automatic.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                BeginMutation("/api/settings", new Dictionary<string, object> { { "auto", enable } },
                    enable ? "已开启动态故障转移" : "已关闭动态故障转移");
            };
            menu.Items.AddRange(new ToolStripItem[] { quick, deep, new ToolStripSeparator(), export, undo, automatic });
            menu.Opening += delegate
            {
                bool ready = _connected && _state != null && _state.live != null && string.IsNullOrEmpty(_state.live.error);
                bool idle = !IsRunActive() && Interlocked.CompareExchange(ref _mutationInFlight, 0, 0) == 0;
                bool writable = ready && _state.live.switchesEnabled.GetValueOrDefault();
                quick.Enabled = deep.Enabled = ready && idle;
                export.Enabled = ready;
                undo.Enabled = writable && idle;
                automatic.Checked = _state != null && _state.settings != null && _state.settings.auto.GetValueOrDefault();
                automatic.Enabled = ready && idle && (automatic.Checked || (writable && _state.rollout != null && _state.rollout.ready));
                automatic.ToolTipText = _state != null && _state.rollout != null ? _state.rollout.reason : "请先连接 Clash";
            };
            return menu;
        }

        private void StartSampleScan(string mode, string message)
        {
            if (!_connected || _state == null || IsRunActive()) return;
            PurposeOption purpose = _purposeCombo.SelectedItem as PurposeOption;
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["mode"] = mode;
            payload["purpose"] = purpose == null ? "overall" : purpose.Value;
            if (_scopeSegment.SelectedIndex == 1 && _selectedScanRegions.Count > 0)
            {
                payload["regions"] = _selectedScanRegions.ToArray();
            }
            BeginMutation("/api/run", payload, message);
        }

        private async Task ExportRules()
        {
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "导出 Clash 规则脚本";
                dialog.Filter = "JavaScript 脚本 (*.js)|*.js";
                dialog.FileName = "clash-node-lab-rules.js";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (HttpResponseMessage response = await _httpClient.GetAsync(_baseUrl + "/api/rules-preview", _lifetime.Token))
                    {
                        string contents = await response.Content.ReadAsStringAsync();
                        if (!response.IsSuccessStatusCode)
                            throw new InvalidOperationException(ExtractError(contents, "规则导出失败"));
                        if (response.Content.Headers.ContentType == null ||
                            response.Content.Headers.ContentType.MediaType != "text/javascript")
                            throw new InvalidOperationException("本机服务返回了非脚本响应。");
                        File.WriteAllText(dialog.FileName, contents, new UTF8Encoding(false));
                    }
                    ShowToast("已导出规则脚本");
                }
                catch (Exception ex)
                {
                    if (!_closing) MessageBox.Show(this, ex.Message, "无法导出规则脚本", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void StartScan()
        {
            if (!_connected || _state == null || IsRunActive() || string.IsNullOrEmpty(_state.session)) return;
            PurposeOption purpose = _purposeCombo.SelectedItem as PurposeOption;
            int topK;
            if (purpose == null || _topKCombo.SelectedItem == null || !int.TryParse(Convert.ToString(_topKCombo.SelectedItem, CultureInfo.InvariantCulture), out topK)) return;

            bool regionMode = _scopeSegment.SelectedIndex == 1 && _selectedScanRegions.Count > 0;
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["purpose"] = purpose.Value;
            payload["topK"] = topK;

            if (regionMode && _regionScanSupported)
            {
                payload["mode"] = "region";
                payload["regions"] = _selectedScanRegions.ToArray();
            }
            else if (regionMode && _state.nodes != null)
            {
                // Fallback if talking to an older server without regionScan capability
                List<string> ids = _state.nodes
                    .Where(n => n != null && _selectedScanRegions.Contains(LabFormat.NormalizeRegion(n.region)))
                    .Select(n => n.id).Take(200).ToList();
                if (ids.Count == 0) { ShowToast("所选地区无可用节点"); return; }
                payload["mode"] = "deep";
                payload["nodeIds"] = ids;
                payload.Remove("topK");
            }
            else
            {
                payload["mode"] = "all";
            }

            BeginMutation("/api/run", payload, regionMode ? "已开始按地区测速" : "已开始全地区测速");
        }

        private void StartSingleNodeTest(RowView view)
        {
            if (view == null || !_connected || _state == null || IsRunActive() || string.IsNullOrEmpty(view.Id)) return;
            PurposeOption purpose = _purposeCombo.SelectedItem as PurposeOption;
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["mode"] = "deep";
            payload["purpose"] = purpose != null ? purpose.Value : "overall";
            payload["nodeIds"] = new string[] { view.Id };
            BeginMutation("/api/run", payload, "已开始单节点深测");
        }

        private void StopActiveRun()
        {
            if (!_connected || _state == null || _state.run == null || string.IsNullOrEmpty(_state.run.id)) return;
            if (!string.Equals(_state.run.status, "running", StringComparison.OrdinalIgnoreCase)) return;
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["runId"] = _state.run.id;
            BeginMutation("/api/stop", payload, "已发送停止指令");
        }

        private void SwitchToNode(RowView view)
        {
            if (view == null || _state == null || _state.live == null || !_state.live.switchesEnabled.GetValueOrDefault()) return;
            if (_state.live.groups == null || _state.live.groups.Count == 0) { ShowToast("无可切换的策略组"); return; }

            List<GroupInfo> groups = _state.live.groups
                .Where(g => g != null && g.members != null && g.members.Any(m => m != null && m.id == view.Id))
                .ToList();
            if (groups.Count == 0) { ShowToast("节点不在当前可切换策略组中"); return; }

            GroupInfo targetGroup = ConfirmSwitch(view.Name, groups);
            if (targetGroup == null || !_connected || IsRunActive()) return;

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["group"] = targetGroup.name;
            payload["nodeId"] = view.Id;
            payload["expected"] = targetGroup.selected ?? string.Empty;
            BeginMutation("/api/switch", payload, "已切换到 " + view.Name);
        }

        private GroupInfo ConfirmSwitch(string node, List<GroupInfo> groups)
        {
            using (Form dialog = new Form
            {
                Text = "切换节点", ClientSize = new Size(460, 178), StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                ShowInTaskbar = false, BackColor = Theme.ContentBg, ForeColor = Theme.TextPrimary, Font = Theme.BodyFont
            })
            {
                Label target = new Label { Text = "切换到  " + node, AutoEllipsis = true, Bounds = new Rectangle(20, 16, 420, 28), Font = Theme.SectionTitleFont };
                ModernComboBox choices = new ModernComboBox { Bounds = new Rectangle(20, 52, 420, 32), AccessibleName = "策略组" };
                foreach (GroupInfo group in groups) choices.Items.Add(group.name);
                choices.SelectedIndex = 0;
                Label current = new Label { AutoEllipsis = true, Bounds = new Rectangle(20, 94, 420, 24), ForeColor = Theme.TextSecondary };
                Action updateCurrent = delegate { current.Text = "当前节点  " + groups[choices.SelectedIndex].selected; };
                choices.SelectedIndexChanged += delegate { updateCurrent(); };
                updateCurrent();
                Button cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(260, 132, 84, 32), FlatStyle = FlatStyle.Flat };
                Button confirm = new Button { Text = "确认切换", DialogResult = DialogResult.OK, Bounds = new Rectangle(354, 132, 86, 32), FlatStyle = FlatStyle.Flat, BackColor = Theme.Primary, ForeColor = Theme.PrimaryInk };
                dialog.CancelButton = cancel;
                dialog.AcceptButton = confirm;
                dialog.Controls.AddRange(new Control[] { target, choices, current, cancel, confirm });
                dialog.Shown += delegate { (groups.Count > 1 ? (Control)choices : cancel).Focus(); };
                return dialog.ShowDialog(this) == DialogResult.OK ? groups[choices.SelectedIndex] : null;
            }
        }

        private void BeginMutation(string path, Dictionary<string, object> payload, string successToast)
        {
            if (Interlocked.CompareExchange(ref _mutationInFlight, 1, 0) != 0) return;
            string session = _state.session;
            CancellationToken token = _lifetime.Token;
            UpdateControlsEnabled();

            Task.Factory.StartNew(delegate
            {
                ApiPostResult res = PostJson(path, payload, session, token);
                Interlocked.Exchange(ref _mutationInFlight, 0);
                PostToUi(delegate
                {
                    if (res.Ok) ShowToast(successToast);
                    else _progressPanel.SetIdle("操作失败：" + res.Error, true);
                    UpdateControlsEnabled();
                    BeginPoll();
                });
            }, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
        }

        private ApiPostResult PostJson(string path, Dictionary<string, object> payload, string session, CancellationToken token)
        {
            ApiPostResult res = new ApiPostResult();
            try
            {
                string body = _json.Serialize(payload);
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, _baseUrl + path))
                {
                    req.Headers.TryAddWithoutValidation("Origin", _baseUrl);
                    req.Headers.TryAddWithoutValidation("X-Lab-Session", session);
                    StringContent content = new StringContent(body, new UTF8Encoding(false));
                    content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                    req.Content = content;

                    using (HttpResponseMessage resp = _httpClient.SendAsync(req, token).Result)
                    {
                        string respBody = resp.Content.ReadAsStringAsync().Result;
                        if (!resp.IsSuccessStatusCode)
                        {
                            res.Error = ExtractError(respBody, "HTTP " + ((int)resp.StatusCode).ToString(CultureInfo.InvariantCulture));
                            return res;
                        }
                        res.Ok = true;
                    }
                }
            }
            catch (Exception ex)
            {
                res.Error = UnwrapException(ex).Message;
            }
            return res;
        }

        private string ExtractError(string body, string fallback)
        {
            try
            {
                Dictionary<string, object> dict = _json.DeserializeObject(body) as Dictionary<string, object>;
                if (dict != null && dict.ContainsKey("error") && dict["error"] != null)
                {
                    return Convert.ToString(dict["error"], CultureInfo.InvariantCulture);
                }
            }
            catch { }
            return string.IsNullOrWhiteSpace(body) ? fallback : body.Trim();
        }

        private void UpdateProgressPresentation()
        {
            if (_state == null) return;
            BatchInfo run = _state.run;

            if (run != null && LabFormat.IsBatchRunning(run))
            {
                int c1 = run.completed ?? 0;
                int t1 = run.total ?? 0;
                int c2 = LabFormat.ReadObjectInt(run.siteProgress, "completed") ?? 0;
                int t2 = LabFormat.ReadObjectInt(run.siteProgress, "total") ?? 0;
                int c3 = LabFormat.ReadObjectInt(run.downloadProgress, "completed") ?? 0;
                int t3 = LabFormat.ReadObjectInt(run.downloadProgress, "total") ?? 0;

                string phase = LabFormat.NormalizeStatus(run.phase);
                int stage = phase == "download" ? 3 : (phase == "sites" ? 2 : 1);
                double r1 = t1 > 0 ? c1 * 1.0 / t1 : 0.0;
                double r2 = t2 > 0 ? c2 * 1.0 / t2 : 0.0;
                double r3 = t3 > 0 ? c3 * 1.0 / t3 : 0.0;

                double? bytes = LabFormat.ReadNumber(run.bytes);
                string meta = LabFormat.ScopeLabel(run) + (bytes.HasValue && bytes.Value > 0 ? " · 已消耗 " + LabFormat.FormatBytes(bytes.Value) : string.Empty);

                _progressPanel.SetActive(
                    LabFormat.PhaseLabel(run.phase),
                    meta,
                    stage,
                    r1, t1 > 0 ? c1 + "/" + t1 : "准备中",
                    r2, t2 > 0 ? c2 + "/" + t2 : "等待",
                    r3, t3 > 0 ? c3 + "/" + t3 : "等待");
                return;
            }

            if (_state.live != null && !string.IsNullOrWhiteSpace(_state.live.error))
            {
                _progressPanel.SetIdle("环境提示：" + _state.live.error, true);
                return;
            }

            BatchInfo display = GetDisplayBatch();
            if (display != null)
            {
                int completed = display.completed ?? (display.results == null ? 0 : display.results.Count);
                int total = display.total ?? completed;
                int usable = LabFormat.CountUsable(display);
                string summary = "最近批次 · " + LabFormat.ScopeLabel(display)
                    + " · " + LabFormat.BatchStatusLabel(display.status)
                    + " · 完成 " + completed + "/" + total
                    + " · 可用 " + usable;
                if (!string.IsNullOrWhiteSpace(display.error))
                {
                    summary += " · " + display.error;
                }
                _progressPanel.SetIdle(summary, string.Equals(display.status, "error", StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                int nodeCount = _state.nodes != null ? _state.nodes.Count : 0;
                _progressPanel.SetIdle("就绪 · 已加载 " + nodeCount + " 个候选节点，支持「全地区测速」或「按地区测速」", false);
            }
        }

        private void UpdateFilterRegions()
        {
            PurposeOption prev = _filterRegionCombo.SelectedItem as PurposeOption;
            string prevVal = prev == null ? string.Empty : prev.Value;
            List<RegionBucket> buckets = BuildRegionBuckets();

            _updatingFilterCombo = true;
            try
            {
                _filterRegionCombo.BeginUpdate();
                _filterRegionCombo.Items.Clear();
                _filterRegionCombo.Items.Add(new PurposeOption(string.Empty, "全部地区"));
                foreach (RegionBucket b in buckets)
                {
                    _filterRegionCombo.Items.Add(new PurposeOption(b.Code, b.Label + " (" + b.Count + ")"));
                }

                int idx = 0;
                for (int i = 0; i < _filterRegionCombo.Items.Count; i++)
                {
                    PurposeOption opt = _filterRegionCombo.Items[i] as PurposeOption;
                    if (opt != null && string.Equals(opt.Value, prevVal, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
                _filterRegionCombo.SelectedIndex = idx;
            }
            finally
            {
                _filterRegionCombo.EndUpdate();
                _updatingFilterCombo = false;
            }
        }

        private BatchInfo GetDisplayBatch()
        {
            if (_state == null) return null;
            if (_state.run != null) return _state.run;
            if (_state.history != null && _state.history.Count > 0) return _state.history[0];
            return null;
        }

        private void RefreshResultsView()
        {
            if (_state == null || _resultsGrid == null) return;
            BatchInfo batch = GetDisplayBatch();
            List<RowView> all = BuildNodeViews(batch);

            PurposeOption filterOpt = _filterRegionCombo.SelectedItem as PurposeOption;
            string regionFilter = filterOpt == null ? string.Empty : filterOpt.Value;
            string keyword = (_searchBox.Text ?? string.Empty).Trim();
            bool onlyUsable = _onlyUsableToggle.Checked;

            List<RowView> filtered = new List<RowView>();
            double maxMbps = 1.0;
            foreach (RowView v in all)
            {
                if (v.Result != null && v.Result.download != null && v.Result.download.mbps.HasValue && v.Result.download.mbps.Value > maxMbps)
                {
                    maxMbps = v.Result.download.mbps.Value;
                }
                if (!string.IsNullOrEmpty(regionFilter) && !string.Equals(LabFormat.NormalizeRegion(v.Region), regionFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(keyword) && (v.Name == null || v.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0))
                {
                    continue;
                }
                if (onlyUsable && !LabFormat.IsRowUsable(v))
                {
                    continue;
                }
                filtered.Add(v);
            }
            _maxBatchMbps = maxMbps;

            SortViews(filtered);
            for (int i = 0; i < filtered.Count; i++) filtered[i].RankIndex = i + 1;

            string selectedId = GetSelectedNodeId(_resultsGrid);
            PopulateDarkGrid(_resultsGrid, filtered, selectedId);
            _resultsEmpty.Text = all.Count > 0 ? "没有符合筛选条件的节点，请调整地区或搜索词。"
                : "暂无候选节点。请确认 Clash Verge 正在运行并已加载配置。";
            _resultsEmpty.Visible = filtered.Count == 0;
            UpdateSortHeaders();

            _navBar.ResultCount = all.Count;
            _filterCountLabel.Text = "显示 " + filtered.Count + " / " + all.Count;
            SyncInspectorFromGrid();
        }

        private void ResultsGridColumnHeaderClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.ColumnIndex < 0) return;
            string col = _resultsGrid.Columns[e.ColumnIndex].Name;
            if (col != "node" && col != "region" && col != "latency" && col != "download" && col != "status") return;

            if (string.Equals(_sortColumn, col, StringComparison.OrdinalIgnoreCase))
            {
                _sortAscending = !_sortAscending;
            }
            else
            {
                _sortColumn = col;
                _sortAscending = col != "download";
            }
            RefreshResultsView();
        }

        private void UpdateSortHeaders()
        {
            Dictionary<string, string> baseTitles = new Dictionary<string, string>
            {
                { "node", "节点名称" },
                { "region", "地区" },
                { "latency", "延迟" },
                { "download", "下载速率" },
                { "status", "状态" }
            };
            foreach (KeyValuePair<string, string> kv in baseTitles)
            {
                if (_resultsGrid.Columns.Contains(kv.Key))
                {
                    string suffix = string.Equals(_sortColumn, kv.Key, StringComparison.OrdinalIgnoreCase)
                        ? (_sortAscending ? " ▲" : " ▼")
                        : string.Empty;
                    _resultsGrid.Columns[kv.Key].HeaderText = kv.Value + suffix;
                }
            }
        }

        private void SortViews(List<RowView> list)
        {
            int dir = _sortAscending ? 1 : -1;
            list.Sort(delegate(RowView a, RowView b)
            {
                if (_sortColumn == "latency")
                {
                    double? la = a.Result != null && a.Result.health != null ? a.Result.health.p50 : null;
                    double? lb = b.Result != null && b.Result.health != null ? b.Result.health.p50 : null;
                    if (!la.HasValue && !lb.HasValue) return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                    if (!la.HasValue) return 1;
                    if (!lb.HasValue) return -1;
                    return la.Value.CompareTo(lb.Value) * dir;
                }
                if (_sortColumn == "download")
                {
                    double? da = a.Result != null && a.Result.download != null ? a.Result.download.mbps : null;
                    double? db = b.Result != null && b.Result.download != null ? b.Result.download.mbps : null;
                    if (!da.HasValue && !db.HasValue) return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                    if (!da.HasValue) return 1;
                    if (!db.HasValue) return -1;
                    return da.Value.CompareTo(db.Value) * dir;
                }
                if (_sortColumn == "region")
                {
                    int c = string.Compare(a.Region, b.Region, StringComparison.OrdinalIgnoreCase) * dir;
                    return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                }
                if (_sortColumn == "status")
                {
                    int c = string.Compare(LabFormat.RowStatusBadge(a).Text, LabFormat.RowStatusBadge(b).Text, StringComparison.Ordinal) * dir;
                    return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                }
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) * dir;
            });
        }

        private List<RowView> BuildNodeViews(BatchInfo batch)
        {
            List<RowView> views = new List<RowView>();
            Dictionary<string, RowInfo> byId = new Dictionary<string, RowInfo>(StringComparer.OrdinalIgnoreCase);
            if (batch != null && batch.results != null)
            {
                foreach (RowInfo r in batch.results)
                {
                    if (r != null && !string.IsNullOrEmpty(r.id) && !byId.ContainsKey(r.id)) byId[r.id] = r;
                }
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_state != null && _state.nodes != null)
            {
                foreach (NodeInfo n in _state.nodes)
                {
                    if (n == null) continue;
                    RowInfo res;
                    byId.TryGetValue(n.id ?? string.Empty, out res);
                    views.Add(new RowView
                    {
                        Id = n.id ?? string.Empty,
                        Name = LabFormat.FirstNonEmpty(n.name, res == null ? null : res.name, n.id),
                        Region = LabFormat.NormalizeRegion(LabFormat.FirstNonEmpty(res != null && res.exit != null ? res.exit.region : null, n.region, res == null ? null : res.region)),
                        Type = LabFormat.FirstNonEmpty(n.type, "—"),
                        IsCurrent = n.current,
                        Result = res,
                        Batch = batch
                    });
                    if (!string.IsNullOrEmpty(n.id)) seen.Add(n.id);
                }
            }

            if (batch != null && batch.results != null)
            {
                foreach (RowInfo r in batch.results)
                {
                    if (r == null || (!string.IsNullOrEmpty(r.id) && seen.Contains(r.id))) continue;
                    views.Add(new RowView
                    {
                        Id = r.id ?? string.Empty,
                        Name = LabFormat.FirstNonEmpty(r.name, r.id, "未命名节点"),
                        Region = LabFormat.NormalizeRegion(LabFormat.FirstNonEmpty(r.exit != null ? r.exit.region : null, r.region)),
                        Type = "—",
                        IsCurrent = false,
                        Result = r,
                        Batch = batch
                    });
                }
            }
            return views;
        }

        private void PopulateDarkGrid(DataGridView grid, List<RowView> views, string selectedId)
        {
            int firstDisplayed = (grid.Rows.Count > 0 && grid.FirstDisplayedScrollingRowIndex >= 0) ? grid.FirstDisplayedScrollingRowIndex : -1;
            grid.SuspendLayout();
            try
            {
                grid.Rows.Clear();
                foreach (RowView v in views)
                {
                    int idx = grid.Rows.Add(
                        v.RankIndex,
                        v.Name,
                        LabFormat.RegionShortLabel(v.Region),
                        v.Result != null && v.Result.health != null ? LabFormat.FormatLatency(v.Result.health.p50) : "—",
                        v.Result != null && v.Result.download != null ? LabFormat.FormatMbps(v.Result.download.mbps) : "—",
                        string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);

                    DataGridViewRow dr = grid.Rows[idx];
                    dr.Tag = v;
                    RowInfo row = v.Result;
                    SitesInfo sites = row == null ? null : row.sites;
                    dr.Cells["chatgpt"].ToolTipText = LabFormat.SiteBadge("ChatGPT", sites == null ? null : sites.chatgpt).Tooltip;
                    dr.Cells["codex"].ToolTipText = LabFormat.SiteBadge("Codex", sites == null ? null : sites.codex).Tooltip;
                    dr.Cells["antigravity"].ToolTipText = LabFormat.SiteBadge("Antigravity", sites == null ? null : sites.antigravity).Tooltip;
                    dr.Cells["google"].ToolTipText = LabFormat.SiteBadge("Google", sites == null ? null : sites.google).Tooltip;
                    dr.Cells["status"].ToolTipText = LabFormat.RowStatusBadge(v).Tooltip;
                    dr.Cells["node"].ToolTipText = v.Name;
                }

                int selIdx = -1;
                if (!string.IsNullOrEmpty(selectedId))
                {
                    for (int i = 0; i < grid.Rows.Count; i++)
                    {
                        RowView rv = grid.Rows[i].Tag as RowView;
                        if (rv != null && string.Equals(rv.Id, selectedId, StringComparison.OrdinalIgnoreCase)) { selIdx = i; break; }
                    }
                }
                if (selIdx < 0 && grid.Rows.Count > 0) selIdx = 0;
                if (selIdx >= 0 && selIdx < grid.Rows.Count)
                {
                    grid.ClearSelection();
                    grid.Rows[selIdx].Selected = true;
                    grid.CurrentCell = grid.Rows[selIdx].Cells["node"];
                }
                if (firstDisplayed >= 0 && firstDisplayed < grid.Rows.Count)
                {
                    grid.FirstDisplayedScrollingRowIndex = firstDisplayed;
                }
            }
            finally
            {
                grid.ResumeLayout();
            }
        }

        private void SyncInspectorFromGrid()
        {
            RowView selected = GetSelectedRowView(_resultsGrid);
            bool sw = _state != null && _state.live != null && _state.live.switchesEnabled.GetValueOrDefault();
            _inspector.SetNode(selected, sw);
        }

        private void RefreshRankings()
        {
            BatchInfo batch = GetDisplayBatch();
            if (batch == null)
            {
                _rankingsHeaderLabel.Text = "完成测速后，这里会显示每个用途的前三名。";
            }
            else
            {
                _rankingsHeaderLabel.Text = "当前展示：" + LabFormat.ScopeLabel(batch)
                    + " · 用途 " + LabFormat.PurposeLabel(batch.purpose)
                    + " · " + LabFormat.BatchStatusLabel(batch.status)
                    + " · 点击节点查看详情";
            }

            Dictionary<string, List<RankEntry>> map = new Dictionary<string, List<RankEntry>>(StringComparer.OrdinalIgnoreCase);
            if (batch != null && batch.rankings != null)
            {
                foreach (RankingInfo r in batch.rankings)
                {
                    if (r != null && !string.IsNullOrEmpty(r.purpose)) map[r.purpose] = r.entries ?? new List<RankEntry>();
                }
            }

            foreach (KeyValuePair<string, RankingCardPanel> kv in _rankingCards)
            {
                List<RankEntry> list;
                map.TryGetValue(kv.Key, out list);
                kv.Value.SetEntries(list ?? new List<RankEntry>());
            }
        }

        private void RefreshHistory()
        {
            if (_state == null) return;
            string currentId = _historyList.SelectedBatch != null ? _historyList.SelectedBatch.id : string.Empty;
            _historyList.SetBatches(_state.history ?? new List<BatchInfo>(), currentId);
        }

        private void ShowHistoryBatch(BatchInfo batch)
        {
            List<RowView> views = new List<RowView>();
            if (batch != null && batch.results != null)
            {
                int i = 1;
                foreach (RowInfo r in batch.results)
                {
                    if (r == null) continue;
                    views.Add(new RowView
                    {
                        Id = r.id ?? string.Empty,
                        Name = LabFormat.FirstNonEmpty(r.name, r.id, "未命名"),
                        Region = LabFormat.NormalizeRegion(LabFormat.FirstNonEmpty(r.exit != null ? r.exit.region : null, r.region)),
                        Type = "—",
                        Result = r,
                        Batch = batch,
                        RankIndex = i++
                    });
                }
            }
            PopulateDarkGrid(_historyGrid, views, string.Empty);
        }

        private void JumpToNode(string nodeId)
        {
            _navBar.SelectedIndex = 0;
            if (!string.IsNullOrEmpty(_searchBox.Text)) _searchBox.Text = string.Empty;
            if (_filterRegionCombo.SelectedIndex != 0) _filterRegionCombo.SelectedIndex = 0;
            if (_onlyUsableToggle.Checked) _onlyUsableToggle.Checked = false;
            RefreshResultsView();

            for (int i = 0; i < _resultsGrid.Rows.Count; i++)
            {
                RowView rv = _resultsGrid.Rows[i].Tag as RowView;
                if (rv != null && string.Equals(rv.Id, nodeId, StringComparison.OrdinalIgnoreCase))
                {
                    _resultsGrid.ClearSelection();
                    _resultsGrid.Rows[i].Selected = true;
                    _resultsGrid.CurrentCell = _resultsGrid.Rows[i].Cells["node"];
                    _resultsGrid.FirstDisplayedScrollingRowIndex = Math.Max(0, i - 2);
                    SyncInspectorFromGrid();
                    if (!_inspector.Visible) ShowInspector();
                    break;
                }
            }
        }

        private void ShowInspector()
        {
            _inspectorPreference = true;
            _updateInspectorVisibility();
        }

        private void CopyNodeName(RowView view)
        {
            if (view == null || string.IsNullOrEmpty(view.Name)) return;
            CopyText(view.Name);
        }

        private void CopyText(string text)
        {
            try
            {
                Clipboard.SetText(text);
                ShowToast("已复制：" + text);
            }
            catch { }
        }

        private void ShowToast(string message)
        {
            _toastText = message;
            _toastUntil = DateTime.UtcNow.AddSeconds(2.2);
            _topBar.Invalidate();
        }

        private static RowView GetSelectedRowView(DataGridView grid)
        {
            if (grid == null) return null;
            if (grid.CurrentRow != null && grid.CurrentRow.Tag is RowView) return (RowView)grid.CurrentRow.Tag;
            if (grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Tag is RowView) return (RowView)grid.SelectedRows[0].Tag;
            return null;
        }

        private static string GetSelectedNodeId(DataGridView grid)
        {
            RowView v = GetSelectedRowView(grid);
            return v == null ? string.Empty : v.Id;
        }

        private bool IsRunActive()
        {
            return _state != null && _state.run != null && LabFormat.IsBatchRunning(_state.run);
        }

        private void PostToUi(Action action)
        {
            if (_closing || IsDisposed || action == null) return;
            try { BeginInvoke(new MethodInvoker(action)); } catch { }
        }

        private static Exception UnwrapException(Exception ex)
        {
            AggregateException agg = ex as AggregateException;
            if (agg != null)
            {
                Exception inner = agg.Flatten().InnerExceptions.FirstOrDefault();
                if (inner != null) return inner;
            }
            return ex;
        }
    }
}
