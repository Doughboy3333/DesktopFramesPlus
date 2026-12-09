using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Desktop_Frames.Layouts;

namespace Desktop_Frames
{
    /// <summary>
    /// Scales a frame's icons to fill the frame instead of scrolling. For the current frame
    /// size it tries every column count, keeps the arrangement that gives the biggest icons,
    /// and never goes below the frame's chosen icon size. Resizing a frame smaller than that
    /// minimum is blocked; only if the frame would have to be very large (big portals) does it
    /// fall back to scrolling at the minimum size.
    /// </summary>
    internal sealed class AutoFitIcons
    {
        private const double MaxIcon = 128;
        private static readonly ConditionalWeakTable<WrapPanel, AutoFitIcons> Attached = new();

        private readonly ScrollViewer scroller;
        private readonly WrapPanel panel;
        private readonly Func<object> frame;
        private readonly Func<double>? headerHeight;
        private int lastCount = -1;
        private bool pending;

        private AutoFitIcons(ScrollViewer scroller, WrapPanel panel, Func<object> frame, Func<double>? headerHeight)
        {
            this.scroller = scroller;
            this.panel = panel;
            this.frame = frame;
            this.headerHeight = headerHeight;
            scroller.SizeChanged += (_, _) => Schedule();
            panel.LayoutUpdated += (_, _) =>
            {
                int count = VisibleTiles().Count;
                if (count != lastCount) Schedule();
            };
        }

        internal static void Attach(ScrollViewer scroller, WrapPanel panel, Func<object> frame, Func<double>? headerHeight = null)
        {
            if (Attached.TryGetValue(panel, out _)) return;
            var fitter = new AutoFitIcons(scroller, panel, frame, headerHeight);
            Attached.Add(panel, fitter);
            fitter.Schedule();
        }

        /// <summary>Re-fit every frame, for example after Options were saved.</summary>
        internal static void RefitAll()
        {
            foreach (var pair in Attached) pair.Value.Schedule();
        }

        /// <summary>Re-fit after something reset tile sizes (for example Customize Frame).</summary>
        internal static void Refit(DependencyObject? panel)
        {
            if (panel is WrapPanel wp && Attached.TryGetValue(wp, out var fitter)) fitter.Schedule();
        }

        private static bool Enabled => SettingsManager.AutoFitIcons;

        private void Schedule()
        {
            if (pending) return;
            pending = true;
            panel.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                pending = false;
                try { Fit(); }
                catch (Exception ex)
                {
                    LogManager.Log(LogManager.LogLevel.Debug, LogManager.LogCategory.IconHandling, $"Auto-fit failed: {ex.Message}");
                }
            }));
        }

        private List<FrameworkElement> VisibleTiles() =>
            panel.Children.OfType<FrameworkElement>().Where(t => t.Visibility == Visibility.Visible).ToList();

        private double MinIcon => Framemanager.GetFrameIconPixels(frame());

        // Tile geometry for an icon of size s (device-independent pixels).
        private static double LabelFont(double s) => Math.Clamp(9.5 + s * 0.035, 10, 13);
        private static double TileWidth(double s) => Math.Max(s + 26, s * 1.45);
        private static double TileHeight(double s, int lines = 2) => s + 10 + lines * LabelFont(s) * 1.35;

        // Longest label, used to decide whether labels need one line or two.
        private int longestLabel = 8;
        private int LabelLines(double s, double cellW) =>
            longestLabel * LabelFont(s) * 0.56 > cellW - 6 ? 2 : 1;

        /// <summary>Largest icon size that fits n tiles in w x h, and the column count for it.</summary>
        private (double Size, int Columns) Best(int n, double w, double h)
        {
            double best = 0; int bestCols = 1;
            for (int cols = 1; cols <= n; cols++)
            {
                int rows = (int)Math.Ceiling(n / (double)cols);
                double cellW = w / cols, cellH = h / rows;
                double byWidth = Math.Min(cellW - 26, cellW / 1.45);
                double s = Solve(cellH, byWidth, cellW);
                if (s > best + 0.5) { best = s; bestCols = cols; }
            }
            return (best, bestCols);
        }

        // Largest s <= cap whose tile fits in cellH.
        private double Solve(double cellH, double cap, double cellW)
        {
            double lo = 0, hi = Math.Max(0, cap);
            for (int i = 0; i < 20; i++)
            {
                double mid = (lo + hi) / 2;
                if (TileHeight(mid, LabelLines(mid, cellW)) <= cellH) lo = mid; else hi = mid;
            }
            return lo;
        }

        private void Fit()
        {
            var tiles = VisibleTiles();
            lastCount = tiles.Count;
            if (!Enabled || tiles.Count == 0) return;

            double w = scroller.ActualWidth, h = scroller.ActualHeight;
            if (w < 20 || h < 20) return;

            // In the glass style the header floats over the top of the icon area; keep the first
            // row below it, but count that space as part of the top margin.
            double header = Math.Max(0, headerHeight?.Invoke() ?? 0);
            longestLabel = Math.Max(4, tiles.Select(t => (t as Panel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text?.Length ?? 0).DefaultIfEmpty(0).Max());

            double min = MinIcon;
            var (size, cols) = Best(tiles.Count, w - 1, h - header - 1);
            bool fits = size >= min;
            if (fits)
            {
                size = Math.Min(MaxIcon, Math.Floor(size / 4) * 4);
                size = Math.Max(size, min);
            }
            else
            {
                // Too many items for this frame even at the minimum size: scroll at the minimum.
                size = min;
                cols = Math.Max(1, (int)Math.Floor((w - 1) / TileWidth(min)));
            }

            int rows = (int)Math.Ceiling(tiles.Count / (double)cols);
            double tileW = fits ? Math.Floor(TileWidth(size)) : Math.Floor((w - 1) / cols * 10) / 10;
            double font = LabelFont(size);
            foreach (var tile in tiles)
            {
                tile.Margin = new Thickness(0);
                tile.Width = tileW;
                tile.Height = double.NaN;
                if (tile is Panel p)
                {
                    foreach (var child in p.Children.OfType<FrameworkElement>())
                    {
                        if (child is FrameIconImage img) { img.Width = img.Height = size; }
                        else if (child is Grid g && g.Children.OfType<FrameIconImage>().FirstOrDefault() is FrameIconImage gi)
                        {
                            gi.Width = gi.Height = size;
                            g.Width = tileW;
                            g.Height = size + gi.Margin.Top + gi.Margin.Bottom;
                        }
                        else if (child is TextBlock label)
                        {
                            label.MaxWidth = Math.Max(20, tileW - 6);
                            label.FontSize = font;
                        }
                    }
                }
            }

            if (fits)
            {
                // Same height for every tile so rows line up.
                double tileH = 0;
                foreach (var tile in tiles)
                {
                    tile.Measure(new Size(tileW, double.PositiveInfinity));
                    tileH = Math.Max(tileH, tile.DesiredSize.Height);
                }
                tileH = Math.Ceiling(tileH);

                // Even spacing: the gap at each edge equals the gap between icons.
                double gx = Math.Max(0, Math.Floor((w - 1 - cols * tileW) / (cols + 1)));
                double slackH = Math.Max(0, h - 1 - rows * tileH);
                double gy = slackH / (rows + 1);
                double v, top;
                if (gy >= header) { v = gy / 2; top = gy / 2; }
                else { v = Math.Max(0, (slackH - header) / rows / 2); top = Math.Max(0, header - v); }
                v = Math.Floor(v); top = Math.Floor(top);

                foreach (var tile in tiles)
                {
                    tile.Height = tileH;
                    tile.Margin = new Thickness(gx / 2, v, gx / 2, v);
                }
                panel.Margin = new Thickness(gx / 2, top, gx / 2, 0);
            }
            else
            {
                panel.Margin = new Thickness(0, header, 0, 0);
            }

            panel.HorizontalAlignment = HorizontalAlignment.Stretch;
            panel.VerticalAlignment = VerticalAlignment.Top;
            scroller.VerticalScrollBarVisibility = fits
                ? ScrollBarVisibility.Disabled
                : (SettingsManager.DisableFrameScrollbars ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto);
        }

        // ------------------------------------------------------------------
        // Minimum frame size while resizing (called from WM_SIZING)
        // ------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        /// <summary>
        /// Keeps the frame big enough to show every icon at the frame's chosen icon size.
        /// Returns true when it changed the proposed rectangle.
        /// </summary>
        internal static bool ConstrainResize(NonActivatingWindow window, IntPtr rectPointer, FrameResizeEdges edges)
        {
            if (!Enabled || rectPointer == IntPtr.Zero) return false;
            var panel = Framemanager.FindFrameIconPanel(window);
            if (panel == null || !Attached.TryGetValue(panel, out var fitter)) return false;
            int n = fitter.VisibleTiles().Count;
            if (n == 0 || fitter.scroller.ActualWidth <= 0) return false;

            var dpi = VisualTreeHelper.GetDpi(window);
            double sx = dpi.DpiScaleX, sy = dpi.DpiScaleY;
            // Everything around the icon area (header, padding, borders) in device pixels.
            double chromeW = (window.ActualWidth - fitter.scroller.ActualWidth) * sx;
            double chromeH = (window.ActualHeight - fitter.scroller.ActualHeight + (fitter.headerHeight?.Invoke() ?? 0)) * sy;

            double min = fitter.MinIcon;
            double tileW = TileWidth(min) * sx + 1, tileH = TileHeight(min, fitter.LabelLines(min, TileWidth(min))) * sy + 1;

            var r = Marshal.PtrToStructure<NativeRect>(rectPointer);
            double areaW = r.Right - r.Left - chromeW;
            double areaH = r.Bottom - r.Top - chromeH;

            // Large portals would need a huge frame; let those scroll instead.
            var work = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle).WorkingArea;
            if (n * tileW * tileH > work.Width * work.Height * 0.6) return false;

            bool horizontal = (edges & (FrameResizeEdges.Left | FrameResizeEdges.Right)) != 0;
            bool vertical = (edges & (FrameResizeEdges.Top | FrameResizeEdges.Bottom)) != 0;
            double needW = areaW, needH = areaH;

            if (vertical)
            {
                int colsFit = Math.Max(1, (int)Math.Floor(areaW / tileW));
                int rows = (int)Math.Ceiling(n / (double)Math.Min(colsFit, n));
                needH = Math.Max(areaH, rows * tileH);
            }
            if (horizontal)
            {
                int rowsFit = (int)Math.Floor(needH / tileH);
                if (rowsFit < 1) { rowsFit = 1; needH = Math.Max(needH, tileH); }
                int cols = (int)Math.Ceiling(n / (double)rowsFit);
                needW = Math.Max(needW, cols * tileW);
            }
            needW = Math.Max(needW, tileW);
            needH = Math.Max(needH, tileH);

            int addW = (int)Math.Ceiling(needW - areaW);
            int addH = (int)Math.Ceiling(needH - areaH);
            if (addW <= 0 && addH <= 0) return false;

            if (addW > 0)
            {
                if ((edges & FrameResizeEdges.Left) != 0) r.Left -= addW; else r.Right += addW;
            }
            if (addH > 0)
            {
                if ((edges & FrameResizeEdges.Top) != 0) r.Top -= addH; else r.Bottom += addH;
            }
            Marshal.StructureToPtr(r, rectPointer, false);
            return true;
        }
    }
}
