using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace ClashNodeLabDesktop
{
    internal enum ButtonVariant
    {
        Primary,
        Secondary,
        Danger,
        Ghost
    }

    internal sealed class ModernButton : Control
    {
        private ButtonVariant _variant = ButtonVariant.Secondary;
        private bool _hovered;
        private bool _pressed;
        private int _radius = 8;

        public ModernButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            Font = Theme.BodyBoldFont;
            Cursor = Cursors.Hand;
            Size = new Size(110, 36);
        }

        public ButtonVariant Variant
        {
            get { return _variant; }
            set { _variant = value; Invalidate(); }
        }

        public int CornerRadius
        {
            get { return _radius; }
            set { _radius = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hovered = false;
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Enabled)
            {
                Focus();
                _pressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed)
            {
                _pressed = false;
                Invalidate();
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                OnClick(EventArgs.Empty);
            }
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle rect = new Rectangle(0, 0, Width, Height);
            Color fill = Theme.SurfaceBg;
            Color border = Theme.Border;
            Color text = Theme.TextPrimary;
            bool drawBorder = true;

            if (!Enabled)
            {
                fill = Theme.SurfaceBg;
                border = Theme.Border;
                text = Theme.TextMuted;
            }
            else if (_variant == ButtonVariant.Primary)
            {
                fill = _pressed ? Theme.PrimaryPressed : (_hovered ? Theme.PrimaryHover : Theme.Primary);
                text = Theme.PrimaryInk;
                drawBorder = false;
            }
            else if (_variant == ButtonVariant.Danger)
            {
                fill = _pressed ? Color.FromArgb(84, 28, 36) : (_hovered ? Theme.ErrorBg : Theme.SurfaceBg);
                border = Theme.ErrorDot;
                text = Theme.ErrorText;
            }
            else if (_variant == ButtonVariant.Ghost)
            {
                fill = _pressed ? Theme.SelectedBg : (_hovered ? Theme.HoverBg : Color.Transparent);
                drawBorder = false;
                text = _hovered ? Theme.TextPrimary : Theme.TextSecondary;
            }
            else
            {
                fill = _pressed ? Theme.SelectedBg : (_hovered ? Theme.HoverBg : Theme.SurfaceBg);
                border = _hovered ? Theme.BorderStrong : Theme.Border;
                text = Theme.TextPrimary;
            }

            if (fill != Color.Transparent)
            {
                Theme.FillRounded(g, rect, _radius, fill);
            }
            if (drawBorder)
            {
                Theme.DrawRounded(g, rect, _radius, border, 1F);
            }

            if (Focused && ShowFocusCues)
                Theme.DrawRounded(g, Rectangle.Inflate(rect, -3, -3), _radius, _variant == ButtonVariant.Primary && Enabled ? Theme.PrimaryInk : Theme.Primary, 1F);

            TextRenderer.DrawText(
                g,
                Text,
                Font,
                rect,
                text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class ModernToggle : Control
    {
        private bool _hovered;

        public ModernToggle()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.CheckButton;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Size = new Size(104, 24);
            Font = Theme.SmallFont;
        }

        private bool _checked;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            Focus();
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                OnClick(EventArgs.Empty);
            }
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }



        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int trackW = 34;
            int trackH = 18;
            int trackY = (Height - trackH) / 2;
            Rectangle track = new Rectangle(0, trackY, trackW, trackH);
            Color trackColor = Checked ? Theme.Primary : (_hovered ? Theme.BorderStrong : Theme.TrackBg);
            Theme.FillRounded(g, track, trackH / 2, trackColor);
            if (!Checked)
            {
                Theme.DrawRounded(g, track, trackH / 2, Theme.BorderStrong, 1F);
            }

            int knobSize = 12;
            int knobX = Checked ? (trackW - knobSize - 3) : 3;
            int knobY = trackY + 3;
            using (SolidBrush knob = new SolidBrush(Color.White))
            {
                g.FillEllipse(knob, knobX, knobY, knobSize, knobSize);
            }

            if (Focused && ShowFocusCues)
                Theme.DrawRounded(g, ClientRectangle, 5, Theme.Primary, 1F);

            Rectangle textRect = new Rectangle(trackW + 8, 0, Math.Max(10, Width - trackW - 8), Height);
            TextRenderer.DrawText(
                g,
                Text,
                Font,
                textRect,
                Checked ? Theme.TextPrimary : Theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class SegmentedControl : Control
    {
        private string[] _items = new string[] { "全地区", "按地区 ▾" };
        private int _selectedIndex;
        private int _hoveredIndex = -1;

        public event EventHandler SelectedIndexChanged;
        public event EventHandler<int> SegmentClicked;

        public SegmentedControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.ContentBg;
            Font = Theme.BodyBoldFont;
            Cursor = Cursors.Hand;
            Size = new Size(216, 36);
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                if (value >= 0 && value < _items.Length && _selectedIndex != value)
                {
                    _selectedIndex = value;
                    Invalidate();
                    if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
                }
            }
        }

        public void SetItems(params string[] items)
        {
            if (items != null && items.Length > 0)
            {
                _items = items;
                if (_selectedIndex >= _items.Length) _selectedIndex = 0;
                Invalidate();
            }
        }

        private int HitTest(Point p)
        {
            if (_items.Length == 0) return -1;
            int w = Width / _items.Length;
            int idx = p.X / Math.Max(1, w);
            return Math.Max(0, Math.Min(_items.Length - 1, idx));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTest(e.Location);
            if (idx != _hoveredIndex)
            {
                _hoveredIndex = idx;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoveredIndex = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            int idx = HitTest(e.Location);
            if (idx >= 0)
            {
                bool changed = _selectedIndex != idx;
                _selectedIndex = idx;
                Invalidate();
                if (changed && SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
                if (SegmentClicked != null) SegmentClicked(this, idx);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle outer = new Rectangle(0, 0, Width, Height);
            Theme.FillRounded(g, outer, 8, Theme.SurfaceBg);
            Theme.DrawRounded(g, outer, 8, Theme.Border, 1F);

            int count = _items.Length;
            int segW = (Width - 6) / Math.Max(1, count);
            for (int i = 0; i < count; i++)
            {
                Rectangle seg = new Rectangle(3 + i * segW, 3, (i == count - 1) ? (Width - 6 - i * segW) : segW, Height - 6);
                bool active = i == _selectedIndex;
                bool hovered = i == _hoveredIndex && Enabled;
                if (active)
                {
                    Theme.FillRounded(g, seg, 6, Enabled ? Theme.Primary : Theme.BorderStrong);
                }
                else if (hovered)
                {
                    Theme.FillRounded(g, seg, 6, Theme.HoverBg);
                }

                Color fg = active ? Theme.PrimaryInk : (Enabled ? Theme.TextSecondary : Theme.TextMuted);
                TextRenderer.DrawText(
                    g,
                    _items[i],
                    active ? Theme.BodyBoldFont : Theme.BodyFont,
                    seg,
                    fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    internal sealed class ModernNavBar : Control
    {
        private readonly string[] _tabs = new string[] { "测速结果", "用途排行", "历史记录" };
        private int _selectedIndex;
        private int _hoveredIndex = -1;
        private int _resultCount;
        private Rectangle[] _rects = new Rectangle[3];

        public event EventHandler SelectedIndexChanged;

        public ModernNavBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.WindowBg;
            Height = 46;
            TabStop = true;
            AccessibleName = "工作区导航";
            Cursor = Cursors.Hand;
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                if (value >= 0 && value < _tabs.Length && _selectedIndex != value)
                {
                    _selectedIndex = value;
                    Invalidate();
                    if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
                }
            }
        }

        public int ResultCount
        {
            get { return _resultCount; }
            set { if (_resultCount != value) { _resultCount = value; Invalidate(); } }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = -1;
            for (int i = 0; i < _rects.Length; i++)
            {
                if (_rects[i].Contains(e.Location)) { idx = i; break; }
            }
            if (idx != _hoveredIndex) { _hoveredIndex = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoveredIndex = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            for (int i = 0; i < _rects.Length; i++)
            {
                if (_rects[i].Contains(e.Location))
                {
                    SelectedIndex = i;
                    break;
                }
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            return key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                SelectedIndex = (_selectedIndex + (e.KeyCode == Keys.Left ? _tabs.Length - 1 : 1)) % _tabs.Length;
                e.Handled = true;
            }
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (Pen bottom = new Pen(Theme.Border))
            {
                g.DrawLine(bottom, 0, Height - 1, Width, Height - 1);
            }

            int x = 24;
            for (int i = 0; i < _tabs.Length; i++)
            {
                bool active = i == _selectedIndex;
                Font font = active ? Theme.BodyBoldFont : Theme.BodyFont;
                Size textSize = TextRenderer.MeasureText(_tabs[i], font);
                int badgeW = (i == 0 && _resultCount > 0) ? 34 : 0;
                int tabW = textSize.Width + 24 + badgeW;
                Rectangle rect = new Rectangle(x, 0, tabW, Height);
                _rects[i] = rect;

                if (active || i == _hoveredIndex)
                {
                    Theme.FillRounded(g, new Rectangle(x + 2, 6, tabW - 4, Height - 12), 6, active ? Theme.SelectedBg : Theme.HoverBg);
                }

                Rectangle textRect = new Rectangle(x + 12, 0, textSize.Width + 4, Height);
                TextRenderer.DrawText(
                    g,
                    _tabs[i],
                    font,
                    textRect,
                    active ? Theme.TextPrimary : Theme.TextSecondary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                if (i == 0 && _resultCount > 0)
                {
                    Rectangle badgeRect = new Rectangle(textRect.Right + 2, (Height - 18) / 2, 30, 18);
                    Theme.FillRounded(g, badgeRect, 9, active ? Theme.SelectedBg : Theme.NeutralBg);
                    TextRenderer.DrawText(
                        g,
                        _resultCount.ToString(CultureInfo.InvariantCulture),
                        Theme.MonoSmallFont,
                        badgeRect,
                        active ? Theme.Cyan : Theme.TextSecondary,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }

                if (active && Focused && ShowFocusCues)
                    Theme.DrawRounded(g, new Rectangle(x + 2, 6, tabW - 4, Height - 12), 6, Theme.Primary, 1F);

                x += tabW + 4;
            }
        }
    }

    internal sealed class ModernComboBox : ComboBox
    {
        public ModernComboBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            BackColor = Theme.SurfaceBg;
            ForeColor = Theme.TextPrimary;
            Font = Theme.BodyFont;
            ItemHeight = 26;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color bg = selected ? Theme.SelectedBg : Theme.SurfaceBg;
            using (SolidBrush brush = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(brush, e.Bounds);
            }

            if (e.Index >= 0 && e.Index < Items.Count)
            {
                string text = GetItemText(Items[e.Index]);
                Rectangle textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
                TextRenderer.DrawText(
                    e.Graphics,
                    text,
                    Font,
                    textRect,
                    Enabled ? Theme.TextPrimary : Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    internal sealed class StageProgressPanel : Control
    {
        private bool _active;
        private string _idleSummary = "就绪 · 选择全地区或指定地区开始测速";
        private string _phaseTitle = "准备中";
        private string _metaText = string.Empty;
        private double _stage1Ratio;
        private double _stage2Ratio;
        private double _stage3Ratio;
        private string _stage1Count = "0/0";
        private string _stage2Count = "0/0";
        private string _stage3Count = "0/0";
        private int _activeStage = 1;
        private bool _errorState;
        private Rectangle _top3LinkRect;
        private bool _linkHovered;

        public event EventHandler ViewTop3Clicked;

        public StageProgressPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.ContentBg;
            Height = 42;
        }

        public void SetIdle(string summary, bool isError)
        {
            _active = false;
            _idleSummary = summary ?? string.Empty;
            _errorState = isError;
            if (Height != 42) Height = 42;
            Invalidate();
        }

        public void SetActive(
            string phaseTitle,
            string metaText,
            int activeStage,
            double s1, string s1Text,
            double s2, string s2Text,
            double s3, string s3Text)
        {
            _active = true;
            _errorState = false;
            _phaseTitle = phaseTitle ?? string.Empty;
            _metaText = metaText ?? string.Empty;
            _activeStage = activeStage;
            _stage1Ratio = Clamp01(s1);
            _stage2Ratio = Clamp01(s2);
            _stage3Ratio = Clamp01(s3);
            _stage1Count = s1Text ?? "—";
            _stage2Count = s2Text ?? "—";
            _stage3Count = s3Text ?? "—";
            if (Height != 85) Height = 85;
            Invalidate();
        }

        private static double Clamp01(double v)
        {
            if (double.IsNaN(v) || v < 0.0) return 0.0;
            if (v > 1.0) return 1.0;
            return v;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hit = !_active && _top3LinkRect.Contains(e.Location);
            if (hit != _linkHovered)
            {
                _linkHovered = hit;
                Cursor = hit ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _linkHovered = false;
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!_active && e.Button == MouseButtons.Left && _top3LinkRect.Contains(e.Location))
            {
                if (ViewTop3Clicked != null) ViewTop3Clicked(this, EventArgs.Empty);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle card = new Rectangle(24, 1, Math.Max(20, Width - 48), Height - 3);
            Theme.FillRounded(g, card, 10, Theme.SurfaceBg);
            Theme.DrawRounded(g, card, 10, _active ? Theme.BorderStrong : Theme.Border, 1F);

            if (!_active)
            {
                int linkW = 112;
                _top3LinkRect = new Rectangle(card.Right - linkW - 10, card.Y + 4, linkW, card.Height - 8);
                Rectangle textRect = new Rectangle(card.X + 14, card.Y, Math.Max(40, _top3LinkRect.X - card.X - 20), card.Height);
                TextRenderer.DrawText(
                    g,
                    _idleSummary,
                    Theme.BodyFont,
                    textRect,
                    _errorState ? Theme.ErrorText : Theme.TextSecondary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                TextRenderer.DrawText(
                    g,
                    "查看用途排行",
                    Theme.BodyBoldFont,
                    _top3LinkRect,
                    _linkHovered ? Theme.Cyan : Theme.PrimaryHover,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            Rectangle topLeft = new Rectangle(card.X + 14, card.Y + 8, card.Width / 2, 22);
            Rectangle topRight = new Rectangle(card.X + card.Width / 2, card.Y + 8, card.Width / 2 - 14, 22);
            TextRenderer.DrawText(g, _phaseTitle, Theme.BodyBoldFont, topLeft, Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, _metaText, Theme.MonoFont, topRight, Theme.TextSecondary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            int innerX = card.X + 14;
            int innerW = card.Width - 28;
            int gap = 14;
            int w1 = (innerW - gap * 2) * 3 / 10;
            int w2 = (innerW - gap * 2) * 3 / 10;
            int w3 = innerW - gap * 2 - w1 - w2;
            int barTop = card.Y + 40;

            DrawStageBar(g, innerX, barTop, w1, "节点初筛", _stage1Count, _stage1Ratio, _activeStage > 1, _activeStage == 1);
            DrawStageBar(g, innerX + w1 + gap, barTop, w2, "站点复测", _stage2Count, _stage2Ratio, _activeStage > 2, _activeStage == 2);
            DrawStageBar(g, innerX + w1 + w2 + gap * 2, barTop, w3, "下载测速", _stage3Count, _stage3Ratio, false, _activeStage == 3);
        }

        private static void DrawStageBar(Graphics g, int x, int y, int width, string label, string countText, double ratio, bool completed, bool current)
        {
            Rectangle labelRect = new Rectangle(x, y, width / 2 + 20, 18);
            Rectangle countRect = new Rectangle(x + width / 2, y, width / 2, 18);
            TextRenderer.DrawText(g, label, Theme.SmallBoldFont, labelRect, current ? Theme.TextPrimary : (completed ? Theme.SuccessText : Theme.TextMuted), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, countText, Theme.MonoSmallFont, countRect, current ? Theme.Cyan : Theme.TextSecondary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            Rectangle track = new Rectangle(x, y + 24, width, 7);
            Theme.FillRounded(g, track, 3, Theme.TrackBg);

            int fillW = (int)Math.Round(width * (completed ? 1.0 : ratio));
            if (fillW > 2)
            {
                Rectangle fillRect = new Rectangle(x, y + 24, Math.Min(width, fillW), 7);
                if (completed)
                {
                    Theme.FillRounded(g, fillRect, 3, Theme.SuccessDot);
                }
                else
                {
                    Theme.FillRounded(g, fillRect, 3, Theme.Primary);
                }
            }
        }
    }

    internal sealed class RegionPickerForm : Form
    {
        private readonly CheckedListBox _list;
        private readonly List<RegionBucket> _buckets;
        public List<string> SelectedRegions { get; private set; }

        public RegionPickerForm(List<RegionBucket> buckets, HashSet<string> currentSelection)
        {
            _buckets = buckets ?? new List<RegionBucket>();
            SelectedRegions = new List<string>(currentSelection ?? new HashSet<string>());

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = Theme.SurfaceBg;
            Size = new Size(276, 330);
            Padding = new Padding(12);

            Label title = new Label();
            title.Dock = DockStyle.Top;
            title.Height = 28;
            title.Text = "选择要测速的地区（可多选）";
            title.Font = Theme.BodyBoldFont;
            title.ForeColor = Theme.TextPrimary;
            title.TextAlign = ContentAlignment.MiddleLeft;

            _list = new CheckedListBox();
            _list.Dock = DockStyle.Fill;
            _list.CheckOnClick = true;
            _list.BorderStyle = BorderStyle.None;
            _list.BackColor = Theme.ContentBg;
            _list.ForeColor = Theme.TextPrimary;
            _list.Font = Theme.BodyFont;
            _list.IntegralHeight = false;

            foreach (RegionBucket bucket in _buckets)
            {
                string display = bucket.Label + "  (" + bucket.Count.ToString(CultureInfo.InvariantCulture) + ")";
                bool isChecked = currentSelection != null && currentSelection.Contains(bucket.Code);
                _list.Items.Add(display, isChecked);
            }

            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 46;
            footer.Padding = new Padding(0, 10, 0, 0);
            footer.BackColor = Theme.SurfaceBg;

            ModernButton clearBtn = new ModernButton();
            clearBtn.Text = "清空";
            clearBtn.Variant = ButtonVariant.Ghost;
            clearBtn.Size = new Size(68, 34);
            clearBtn.Location = new Point(0, 10);
            clearBtn.Click += delegate
            {
                for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, false);
            };

            ModernButton applyBtn = new ModernButton();
            applyBtn.Text = "应用地区";
            applyBtn.Variant = ButtonVariant.Primary;
            applyBtn.Size = new Size(104, 34);
            applyBtn.Location = new Point(148, 10);
            applyBtn.Click += delegate
            {
                SelectedRegions = CollectChecked();
                DialogResult = DialogResult.OK;
                Close();
            };

            footer.Controls.Add(clearBtn);
            footer.Controls.Add(applyBtn);

            Controls.Add(_list);
            Controls.Add(footer);
            Controls.Add(title);
        }

        private List<string> CollectChecked()
        {
            List<string> result = new List<string>();
            for (int i = 0; i < _list.Items.Count && i < _buckets.Count; i++)
            {
                if (_list.GetItemChecked(i))
                {
                    result.Add(_buckets[i].Code);
                }
            }
            return result;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.DrawRounded(e.Graphics, new Rectangle(0, 0, Width, Height), 10, Theme.BorderStrong, 1F);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!IsDisposed && DialogResult == DialogResult.None)
            {
                SelectedRegions = CollectChecked();
                DialogResult = DialogResult.OK;
                Close();
            }
        }
    }

    internal sealed class RankingCardPanel : Control
    {
        private string _purpose = "overall";
        private string _title = "综合 Top 3";
        private List<RankEntry> _entries = new List<RankEntry>();
        private int _hoveredRow = -1;
        private Rectangle[] _rowRects = new Rectangle[3];

        public event EventHandler<RankEntry> EntryClicked;
        public event EventHandler<RankEntry> EntryDoubleClicked;

        public RankingCardPanel(string purpose, string title)
        {
            _purpose = purpose;
            _title = title;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.ContentBg;
            Cursor = Cursors.Hand;
        }

        public void SetEntries(List<RankEntry> entries)
        {
            _entries = entries ?? new List<RankEntry>();
            Invalidate();
        }

        private int HitRow(Point pt)
        {
            for (int i = 0; i < _entries.Count && i < 3; i++)
            {
                if (_rowRects[i].Contains(pt)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitRow(e.Location);
            if (idx != _hoveredRow) { _hoveredRow = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoveredRow = -1;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int idx = HitRow(e.Location);
            if (idx >= 0 && idx < _entries.Count && EntryClicked != null)
            {
                EntryClicked(this, _entries[idx]);
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            int idx = HitRow(e.Location);
            if (idx >= 0 && idx < _entries.Count && EntryDoubleClicked != null)
            {
                EntryDoubleClicked(this, _entries[idx]);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle card = new Rectangle(0, 0, Width, Height);
            Theme.FillRounded(g, card, 12, Theme.SurfaceBg);
            Theme.DrawRounded(g, card, 12, _hoveredRow >= 0 ? Theme.BorderStrong : Theme.Border, 1F);

            Rectangle headerRect = new Rectangle(16, 12, Width - 32, 24);
            TextRenderer.DrawText(g, _title, Theme.SectionTitleFont, headerRect, Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            if (_entries.Count == 0)
            {
                Rectangle emptyRect = new Rectangle(16, 44, Width - 32, Height - 56);
                TextRenderer.DrawText(g, "暂无可用候选节点", Theme.BodyFont, emptyRect, Theme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            int startY = 44;
            int rowH = Math.Max(26, (Height - 50) / 3);
            Color[] medals = new Color[] { Theme.Gold, Theme.Silver, Theme.Bronze };

            for (int i = 0; i < 3 && i < _entries.Count; i++)
            {
                RankEntry entry = _entries[i];
                Rectangle row = new Rectangle(12, startY + i * rowH, Width - 24, rowH - 6);
                _rowRects[i] = row;

                if (i == 0)
                {
                    Theme.FillRounded(g, row, 8, _hoveredRow == i ? Theme.HoverBg : Theme.SelectedBg);
                }
                else if (_hoveredRow == i)
                {
                    Theme.FillRounded(g, row, 8, Theme.HoverBg);
                }

                // Medal circle
                int medalSize = 22;
                Rectangle medalRect = new Rectangle(row.X + 10, row.Y + (row.Height - medalSize) / 2, medalSize, medalSize);
                using (SolidBrush mb = new SolidBrush(medals[i]))
                {
                    g.FillEllipse(mb, medalRect);
                }
                TextRenderer.DrawText(g, (i + 1).ToString(CultureInfo.InvariantCulture), Theme.MonoSmallFont, medalRect, Theme.MedalText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                // Metric right side
                string metricText = FormatMetric(entry.metric);
                int metricW = 100;
                Rectangle metricRect = new Rectangle(row.Right - metricW - 10, row.Y, metricW, row.Height);
                TextRenderer.DrawText(g, metricText, Theme.MonoBoldFont, metricRect, i == 0 ? Theme.Cyan : Theme.TextSecondary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                // Region pill
                string regionLabel = LabFormat.RegionShortLabel(entry.region);
                int regW = 42;
                Rectangle regRect = new Rectangle(metricRect.X - regW - 8, row.Y + (row.Height - 20) / 2, regW, 20);
                Theme.FillRounded(g, regRect, 6, Theme.NeutralBg);
                TextRenderer.DrawText(g, regionLabel, Theme.MonoSmallFont, regRect, Theme.TextSecondary, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                // Node name
                Rectangle nameRect = new Rectangle(medalRect.Right + 10, row.Y, Math.Max(40, regRect.X - medalRect.Right - 16), row.Height);
                TextRenderer.DrawText(
                    g,
                    LabFormat.FirstNonEmpty(entry.name, entry.nodeId, "未命名"),
                    i == 0 ? Theme.BodyBoldFont : Theme.BodyFont,
                    nameRect,
                    Theme.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        private string FormatMetric(RankMetric metric)
        {
            if (metric == null) return "—";
            if (string.Equals(_purpose, "overall", StringComparison.OrdinalIgnoreCase))
            {
                if (metric.score.HasValue) return metric.score.Value.ToString("0.0", CultureInfo.InvariantCulture) + " 分";
            }
            if (string.Equals(_purpose, "download", StringComparison.OrdinalIgnoreCase))
            {
                if (metric.mbps.HasValue) return metric.mbps.Value.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps";
            }
            if (metric.p50.HasValue)
            {
                return metric.p50.Value.ToString("0", CultureInfo.InvariantCulture) + " ms";
            }
            if (metric.mbps.HasValue)
            {
                return metric.mbps.Value.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps";
            }
            return "可达";
        }
    }

    internal sealed class NodeInspectorPanel : Panel
    {
        private RowView _view;
        private bool _switchesEnabled;
        private readonly ModernButton _copyBtn;
        private readonly ModernButton _switchBtn;
        private readonly Label _switchHint;
        private readonly Panel _body;
        private readonly System.Windows.Forms.Timer _copyResetTimer;

        public event EventHandler<RowView> CopyRequested;
        public event EventHandler<RowView> SwitchRequested;

        public NodeInspectorPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.SurfaceBg;
            Width = 324;
            Padding = new Padding(1);
            Panel scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            _body = new Panel { Dock = DockStyle.Top, Height = 490 };
            _body.Paint += DrawDetails;
            scroller.Controls.Add(_body);
            Controls.Add(scroller);

            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 72;
            footer.BackColor = Theme.SurfaceBg;
            footer.Padding = new Padding(12, 8, 12, 12);

            _copyBtn = new ModernButton();
            _copyBtn.Text = "复制节点名";
            _copyBtn.Variant = ButtonVariant.Secondary;
            _copyBtn.Size = new Size(126, 32);
            _copyBtn.Location = new Point(12, 10);
            _copyBtn.Click += delegate
            {
                if (_view != null && CopyRequested != null)
                {
                    CopyRequested(this, _view);
                    _copyBtn.Text = "已复制";
                    _copyResetTimer.Stop();
                    _copyResetTimer.Start();
                }
            };

            _switchBtn = new ModernButton();
            _switchBtn.Text = "切换到此节点";
            _switchBtn.Variant = ButtonVariant.Primary;
            _switchBtn.Size = new Size(142, 32);
            _switchBtn.Location = new Point(146, 10);
            _switchBtn.Visible = false;
            _switchBtn.Click += delegate
            {
                if (_view != null && SwitchRequested != null) SwitchRequested(this, _view);
            };

            _switchHint = new Label();
            _switchHint.Text = "只读模式 · 仍可复制与测速";
            _switchHint.Font = Theme.SmallFont;
            _switchHint.ForeColor = Theme.TextMuted;
            _switchHint.AutoEllipsis = true;
            _switchHint.Location = new Point(12, 45);
            _switchHint.Size = new Size(292, 20);

            footer.Controls.Add(_copyBtn);
            footer.Controls.Add(_switchBtn);
            footer.Controls.Add(_switchHint);
            Controls.Add(footer);
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen line = new Pen(Theme.Border)) e.Graphics.DrawLine(line, 0, 0, footer.Width, 0);
            };

            _copyResetTimer = new System.Windows.Forms.Timer();
            _copyResetTimer.Interval = 1500;
            _copyResetTimer.Tick += delegate
            {
                _copyResetTimer.Stop();
                _copyBtn.Text = "复制节点名";
            };
        }

        public void SetNode(RowView view, bool switchesEnabled)
        {
            _view = view;
            _switchesEnabled = switchesEnabled;
            _copyBtn.Enabled = _view != null;
            _switchBtn.Visible = _switchesEnabled && _view != null;
            _switchHint.Visible = !_switchesEnabled && _view != null;
            _body.Height = _view == null ? 140 : 480;
            _body.Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _copyResetTimer.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }

        private void DrawDetails(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int x = 16;
            int w = _body.ClientSize.Width - 32;
            if (_view == null)
            {
                TextRenderer.DrawText(g, "请选择一个节点", Theme.SectionTitleFont, new Rectangle(x, 20, w, 26),
                    Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, "查看延迟、站点连通性和出口核验。", Theme.BodyFont, new Rectangle(x, 52, w, 24),
                    Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            int y = 16;

            // Node name + subtitle
            Rectangle titleRect = new Rectangle(x, y, w, 24);
            TextRenderer.DrawText(g, _view.Name ?? "—", Theme.SectionTitleFont, titleRect, Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += 26;

            string sub = LabFormat.RegionFullLabel(_view.Region) + " · " + (_view.Type ?? "—") + (_view.IsCurrent ? " · 当前使用中" : string.Empty);
            TextRenderer.DrawText(g, sub, Theme.SmallFont, new Rectangle(x, y, w, 18), _view.IsCurrent ? Theme.Cyan : Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += 26;

            // Status pill
            BadgeSpec statusBadge = LabFormat.RowStatusBadge(_view);
            Theme.DrawPill(g, new Rectangle(x, y, 108, 22), statusBadge, false);
            y += 32;

            RowInfo row = _view.Result;
            // KPI Row (Latency + Download)
            int kpiW = (w - 10) / 2;
            DrawKpiBox(g, new Rectangle(x, y, kpiW, 60), "中位延迟", row != null && row.health != null ? LabFormat.FormatLatency(row.health.p50) : "—", Theme.LatencyColor(row != null && row.health != null ? row.health.p50 : null));
            DrawKpiBox(g, new Rectangle(x + kpiW + 10, y, kpiW, 60), "下载速率", row != null && row.download != null ? LabFormat.FormatMbps(row.download.mbps) : "—", Theme.Cyan);
            y += 72;

            // Health bar
            int ok = row != null && row.health != null && row.health.ok.HasValue ? row.health.ok.Value : 0;
            int total = row != null && row.health != null && row.health.total.HasValue ? row.health.total.Value : 0;
            double rate = total > 0 ? Math.Min(1.0, ok * 1.0 / total) : 0.0;
            TextRenderer.DrawText(g, "健康度与抖动", Theme.SmallBoldFont, new Rectangle(x, y, w / 2, 18), Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            string healthRight = total > 0
                ? ((int)Math.Round(rate * 100)).ToString(CultureInfo.InvariantCulture) + "% (" + ok + "/" + total + ") · 抖动 " + LabFormat.FormatLatency(row.health.jitter)
                : "尚未探测";
            TextRenderer.DrawText(g, healthRight, Theme.MonoSmallFont, new Rectangle(x + 90, y, w - 90, 18), Theme.TextPrimary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            y += 22;

            Rectangle track = new Rectangle(x, y, w, 7);
            Theme.FillRounded(g, track, 3, Theme.TrackBg);
            if (total > 0 && rate > 0)
            {
                Color barColor = rate >= 0.8 ? Theme.SuccessDot : (rate >= 0.6 ? Theme.WarningDot : Theme.ErrorDot);
                Theme.FillRounded(g, new Rectangle(x, y, Math.Max(6, (int)Math.Round(w * rate)), 7), 3, barColor);
            }
            y += 20;

            // 4 Sites section
            TextRenderer.DrawText(g, "站点连通性", Theme.SmallBoldFont, new Rectangle(x, y, w, 20), Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            y += 24;

            SitesInfo sites = row == null ? null : row.sites;
            y = DrawSiteDetailRow(g, x, y, w, "ChatGPT", sites == null ? null : sites.chatgpt);
            y = DrawSiteDetailRow(g, x, y, w, "Codex", sites == null ? null : sites.codex);
            y = DrawSiteDetailRow(g, x, y, w, "Antigravity", sites == null ? null : sites.antigravity);
            y = DrawSiteDetailRow(g, x, y, w, "Google", sites == null ? null : sites.google);
            y += 8;

            // Exit verification section
            TextRenderer.DrawText(g, "出口归属与核验", Theme.SmallBoldFont, new Rectangle(x, y, w, 20), Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            y += 22;

            BadgeSpec exitBadge = LabFormat.ExitBadge(row == null ? null : row.exit);
            Theme.DrawPill(g, new Rectangle(x, y, 132, 22), exitBadge, false);
            y += 28;

            string exitReason = row != null && row.exit != null && !string.IsNullOrWhiteSpace(row.exit.reason)
                ? row.exit.reason
                : "等待测速核验出口地区与物理网卡出站。";
            Rectangle reasonRect = new Rectangle(x, y, w, Math.Max(28, _body.Height - y - 12));
            TextRenderer.DrawText(g, exitReason, Theme.SmallFont, reasonRect, Theme.TextMuted, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        private static void DrawKpiBox(Graphics g, Rectangle rect, string label, string value, Color valueColor)
        {
            using (Pen line = new Pen(Theme.Border))
                g.DrawLine(line, rect.Left, rect.Bottom - 2, rect.Right, rect.Bottom - 2);
            TextRenderer.DrawText(g, label, Theme.SmallFont, new Rectangle(rect.X + 10, rect.Y + 8, rect.Width - 20, 16), Theme.TextMuted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, value, Theme.MonoBoldFont, new Rectangle(rect.X + 10, rect.Y + 26, rect.Width - 20, 26), valueColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private static int DrawSiteDetailRow(Graphics g, int x, int y, int w, string name, SiteInfo site)
        {
            BadgeSpec badge = LabFormat.SiteBadge(name, site);
            Rectangle rowRect = new Rectangle(x, y, w, 30);
            using (Pen line = new Pen(Theme.Border)) g.DrawLine(line, x, rowRect.Bottom, x + w, rowRect.Bottom);

            TextRenderer.DrawText(g, name, Theme.BodyFont, new Rectangle(x + 10, y, 96, 30), Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            Theme.DrawPill(g, new Rectangle(x + w - 96, y + 4, 88, 22), badge, badge.Tone == SemanticTone.Success);
            return y + 34;
        }
    }

    internal sealed class HistoryCardList : Control
    {
        private List<BatchInfo> _batches = new List<BatchInfo>();
        private int _selectedIndex = -1;
        private int _hoveredIndex = -1;
        private const int CardHeight = 76;
        private const int CardGap = 8;

        public event EventHandler<BatchInfo> BatchSelected;

        public HistoryCardList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.ContentBg;
            Cursor = Cursors.Hand;
        }

        public void SetBatches(List<BatchInfo> batches, string preferredId)
        {
            _batches = (batches ?? new List<BatchInfo>()).FindAll(batch => batch != null);
            Height = Math.Max(CardHeight, _batches.Count * (CardHeight + CardGap) - CardGap);
            int next = _batches.Count > 0 ? 0 : -1;
            if (!string.IsNullOrEmpty(preferredId))
            {
                for (int i = 0; i < _batches.Count; i++)
                {
                    if (_batches[i] != null && string.Equals(_batches[i].id, preferredId, StringComparison.OrdinalIgnoreCase))
                    {
                        next = i;
                        break;
                    }
                }
            }
            _selectedIndex = next;
            Invalidate();
            if (_selectedIndex >= 0 && BatchSelected != null)
            {
                BatchSelected(this, _batches[_selectedIndex]);
            }
        }

        public BatchInfo SelectedBatch
        {
            get { return (_selectedIndex >= 0 && _selectedIndex < _batches.Count) ? _batches[_selectedIndex] : null; }
        }

        private int HitCard(Point pt)
        {
            int stride = CardHeight + CardGap;
            if (!ClientRectangle.Contains(pt)) return -1;
            int idx = pt.Y / stride;
            if (idx >= 0 && idx < _batches.Count && (pt.Y % stride) <= CardHeight)
            {
                return idx;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitCard(e.Location);
            if (idx != _hoveredIndex) { _hoveredIndex = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoveredIndex = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = HitCard(e.Location);
            if (idx >= 0 && idx < _batches.Count)
            {
                _selectedIndex = idx;
                Invalidate();
                if (BatchSelected != null) BatchSelected(this, _batches[idx]);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            if (_batches.Count == 0)
            {
                TextRenderer.DrawText(g, "暂无历史批次", Theme.BodyFont, ClientRectangle, Theme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            int y = 0;
            for (int i = 0; i < _batches.Count; i++)
            {
                BatchInfo batch = _batches[i];
                if (batch == null) continue;
                Rectangle card = new Rectangle(0, y, Width - 2, CardHeight);
                bool selected = i == _selectedIndex;
                bool hovered = i == _hoveredIndex;

                Theme.FillRounded(g, card, 10, selected ? Theme.SelectedBg : (hovered ? Theme.HoverBg : Theme.SurfaceBg));
                Theme.DrawRounded(g, card, 10, selected ? Theme.Primary : Theme.Border, 1F);
                // Scope pill + time
                string scope = LabFormat.ScopeLabel(batch);
                BadgeSpec scopeBadge = new BadgeSpec(scope, batch.regions != null && batch.regions.Count > 0 ? SemanticTone.Info : SemanticTone.Neutral, scope, false);
                Theme.DrawPill(g, new Rectangle(card.X + 12, card.Y + 10, 128, 20), scopeBadge, false);

                TextRenderer.DrawText(g, LabFormat.FormatBatchTime(batch.time), Theme.MonoSmallFont, new Rectangle(card.X + 144, card.Y + 10, card.Width - 156, 20), Theme.TextMuted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                // Purpose & status
                string line2 = "用途 " + LabFormat.PurposeLabel(batch.purpose) + " · " + LabFormat.BatchStatusLabel(batch.status);
                TextRenderer.DrawText(g, line2, Theme.SmallBoldFont, new Rectangle(card.X + 12, card.Y + 34, card.Width - 24, 18), Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                // Counts
                int completed = batch.completed ?? (batch.results == null ? 0 : batch.results.Count);
                int total = batch.total.HasValue ? batch.total.Value : completed;
                int usable = LabFormat.CountUsable(batch);
                string line3 = "完成 " + completed.ToString(CultureInfo.InvariantCulture) + "/" + total.ToString(CultureInfo.InvariantCulture)
                    + " · 可用 " + usable.ToString(CultureInfo.InvariantCulture);
                TextRenderer.DrawText(g, line3, Theme.MonoSmallFont, new Rectangle(card.X + 12, card.Y + 52, card.Width - 24, 18), Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                y += CardHeight + CardGap;
                if (y > Height) break;
            }
        }
    }

    internal sealed class BufferedDataGridView : DataGridView
    {
        public int HoveredRowIndex { get; set; }

        public BufferedDataGridView()
        {
            DoubleBuffered = true;
            HoveredRowIndex = -1;
        }

        protected override void OnCellMouseEnter(DataGridViewCellEventArgs e)
        {
            base.OnCellMouseEnter(e);
            if (e.RowIndex != HoveredRowIndex)
            {
                int prev = HoveredRowIndex;
                HoveredRowIndex = e.RowIndex;
                if (prev >= 0 && prev < RowCount) InvalidateRow(prev);
                if (HoveredRowIndex >= 0 && HoveredRowIndex < RowCount) InvalidateRow(HoveredRowIndex);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            int prev = HoveredRowIndex;
            HoveredRowIndex = -1;
            if (prev >= 0 && prev < RowCount) InvalidateRow(prev);
        }
    }
}
