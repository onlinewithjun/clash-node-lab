using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace ClashNodeLabDesktop
{
    internal static class Theme
    {
        // Shell, workspace and data surfaces
        public static readonly Color WindowBg = Color.FromArgb(12, 19, 22);
        public static readonly Color ContentBg = Color.FromArgb(18, 27, 30);
        public static readonly Color SurfaceBg = Color.FromArgb(23, 34, 38);
        public static readonly Color HoverBg = Color.FromArgb(32, 47, 52);
        public static readonly Color SelectedBg = Color.FromArgb(28, 60, 58);
        public static readonly Color ZebraBg = Color.FromArgb(25, 36, 40);
        public static readonly Color Border = Color.FromArgb(44, 60, 64);
        public static readonly Color BorderStrong = Color.FromArgb(77, 105, 109);
        public static readonly Color TrackBg = Color.FromArgb(39, 57, 61);

        // Typography
        public static readonly Color TextPrimary = Color.FromArgb(239, 245, 243);
        public static readonly Color TextSecondary = Color.FromArgb(186, 205, 203);
        public static readonly Color TextMuted = Color.FromArgb(150, 171, 170);

        // Accents
        public static readonly Color PrimaryInk = Color.FromArgb(10, 39, 33);
        public static readonly Color Primary = Color.FromArgb(127, 230, 203);
        public static readonly Color PrimaryHover = Color.FromArgb(165, 245, 224);
        public static readonly Color PrimaryPressed = Color.FromArgb(99, 207, 180);
        public static readonly Color Cyan = Color.FromArgb(127, 230, 203);

        // Semantics: Dot/Border | Pill Bg | Pill Text
        public static readonly Color SuccessDot = Color.FromArgb(52, 211, 153);
        public static readonly Color SuccessBg = Color.FromArgb(16, 52, 44);
        public static readonly Color SuccessText = Color.FromArgb(110, 231, 183);

        public static readonly Color WarningDot = Color.FromArgb(245, 176, 65);
        public static readonly Color WarningBg = Color.FromArgb(58, 43, 16);
        public static readonly Color WarningText = Color.FromArgb(252, 211, 119);

        public static readonly Color ChallengeDot = Color.FromArgb(251, 146, 60);
        public static readonly Color ChallengeBg = Color.FromArgb(60, 36, 16);
        public static readonly Color ChallengeText = Color.FromArgb(253, 186, 116);

        public static readonly Color ErrorDot = Color.FromArgb(244, 87, 98);
        public static readonly Color ErrorBg = Color.FromArgb(64, 24, 30);
        public static readonly Color ErrorText = Color.FromArgb(252, 165, 172);

        public static readonly Color InfoDot = Color.FromArgb(96, 165, 250);
        public static readonly Color InfoBg = Color.FromArgb(21, 38, 66);
        public static readonly Color InfoText = Color.FromArgb(147, 197, 253);

        public static readonly Color NeutralDot = Color.FromArgb(116, 124, 144);
        public static readonly Color NeutralBg = Color.FromArgb(37, 52, 56);
        public static readonly Color NeutralText = Color.FromArgb(186, 205, 203);

        // Medals
        public static readonly Color Gold = Color.FromArgb(250, 204, 21);
        public static readonly Color Silver = Color.FromArgb(203, 213, 225);
        public static readonly Color Bronze = Color.FromArgb(217, 142, 84);
        public static readonly Color MedalText = Color.FromArgb(20, 20, 20);

        // Fonts
        private static readonly string MonoFamily = ResolveMonoFamily();
        public static readonly Font AppTitleFont = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font PageTitleFont = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font SectionTitleFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font BodyFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font BodyBoldFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font SmallFont = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font SmallBoldFont = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font PillFont = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font MonoFont = new Font(MonoFamily, 9F, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font MonoBoldFont = new Font(MonoFamily, 9F, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font MonoSmallFont = new Font(MonoFamily, 8F, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font KpiFont = new Font(MonoFamily, 16F, FontStyle.Bold, GraphicsUnit.Point);

        private static string ResolveMonoFamily()
        {
            try
            {
                using (InstalledFontCollection fonts = new InstalledFontCollection())
                {
                    foreach (FontFamily family in fonts.Families)
                    {
                        if (string.Equals(family.Name, "Cascadia Mono", StringComparison.OrdinalIgnoreCase))
                        {
                            return "Cascadia Mono";
                        }
                    }
                }
            }
            catch
            {
            }
            return "Consolas";
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyDarkTitleBar(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return;
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            }
            catch { }
            try
            {
                int corner = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(handle, 33, ref corner, sizeof(int));
            }
            catch { }
            try
            {
                int captionBgr = WindowBg.R | (WindowBg.G << 8) | (WindowBg.B << 16);
                DwmSetWindowAttribute(handle, 35, ref captionBgr, sizeof(int));
            }
            catch { }
        }

        public static void GetSemanticColors(SemanticTone tone, out Color dot, out Color bg, out Color fg)
        {
            switch (tone)
            {
                case SemanticTone.Success:
                    dot = SuccessDot; bg = SuccessBg; fg = SuccessText; return;
                case SemanticTone.Warning:
                    dot = WarningDot; bg = WarningBg; fg = WarningText; return;
                case SemanticTone.Challenge:
                    dot = ChallengeDot; bg = ChallengeBg; fg = ChallengeText; return;
                case SemanticTone.Error:
                    dot = ErrorDot; bg = ErrorBg; fg = ErrorText; return;
                case SemanticTone.Info:
                    dot = InfoDot; bg = InfoBg; fg = InfoText; return;
                default:
                    dot = NeutralDot; bg = NeutralBg; fg = NeutralText; return;
            }
        }

        public static Color LatencyColor(double? ms)
        {
            if (!ms.HasValue) return TextMuted;
            if (ms.Value < 250.0) return SuccessDot;
            if (ms.Value <= 600.0) return WarningDot;
            return ErrorDot;
        }

        public static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int r = Math.Max(0, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2));
            if (r <= 0)
            {
                path.AddRectangle(bounds);
                return path;
            }

            int d = r * 2;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRounded(Graphics g, Rectangle bounds, int radius, Color fill)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            using (GraphicsPath path = RoundedRect(bounds, radius))
            using (SolidBrush brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
            }
        }

        public static void DrawRounded(Graphics g, Rectangle bounds, int radius, Color border, float width)
        {
            if (bounds.Width <= 1 || bounds.Height <= 1) return;
            Rectangle rect = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            using (GraphicsPath path = RoundedRect(rect, radius))
            using (Pen pen = new Pen(border, width))
            {
                g.DrawPath(pen, path);
            }
        }

        public static void DrawPill(Graphics g, Rectangle bounds, BadgeSpec badge, bool monoText)
        {
            if (badge == null || bounds.Width < 12 || bounds.Height < 12) return;
            Color dot, bg, fg;
            GetSemanticColors(badge.Tone, out dot, out bg, out fg);
            int radius = bounds.Height / 2;
            FillRounded(g, bounds, radius, bg);
            Font font = monoText ? MonoSmallFont : PillFont;

            int contentX = bounds.X + 8;
            if (badge.ShowDot)
            {
                int dotSize = 6;
                int dotY = bounds.Y + (bounds.Height - dotSize) / 2;
                using (SolidBrush dotBrush = new SolidBrush(dot))
                {
                    g.FillEllipse(dotBrush, contentX, dotY, dotSize, dotSize);
                }
                contentX += dotSize + 5;
            }

            Rectangle textRect = new Rectangle(contentX, bounds.Y, Math.Max(4, bounds.Right - contentX - 6), bounds.Height);
            System.Windows.Forms.TextRenderer.DrawText(
                g,
                badge.Text ?? string.Empty,
                font,
                textRect,
                fg,
                System.Windows.Forms.TextFormatFlags.VerticalCenter
                    | (badge.ShowDot ? System.Windows.Forms.TextFormatFlags.Left : System.Windows.Forms.TextFormatFlags.HorizontalCenter)
                    | System.Windows.Forms.TextFormatFlags.EndEllipsis
                    | System.Windows.Forms.TextFormatFlags.NoPrefix);
        }
    }
}
