using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Desktop_Frames
{
    /// <summary>
    /// The frame's outer border. In the glass style it paints a frosted, rounded panel itself,
    /// optionally with a soft feathered edge instead of a hard outline. It is still a Border,
    /// so all code that looks for "window.Content as Border" keeps working.
    /// </summary>
    internal sealed class GlassFrameBorder : Border
    {
        private static readonly Brush HitTestBrush = CreateHitTestBrush();

        private Brush? _fill;
        private double _opacity;
        private double _feather;
        private bool _active;

        /// <summary>True when the frame was given its own border color in Customize Frame.</summary>
        internal bool HasCustomBorder { get; set; }

        private static Brush CreateHitTestBrush()
        {
            // Layered windows only receive mouse input where a pixel is not fully transparent.
            var b = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            b.Freeze();
            return b;
        }

        internal void ApplyGlass(Color baseColor)
        {
            _active = true;
            _opacity = Math.Clamp(SettingsManager.GlassOpacity / 100.0, 0, 1);
            int edge = SettingsManager.GlassEdge;
            _feather = edge == 0 ? Math.Max(0, SettingsManager.GlassSoftness) : 0;
            _fill = CreateFill(baseColor);

            Background = HitTestBrush;
            // Keep the header and icons out of the faded fringe of a soft edge.
            Padding = new Thickness(Math.Round(_feather * 0.5));
            if (!SettingsManager.FramesWithNoRoundCorners)
                CornerRadius = new CornerRadius(SettingsManager.GlassCornerRadius);

            if (!HasCustomBorder)
            {
                if (edge == 1)
                {
                    BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
                    BorderThickness = new Thickness(1);
                }
                else
                {
                    BorderBrush = null;
                    BorderThickness = new Thickness(0);
                }
            }
            InvalidateVisual();
        }

        internal void ClearGlass()
        {
            if (!_active) return;
            _active = false;
            _fill = null;
            Padding = new Thickness(0);
            InvalidateVisual();
        }

        private static Brush CreateFill(Color baseColor)
        {
            // Mostly near-black with a hint of the frame color, slightly lighter at the top.
            Color dark = Color.FromRgb(16, 17, 22);
            Color Mix(Color a, Color b, double t) => Color.FromRgb(
                (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
            Color body = Mix(baseColor, dark, 0.82);
            Color top = Mix(body, Colors.White, 0.06);

            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            brush.GradientStops.Add(new GradientStop(top, 0));
            brush.GradientStops.Add(new GradientStop(body, 1));
            brush.Freeze();
            return brush;
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_active && _fill != null && _opacity > 0)
            {
                double w = RenderSize.Width, h = RenderSize.Height;
                double radius = SettingsManager.FramesWithNoRoundCorners ? 0 : CornerRadius.TopLeft;
                double feather = Math.Min(_feather, Math.Min(w, h) / 2 - 1);

                if (feather < 1)
                {
                    dc.PushOpacity(_opacity);
                    dc.DrawRoundedRectangle(_fill, null, new Rect(0, 0, w, h), radius, radius);
                    dc.Pop();
                }
                else
                {
                    // Stack slightly inset copies. Each adds a little opacity, so the panel fades
                    // out smoothly across the edge and reaches the chosen opacity in the middle.
                    // Each ring raises the total opacity along a smooth curve, starting near zero
                    // at the outer edge, so the panel melts into the wallpaper with no outline.
                    int steps = (int)Math.Clamp(Math.Round(feather), 4, 40);
                    double previous = 0;
                    for (int i = 0; i < steps; i++)
                    {
                        double t = (i + 1) / (double)steps;
                        double target = _opacity * t * t * (3 - 2 * t); // smoothstep
                        double layer = previous >= 1 ? 0 : 1 - (1 - target) / (1 - previous);
                        previous = target;
                        if (layer <= 0) continue;

                        double inset = feather * i / steps;
                        var rect = new Rect(inset, inset, w - 2 * inset, h - 2 * inset);
                        if (rect.Width <= 0 || rect.Height <= 0) break;
                        double r = Math.Max(radius - inset * 0.5, 0) + feather * 0.5;
                        r = Math.Min(r, Math.Min(rect.Width, rect.Height) / 2);
                        dc.PushOpacity(layer);
                        dc.DrawRoundedRectangle(_fill, null, rect, r, r);
                        dc.Pop();
                    }
                }
            }
            base.OnRender(dc);
        }
    }
}
