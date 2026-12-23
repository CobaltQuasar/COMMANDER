using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace TimeCommander
{
    public sealed class AnalogClockControl : FrameworkElement
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
        private bool _showSecondHand = true;

        public bool ShowSecondHand
        {
            get => _showSecondHand;
            set
            {
                if (_showSecondHand == value)
                {
                    return;
                }

                _showSecondHand = value;
                InvalidateVisual();
            }
        }

        public AnalogClockControl()
        {
            Loaded += (_, _) =>
            {
                ThemeManager.Changed += ThemeManager_Changed;
                _timer.Tick += (_, _) => InvalidateVisual();
                _timer.Start();
            };
            Unloaded += (_, _) =>
            {
                _timer.Stop();
                ThemeManager.Changed -= ThemeManager_Changed;
            };
        }

        private void ThemeManager_Changed(object? sender, EventArgs e)
        {
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);

            double size = Math.Min(ActualWidth, ActualHeight);
            if (size < 40)
            {
                return;
            }

            var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
            double radius = size / 2.0 - 8.0;
            if (radius <= 10)
            {
                return;
            }

            var faceBrush = ThemeManager.TileFill;
            var accentBrush = ThemeManager.Accent;
            var primaryBrush = ThemeManager.TextPrimary;
            var secondaryBrush = ThemeManager.TextSecondary;
            var statusBrush = ThemeManager.Status;

            dc.DrawEllipse(faceBrush, new Pen(accentBrush, Math.Max(2.0, radius * 0.03)), center, radius, radius);

            var minorTickPen = new Pen(secondaryBrush, 1.0);
            var majorTickPen = new Pen(primaryBrush, Math.Max(1.5, radius * 0.012));
            for (int i = 0; i < 60; i++)
            {
                double angle = i * 6.0 * Math.PI / 180.0;
                bool major = i % 5 == 0;
                double outer = radius * 0.93;
                double inner = radius * (major ? 0.83 : 0.89);
                Point p1 = PointOnCircle(center, angle, inner);
                Point p2 = PointOnCircle(center, angle, outer);
                dc.DrawLine(major ? majorTickPen : minorTickPen, p1, p2);
            }

            DrawNumber(dc, "12", center, radius * 0.70, 0.0, radius, primaryBrush);
            DrawNumber(dc, "3", center, radius * 0.70, 90.0, radius, primaryBrush);
            DrawNumber(dc, "6", center, radius * 0.70, 180.0, radius, primaryBrush);
            DrawNumber(dc, "9", center, radius * 0.70, 270.0, radius, primaryBrush);

            DateTime now = DateTime.Now;
            double hourAngle = ((now.Hour % 12) + now.Minute / 60.0 + now.Second / 3600.0) * 30.0;
            double minuteAngle = (now.Minute + now.Second / 60.0) * 6.0;
            double secondAngle = now.Second * 6.0;

            var hourPen = new Pen(accentBrush, Math.Max(4.0, radius * 0.035))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            var minutePen = new Pen(accentBrush, Math.Max(2.5, radius * 0.022))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            var secondPen = new Pen(statusBrush, Math.Max(1.2, radius * 0.009))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };

            DrawHand(dc, hourPen, center, hourAngle, radius * 0.48);
            DrawHand(dc, minutePen, center, minuteAngle, radius * 0.70);
            if (ShowSecondHand)
            {
                DrawHand(dc, secondPen, center, secondAngle, radius * 0.82);
            }

            dc.DrawEllipse(accentBrush, null, center, Math.Max(3.5, radius * 0.04), Math.Max(3.5, radius * 0.04));
        }

        private void DrawNumber(DrawingContext dc, string text, Point center, double distance,
                                double angleDegrees, double radius, Brush brush)
        {
            double fontSize = Math.Max(10.0, radius * 0.16);
            var typeface = new Typeface(BiosUI.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var formatted = new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                brush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);

            Point point = PointOnCircle(center, angleDegrees * Math.PI / 180.0, distance);
            dc.DrawText(formatted, new Point(point.X - formatted.Width / 2.0, point.Y - formatted.Height / 2.0));
        }

        private static void DrawHand(DrawingContext dc, Pen pen, Point center, double angleDegrees, double length)
        {
            Point end = PointOnCircle(center, angleDegrees * Math.PI / 180.0, length);
            dc.DrawLine(pen, center, end);
        }

        private static Point PointOnCircle(Point center, double angleRadians, double radius)
        {
            double adjusted = angleRadians - Math.PI / 2.0;
            return new Point(
                center.X + Math.Cos(adjusted) * radius,
                center.Y + Math.Sin(adjusted) * radius);
        }
    }
}
