using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dnfclf
{
    public sealed class StatusToastForm : Form
    {
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int ULW_ALPHA = 0x00000002;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        private const int BaseToastWidth = 172;
        private const int BaseToastHeight = 42;
        private const float BaseFontPixels = 18f;
        private const double BaseViewportHeight = 1080.0;
        // 按游戏客户区比例定位并自适应缩放，任意分辨率下相对位置保持不变。
        private const double AnchorXRatio = 0.7643;
        private const double AnchorYRatio = 0.8181;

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

        private readonly System.Windows.Forms.Timer hideTimer;
        private Font textFont;
        private float cachedFontPixels;
        private int toastWidth = BaseToastWidth;
        private int toastHeight = BaseToastHeight;
        private float currentScale = 1f;
        private string currentText = string.Empty;
        private bool currentEnabled;

        public StatusToastForm()
        {
            Text = "StatusToast";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(BaseToastWidth, BaseToastHeight);
            TopMost = true;
            BackColor = Color.Black;
            hideTimer = new System.Windows.Forms.Timer();
            hideTimer.Interval = 1800;
            hideTimer.Tick += OnHideTimerTick;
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
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW |
                              WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
                return cp;
            }
        }

        public void ShowToast(string text, bool isEnabled, Rectangle gameViewport)
        {
            if (IsDisposed || string.IsNullOrEmpty(text))
                return;
            if (gameViewport.Width <= 0 || gameViewport.Height <= 0)
                return;

            currentText = text;
            currentEnabled = isEnabled;

            double rawScale = gameViewport.Height / BaseViewportHeight;
            if (rawScale < 0.65) rawScale = 0.65;
            else if (rawScale > 2.2) rawScale = 2.2;
            currentScale = (float)rawScale;

            toastWidth = Math.Max(110, (int)Math.Round(BaseToastWidth * currentScale, MidpointRounding.AwayFromZero));
            toastHeight = Math.Max(28, (int)Math.Round(BaseToastHeight * currentScale, MidpointRounding.AwayFromZero));

            int x = gameViewport.Left +
                (int)Math.Round(gameViewport.Width * AnchorXRatio, MidpointRounding.AwayFromZero) -
                toastWidth / 2;
            int y = gameViewport.Top +
                (int)Math.Round(gameViewport.Height * AnchorYRatio, MidpointRounding.AwayFromZero) -
                toastHeight / 2;

            x = Math.Max(gameViewport.Left, Math.Min(gameViewport.Right - toastWidth, x));
            y = Math.Max(gameViewport.Top, Math.Min(gameViewport.Bottom - toastHeight, y));
            SetBounds(x, y, toastWidth, toastHeight);

            if (!Visible)
                Show();
            RenderLayered();

            hideTimer.Stop();
            hideTimer.Start();
        }

        private void OnHideTimerTick(object sender, EventArgs e)
        {
            hideTimer.Stop();
            if (Visible)
                Hide();
        }

        private Font EnsureTextFont(float fontPixels)
        {
            float rounded = (float)Math.Round(fontPixels, 1);
            if (textFont != null && Math.Abs(cachedFontPixels - rounded) < 0.05f)
                return textFont;
            if (textFont != null)
                textFont.Dispose();
            cachedFontPixels = rounded;
            textFont = new Font("Microsoft YaHei UI", rounded, FontStyle.Bold, GraphicsUnit.Pixel);
            return textFont;
        }

        private void RenderLayered()
        {
            if (IsDisposed || !IsHandleCreated || !Visible)
                return;

            int w = toastWidth;
            int h = toastHeight;
            float s = currentScale;
            Font font = EnsureTextFont(BaseFontPixels * s);

            using (Bitmap bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                    Color accent = currentEnabled
                        ? Color.FromArgb(255, 74, 222, 128)
                        : Color.FromArgb(255, 248, 113, 113);
                    Color border = currentEnabled
                        ? Color.FromArgb(160, 74, 222, 128)
                        : Color.FromArgb(220, 248, 113, 113);
                    Color bgColor = currentEnabled
                        ? Color.FromArgb(204, 16, 22, 32)
                        : Color.FromArgb(215, 78, 22, 26);
                    Color textColor = currentEnabled
                        ? Color.White
                        : Color.FromArgb(255, 254, 226, 226);

                    RectangleF pill = new RectangleF(1f, 1f, w - 2f, h - 2f);
                    using (GraphicsPath path = RoundedRect(pill, pill.Height / 2f))
                    using (SolidBrush bg = new SolidBrush(bgColor))
                    using (Pen pen = new Pen(border, Math.Max(1f, 1.2f * s)))
                    {
                        g.FillPath(bg, path);
                        g.DrawPath(pen, path);
                    }

                    float dotSize = 11f * s;
                    float dotX = 16f * s;
                    using (SolidBrush dotBrush = new SolidBrush(accent))
                        g.FillEllipse(dotBrush, dotX, (h - dotSize) / 2f, dotSize, dotSize);

                    float textLeft = dotX + dotSize + 8f * s;
                    using (SolidBrush textBrush = new SolidBrush(textColor))
                    using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
                    {
                        format.Alignment = StringAlignment.Center;
                        format.LineAlignment = StringAlignment.Center;
                        format.FormatFlags |= StringFormatFlags.NoWrap;
                        g.DrawString(
                            currentText,
                            font,
                            textBrush,
                            new RectangleF(textLeft, 0f, w - textLeft - 12f * s, h),
                            format);
                    }
                }

                IntPtr screenDc = GetDC(IntPtr.Zero);
                IntPtr memDc = CreateCompatibleDC(screenDc);
                IntPtr hBitmap = IntPtr.Zero;
                IntPtr prev = IntPtr.Zero;
                try
                {
                    hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                    prev = SelectObject(memDc, hBitmap);
                    POINT dst = new POINT(Location.X, Location.Y);
                    SIZE size = new SIZE(w, h);
                    POINT src = new POINT(0, 0);
                    BLENDFUNCTION blend = new BLENDFUNCTION();
                    blend.BlendOp = AC_SRC_OVER;
                    blend.SourceConstantAlpha = 255;
                    blend.AlphaFormat = AC_SRC_ALPHA;
                    UpdateLayeredWindow(
                        Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
                }
                finally
                {
                    if (prev != IntPtr.Zero) SelectObject(memDc, prev);
                    if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                    if (memDc != IntPtr.Zero) DeleteDC(memDc);
                    if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            float d = radius * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, d, d, 180f, 90f);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270f, 90f);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0f, 90f);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                hideTimer.Stop();
                hideTimer.Dispose();
                if (textFont != null)
                {
                    textFont.Dispose();
                    textFont = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}
