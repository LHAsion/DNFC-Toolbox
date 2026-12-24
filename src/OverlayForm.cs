using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dnfclf
{
    public sealed class DpsOverlayForm : Form
    {
        private const int WM_NCLBUTTONDOWN = 0x00a1;
        private const int WM_DISPLAYCHANGE = 0x007e;
        private const int WM_DPICHANGED = 0x02e0;
        private const int HTCAPTION = 0x0002;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int ULW_ALPHA = 0x00000002;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        private const int OverlayWidth = 310;
        private const int OverlayHeight = 200;
        private const int RowLeft = 10;
        private const int FirstRowTop = 39;
        private const int RowWidth = 290;
        private const int RowHeight = 30;
        private const int RowGap = 9;
        private const float SlantWidth = 12f;
        private const float TextHorizontalPadding = 14f;
        private const float NameValueGap = 10f;
        private static readonly Size FixedWindowSize = new Size(OverlayWidth, OverlayHeight);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;

            public POINT(int x, int y)
            {
                X = x;
                Y = y;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int Width;
            public int Height;

            public SIZE(int width, int height)
            {
                Width = width;
                Height = height;
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateLayeredWindow(
            IntPtr hwnd,
            IntPtr hdcDst,
            ref POINT pptDst,
            ref SIZE psize,
            IntPtr hdcSrc,
            ref POINT pptSrc,
            int crKey,
            ref BLENDFUNCTION pblend,
            int dwFlags);

        private static readonly Color[] FillStarts = new Color[]
        {
            Color.FromArgb(255, 168, 50, 76),
            Color.FromArgb(255, 200, 88, 45),
            Color.FromArgb(255, 179, 121, 36),
            Color.FromArgb(255, 157, 128, 34)
        };

        private static readonly Color[] FillEnds = new Color[]
        {
            Color.FromArgb(255, 223, 91, 111),
            Color.FromArgb(255, 239, 124, 71),
            Color.FromArgb(255, 221, 161, 60),
            Color.FromArgb(255, 204, 169, 58)
        };

        private static readonly Color[] TrackColors = new Color[]
        {
            Color.FromArgb(184, 78, 22, 36),
            Color.FromArgb(189, 88, 39, 22),
            Color.FromArgb(189, 78, 54, 18),
            Color.FromArgb(189, 72, 58, 18)
        };

        private static readonly Color[] BorderColors = new Color[]
        {
            Color.FromArgb(122, 224, 92, 114),
            Color.FromArgb(128, 240, 122, 69),
            Color.FromArgb(122, 222, 162, 62),
            Color.FromArgb(117, 208, 174, 58)
        };

        private readonly Font titleFont = new Font(
            "Microsoft YaHei UI", 16f, FontStyle.Bold, GraphicsUnit.Pixel);
        private readonly Font nameFont = new Font(
            "Microsoft YaHei UI", 15f, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly Font rowFont = new Font(
            "Microsoft YaHei UI", 13.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly List<DpsPlayer> ranked = new List<DpsPlayer>();
        private DpsState state = DpsState.Offline("等待读取队伍数据");
        private bool lastLayeredRenderSucceeded;
        private bool userMoved;
        private bool applyingPlacement;
        private bool hasGameViewport;
        private Rectangle gameViewport;

        internal bool LastLayeredRenderSucceeded
        {
            get { return lastLayeredRenderSucceeded; }
        }

        public DpsOverlayForm()
        {
            Text = "DPS";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = DpsPlacementPolicy.Resolve(CurrentViewport(), FixedWindowSize);
            ClientSize = FixedWindowSize;
            MinimumSize = FixedWindowSize;
            MaximumSize = FixedWindowSize;
            BackColor = Color.Black;
            TopMost = true;
            DoubleBuffered = true;
            Cursor = Cursors.SizeAll;
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (!IsDisposed && IsHandleCreated &&
                (m.Msg == WM_DISPLAYCHANGE || m.Msg == WM_DPICHANGED))
            {
                ApplyPlacement();
            }
        }

        internal void UpdateGameViewport(Rectangle viewport)
        {
            if (IsDisposed)
                return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<Rectangle>(UpdateGameViewport), viewport);
                return;
            }

            if (viewport.Width > 0 && viewport.Height > 0)
            {
                gameViewport = viewport;
                hasGameViewport = true;
            }
            else
            {
                gameViewport = Rectangle.Empty;
                hasGameViewport = false;
            }
            ApplyPlacement();
        }

        private Rectangle CurrentViewport()
        {
            if (hasGameViewport)
                return gameViewport;
            Screen screen = Screen.PrimaryScreen;
            return screen != null ? screen.Bounds : new Rectangle(0, 0, 1920, 1080);
        }

        private void ApplyPlacement()
        {
            Rectangle viewport = CurrentViewport();
            Point desiredLocation = userMoved
                ? DpsPlacementPolicy.Clamp(Location, viewport, FixedWindowSize)
                : DpsPlacementPolicy.Resolve(viewport, FixedWindowSize);
            ReapplyFixedBounds(desiredLocation);
        }

        private void ReapplyFixedBounds(Point desiredLocation)
        {
            Rectangle target = new Rectangle(desiredLocation, FixedWindowSize);
            applyingPlacement = true;
            try
            {
                if (Bounds != target)
                    Bounds = target;
            }
            finally
            {
                applyingPlacement = false;
            }
            if (Visible)
                RenderLayeredWindow();
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (!applyingPlacement && Visible && !IsDisposed)
                userMoved = true;
        }

        public void UpdateState(DpsState nextState)
        {
            if (IsDisposed)
                return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<DpsState>(UpdateState), nextState);
                return;
            }

            state = nextState ?? DpsState.Offline("等待读取队伍数据");
            ranked.Clear();
            if (state.players != null)
            {
                for (int i = 0; i < state.players.Count; i++)
                {
                    DpsPlayer player = state.players[i];
                    if (player != null)
                        ranked.Add(player);
                }
            }
            ranked.Sort(delegate(DpsPlayer a, DpsPlayer b)
            {
                double damageA = SafeDamage(a.totalDamage);
                double damageB = SafeDamage(b.totalDamage);
                int byDamage = damageB.CompareTo(damageA);
                if (byDamage != 0)
                    return byDamage;
                return a.index.CompareTo(b.index);
            });
            RefreshOverlay();
        }

        public void UpdateProgress(string progress)
        {
            // 新版悬浮窗只保留标题和四条数据条，不再显示准备进度等辅助文字。
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Visible)
                RenderLayeredWindow();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible)
                RenderLayeredWindow();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 透明背景必须保留 alpha，不能由 WinForms 用不透明底色清屏。
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Transparent);
            RenderScene(e.Graphics);
        }

        private void RefreshOverlay()
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            if (Visible)
                RenderLayeredWindow();
            else
                Invalidate();
        }

        private void RenderLayeredWindow()
        {
            if (IsDisposed || !IsHandleCreated || !Visible)
                return;

            using (Bitmap bitmap = new Bitmap(
                OverlayWidth, OverlayHeight, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.Transparent);
                    RenderScene(graphics);
                }

                IntPtr screenDc = GetDC(IntPtr.Zero);
                IntPtr memoryDc = CreateCompatibleDC(screenDc);
                IntPtr hBitmap = IntPtr.Zero;
                IntPtr previousObject = IntPtr.Zero;
                try
                {
                    hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                    previousObject = SelectObject(memoryDc, hBitmap);

                    POINT destination = new POINT(Location.X, Location.Y);
                    SIZE size = new SIZE(OverlayWidth, OverlayHeight);
                    POINT source = new POINT(0, 0);
                    BLENDFUNCTION blend = new BLENDFUNCTION();
                    blend.BlendOp = AC_SRC_OVER;
                    blend.BlendFlags = 0;
                    blend.SourceConstantAlpha = 255;
                    blend.AlphaFormat = AC_SRC_ALPHA;

                    lastLayeredRenderSucceeded = UpdateLayeredWindow(
                        Handle,
                        screenDc,
                        ref destination,
                        ref size,
                        memoryDc,
                        ref source,
                        0,
                        ref blend,
                        ULW_ALPHA);
                }
                finally
                {
                    if (previousObject != IntPtr.Zero)
                        SelectObject(memoryDc, previousObject);
                    if (hBitmap != IntPtr.Zero)
                        DeleteObject(hBitmap);
                    if (memoryDc != IntPtr.Zero)
                        DeleteDC(memoryDc);
                    if (screenDc != IntPtr.Zero)
                        ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        private void RenderScene(Graphics graphics)
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using (GraphicsPath cardPath = RoundedRect(
                new RectangleF(0f, 0f, OverlayWidth, OverlayHeight), 16f))
            using (SolidBrush cardBrush = new SolidBrush(Color.FromArgb(156, 12, 16, 22)))
                graphics.FillPath(cardBrush, cardPath);

            using (StringFormat titleFormat = new StringFormat(StringFormat.GenericTypographic))
            using (SolidBrush titleBrush = new SolidBrush(Color.White))
            {
                titleFormat.Alignment = StringAlignment.Near;
                titleFormat.LineAlignment = StringAlignment.Near;
                titleFormat.FormatFlags |= StringFormatFlags.NoWrap;
                graphics.DrawString(
                    "DPS",
                    titleFont,
                    titleBrush,
                    new RectangleF(14f, 11f, 80f, 19f),
                    titleFormat);
            }

            double teamTotal = TeamTotal();
            for (int slot = 0; slot < 4; slot++)
            {
                RectangleF row = new RectangleF(
                    RowLeft,
                    FirstRowTop + slot * (RowHeight + RowGap),
                    RowWidth,
                    RowHeight);
                DpsPlayer player = slot < ranked.Count ? ranked[slot] : null;
                double percent = 0;
                if (player != null && teamTotal > 0)
                {
                    percent = SafeDamage(player.totalDamage) / teamTotal * 100.0;
                    percent = Math.Max(0, Math.Min(100, percent));
                }
                DrawRow(graphics, row, slot, player, percent);
            }
        }

        private void DrawRow(
            Graphics graphics,
            RectangleF row,
            int slot,
            DpsPlayer player,
            double percent)
        {
            Color fillStart = FillStarts[slot];
            Color fillEnd = FillEnds[slot];
            Color trackColor = TrackColors[slot];
            Color borderColor = BorderColors[slot];
            int roundedPercent = (int)Math.Round(
                percent, MidpointRounding.AwayFromZero);
            roundedPercent = Math.Max(0, Math.Min(100, roundedPercent));

            using (GraphicsPath rowPath = RoundedRect(row, RowHeight / 2f))
            using (SolidBrush trackBrush = new SolidBrush(trackColor))
                graphics.FillPath(trackBrush, rowPath);

            if (player != null && roundedPercent > 0)
            {
                // 斜切宽 12px，左右各补偿 6px，使填充面积与中心边界严格对应显示百分比。
                float fillWidth = roundedPercent >= 100
                    ? RowWidth + SlantWidth
                    : (float)(RowWidth * roundedPercent / 100.0 + SlantWidth / 2f);
                PointF[] points = new PointF[]
                {
                    new PointF(row.Left, row.Top),
                    new PointF(row.Left + fillWidth, row.Top),
                    new PointF(row.Left + fillWidth - SlantWidth, row.Bottom),
                    new PointF(row.Left, row.Bottom)
                };

                using (GraphicsPath capsulePath = RoundedRect(row, RowHeight / 2f))
                using (GraphicsPath fillPath = new GraphicsPath())
                {
                    fillPath.AddPolygon(points);
                    GraphicsState saved = graphics.Save();
                    try
                    {
                        graphics.SetClip(capsulePath);
                        graphics.SetClip(fillPath, CombineMode.Intersect);

                        RectangleF gradientBounds = new RectangleF(
                            row.Left, row.Top, fillWidth, row.Height);
                        using (LinearGradientBrush fillBrush = new LinearGradientBrush(
                            gradientBounds, fillStart, fillEnd, LinearGradientMode.Horizontal))
                            graphics.FillRectangle(fillBrush, row.Left, row.Top, fillWidth, row.Height);

                        using (Pen stripePen = new Pen(Color.FromArgb(15, 255, 255, 255), 1.2f))
                        {
                            for (float startX = row.Left - row.Height;
                                startX <= row.Right + row.Height;
                                startX += 7f)
                            {
                                graphics.DrawLine(
                                    stripePen,
                                    startX,
                                    row.Bottom,
                                    startX + row.Height,
                                    row.Top);
                            }
                        }
                    }
                    finally
                    {
                        graphics.Restore(saved);
                    }
                }
            }

            using (GraphicsPath sheenPath = RoundedRect(row, RowHeight / 2f))
            using (LinearGradientBrush sheenBrush = new LinearGradientBrush(
                row,
                Color.FromArgb(20, 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255),
                LinearGradientMode.Vertical))
                graphics.FillPath(sheenBrush, sheenPath);

            RectangleF borderRect = new RectangleF(
                row.Left + 0.5f, row.Top + 0.5f, row.Width - 1f, row.Height - 1f);
            using (GraphicsPath borderPath = RoundedRect(borderRect, RowHeight / 2f - 0.5f))
            using (Pen borderPen = new Pen(borderColor, 1f))
                graphics.DrawPath(borderPen, borderPath);

            if (player == null)
                return;

            string name = string.IsNullOrWhiteSpace(player.name)
                ? "玩家 " + (player.index + 1).ToString(CultureInfo.InvariantCulture)
                : player.name.Trim();
            string valueText = FormatDamage(player.totalDamage) + "," +
                roundedPercent.ToString("0", CultureInfo.InvariantCulture) + "%";

            using (StringFormat nameFormat = CreateTextFormat(StringAlignment.Near))
            using (StringFormat valueFormat = CreateTextFormat(StringAlignment.Far))
            using (StringFormat measureFormat = CreateTextFormat(StringAlignment.Near))
            using (SolidBrush textBrush = new SolidBrush(Color.White))
            using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(115, 0, 0, 0)))
            {
                float valueWidth = graphics.MeasureString(
                    valueText, rowFont, new PointF(0, 0), measureFormat).Width;
                float valueRight = row.Right - TextHorizontalPadding;
                RectangleF valueRect = new RectangleF(
                    valueRight - valueWidth - 2f,
                    row.Top - 2.5f,
                    valueWidth + 2f,
                    row.Height);
                float nameLeft = row.Left + TextHorizontalPadding;
                float nameWidth = Math.Max(
                    0f, valueRect.Left - NameValueGap - nameLeft);
                RectangleF nameRect = new RectangleF(nameLeft, row.Top - 0.5f, nameWidth, row.Height);

                RectangleF shadowValueRect = valueRect;
                shadowValueRect.Y += 1f;
                RectangleF shadowNameRect = nameRect;
                shadowNameRect.Y += 1f;

                if (nameWidth > 1f)
                {
                    graphics.DrawString(name, nameFont, shadowBrush, shadowNameRect, nameFormat);
                    graphics.DrawString(name, nameFont, textBrush, nameRect, nameFormat);
                }
                graphics.DrawString(valueText, rowFont, shadowBrush, shadowValueRect, valueFormat);
                graphics.DrawString(valueText, rowFont, textBrush, valueRect, valueFormat);
            }
        }

        private static StringFormat CreateTextFormat(StringAlignment alignment)
        {
            StringFormat format = new StringFormat(StringFormat.GenericTypographic);
            format.Alignment = alignment;
            format.LineAlignment = StringAlignment.Center;
            format.Trimming = StringTrimming.EllipsisCharacter;
            format.FormatFlags = StringFormatFlags.NoWrap;
            return format;
        }

        private double TeamTotal()
        {
            if (ranked.Count == 0)
                return 0;
            double sum = 0;
            for (int i = 0; i < ranked.Count; i++)
                sum += SafeDamage(ranked[i].totalDamage);
            return sum;
        }

        private static double SafeDamage(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0)
                return 0;
            return value;
        }

        private static string FormatDamage(double value)
        {
            double safe = SafeDamage(value);
            if (safe >= 1000000000.0)
                return (safe / 1000000000.0).ToString("0.##", CultureInfo.InvariantCulture) + "G";
            if (safe >= 1000000.0)
                return (safe / 1000000.0).ToString("0.##", CultureInfo.InvariantCulture) + "M";
            if (safe >= 1000.0)
                return (safe / 1000.0).ToString("0.##", CultureInfo.InvariantCulture) + "K";
            return Math.Round(safe, MidpointRounding.AwayFromZero).ToString(
                "0", CultureInfo.InvariantCulture);
        }

        private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            float diameter = radius * 2f;
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180f, 90f);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270f, 90f);
            path.AddArc(
                bounds.Right - diameter,
                bounds.Bottom - diameter,
                diameter,
                diameter,
                0f,
                90f);
            path.AddArc(
                bounds.Left,
                bounds.Bottom - diameter,
                diameter,
                diameter,
                90f,
                90f);
            path.CloseFigure();
            return path;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                titleFont.Dispose();
                nameFont.Dispose();
                rowFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
