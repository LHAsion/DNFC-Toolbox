using System;
using System.Drawing;

namespace Dnfclf
{
    internal static class DpsPlacementPolicy
    {
        // 以游戏客户区左上角为原点，按游戏分辨率计算初始位置。
        public const double HorizontalRatio = 0.003;
        public const double VerticalRatio = 0.20;

        public static Point Resolve(Rectangle viewport, Size windowSize)
        {
            if (viewport.Width <= 0 || viewport.Height <= 0)
                return new Point(0, 0);

            int x = viewport.Left + (int)Math.Round(
                viewport.Width * HorizontalRatio,
                MidpointRounding.AwayFromZero);
            int y = viewport.Top + (int)Math.Round(
                viewport.Height * VerticalRatio,
                MidpointRounding.AwayFromZero);
            return Clamp(new Point(x, y), viewport, windowSize);
        }

        public static Point Clamp(Point location, Rectangle viewport, Size windowSize)
        {
            if (viewport.Width <= 0 || viewport.Height <= 0)
                return location;

            int maxX = viewport.Right - windowSize.Width;
            int maxY = viewport.Bottom - windowSize.Height;
            int minX = viewport.Left;
            int minY = viewport.Top;

            if (maxX < minX)
                maxX = minX;
            if (maxY < minY)
                maxY = minY;

            int x = Math.Max(minX, Math.Min(maxX, location.X));
            int y = Math.Max(minY, Math.Min(maxY, location.Y));
            return new Point(x, y);
        }
    }
}
