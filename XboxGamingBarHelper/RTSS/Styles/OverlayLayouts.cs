using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace XboxGamingBarHelper.RTSS.Styles
{
    /// <summary>The Panel, Bar and Text looks of the overlay. All numbers are design units.</summary>
    internal static class OverlayLayouts
    {
        private const float Margin = 14;
        private const string PanelFont = "Segoe UI Semibold";
        private const string TextFont = "Bahnschrift";

        /// <param name="frameWidth">Width of the game's picture in pixels.</param>
        /// <param name="scale">Pixels per design unit.</param>
        /// <param name="shiftX">Burn-in shift in pixels.</param>
        public static OverlayCanvas Draw(OverlayStyle style, OverlayContent content, int frameWidth, float scale, int shiftX, int shiftY, int opacity)
        {
            int left = Math.Max(0, (int)(Margin * scale) + shiftX);
            int top = Math.Max(0, (int)(Margin * scale) + shiftY);

            OverlayCanvas canvas;
            switch (style)
            {
                case OverlayStyle.Panel:
                    canvas = new OverlayCanvas(PanelFont, 20, scale, left, top, opacity);
                    DrawPanel(canvas, content);
                    return canvas;
                case OverlayStyle.Bar:
                    canvas = new OverlayCanvas(PanelFont, 18, scale, left, top, opacity);
                    DrawBar(canvas, content, frameWidth / scale - 2 * Margin);
                    return canvas;
                case OverlayStyle.Text:
                    canvas = new OverlayCanvas(TextFont, 20, scale, left, top, opacity);
                    DrawText(canvas, content);
                    return canvas;
                default:
                    throw new ArgumentOutOfRangeException(nameof(style));
            }
        }

        // ---- Panel: a rounded card with usage bars ----

        private const float Pad = 16;

        private static void DrawPanel(OverlayCanvas canvas, OverlayContent content)
        {
            var meters = content.Readings.Where(r => r.IsMeter).ToList();
            var lines = content.Readings.Where(r => !r.IsMeter).ToList();
            // The FPS of the game itself and the name of the upscaler need more room next to the others.
            bool isWide = meters.Any(r => r.Clock != null) || content.Fps != null && (content.BaseFps != null || content.Upscaler != null);
            float width = isWide ? 388 : 300;
            float inner = width - 2 * Pad;

            // The background has to be drawn first but is as high as everything together, so
            // collect the parts, each with its height.
            float height = 0;
            var parts = new List<Action>();
            void Part(float partHeight, Action<float> draw)
            {
                float y = height;
                if (draw != null) parts.Add(() => draw(y));
                height += partHeight;
            }

            void Graph() => Part(48, y => canvas.FrameTimeGraph(Pad, y, inner, 36, content.GraphMaxMs, "E6FFFFFF", OverlayColors.Track));

            if (content.Fps != null) Part(60, y => DrawPanelHeader(canvas, content, y, width));
            else Part(12, null);

            if (content.ShowGraph && !content.GraphAtBottom) Graph();

            foreach (var meter in meters) Part(45, y => DrawPanelMeter(canvas, meter, y, inner));

            if (lines.Count > 0)
            {
                if (meters.Count > 0 || content.ShowGraph)
                {
                    Part(8, y => canvas.Box(Pad, y + 1, inner, 1, 0, OverlayColors.Divider));
                }
                foreach (var row in PairShortLines(lines))
                {
                    Part(26, y => DrawPanelLine(canvas, row, y, inner));
                }
            }

            if (content.ShowGraph && content.GraphAtBottom)
            {
                Part(6, null);
                Graph();
            }
            if (content.CustomTags != null)
            {
                Part(26, y => canvas.Run(Pad, y, inner, 26, OverlayAlign.Left, 80, canvas.Colored(content.CustomTags, OverlayColors.Value)));
            }

            if (parts.Count == 0) return;
            if (parts.Count > 1 || content.Fps == null) height += lines.Count > 0 || content.CustomTags != null ? 10 : 5;

            canvas.Box(0, 0, width, height, 14, OverlayColors.Background);
            foreach (var part in parts) part();
        }

        private static void DrawPanelHeader(OverlayCanvas canvas, OverlayContent content, float y, float width)
        {
            float right = width - Pad;
            float top = y + 17;
            if (content.LowFps != null || content.Resolution != null)
            {
                // Below the frame time, which moves up for it.
                top = y + 7;
                string second = "";
                if (content.Resolution != null) second = canvas.Colored(content.Resolution, OverlayColors.Muted);
                if (content.LowFps != null)
                {
                    if (second.Length > 0) second += "    ";
                    second += canvas.Colored("1% low  ", OverlayColors.Muted) + canvas.Colored(content.LowFps, OverlayColors.Value);
                }
                canvas.Run(right - 180, y + 34, 180, 22, OverlayAlign.Right, 80, second);
            }
            if (content.BaseFps != null)
            {
                const float ChipWidth = 88;
                right -= ChipWidth;
                canvas.Box(right, top, ChipWidth, 26, 12, OverlayColors.Chip);
                canvas.Text(right, top, ChipWidth, 26, OverlayAlign.Center, 75, OverlayColors.ChipText, content.BaseFps + " FPS");
                right -= 10;
            }

            if (content.Upscaler == null)
            {
                canvas.Run(Pad, y + 5, 170, 50, OverlayAlign.Left, 200,
                    canvas.Colored(content.Fps, OverlayColors.Value) + "<S=-80>" + canvas.Colored(" " + content.FpsUnit, OverlayColors.Muted));
            }
            else
            {
                float x = Pad + canvas.Measure(content.FpsWidest, 200) + 4;
                canvas.Text(Pad, y + 5, 130, 50, OverlayAlign.Left, 200, OverlayColors.Value, content.Fps);
                canvas.Text(x, y + 9, 90, 22, OverlayAlign.Left, 80, OverlayColors.Muted, content.FpsUnit);
                canvas.Text(x, y + 31, 130, 20, OverlayAlign.Left, 65, OverlayColors.ChipText, content.Upscaler);
            }
            canvas.Text(right - 76, top - 4, 76, 34, OverlayAlign.Right, 80, OverlayColors.Muted, content.FrameTime);
            if (content.RefreshRate != null)
            {
                right -= canvas.Measure("00.0 ms", 80) + 8;
                canvas.Text(right - 60, top - 4, 60, 34, OverlayAlign.Right, 80, OverlayColors.Muted, content.RefreshRate);
            }
        }

        private static void DrawPanelMeter(OverlayCanvas canvas, OverlayReading meter, float y, float inner)
        {
            canvas.Text(Pad, y, 60, 24, OverlayAlign.Left, 85, meter.Color, meter.Label);
            canvas.Text(Pad + 56, y, 58, 24, OverlayAlign.Right, 85, meter.Main.Color, meter.Main.Text);

            if (meter.Details.Count == 1)
            {
                Detail(meter.Details[0], 114, inner);
            }
            else if (meter.Details.Count > 1)
            {
                Detail(meter.Details[0], 114, 226);
                Detail(meter.Details[1], 226, 268);
            }
            if (meter.Tag != null) canvas.Text(Pad + 122, y, 64, 24, OverlayAlign.Left, 65, meter.Tag.Color, meter.Tag.Text);
            if (meter.Clock != null) Detail(meter.Clock, 268, inner);

            canvas.Box(Pad, y + 27, inner, 5, 2, OverlayColors.Track);
            if (meter.Percent > 0) canvas.Box(Pad, y + 27, inner * Math.Min(100, meter.Percent) / 100, 5, 2, meter.Color);

            void Detail(OverlayCell cell, float from, float to) =>
                canvas.Text(Pad + from, y, to - from, 24, OverlayAlign.Right, 85, cell.Color, cell.Text);
        }

        private static void DrawPanelLine(OverlayCanvas canvas, List<OverlayReading> row, float y, float inner)
        {
            const float Gap = 24;
            float width = row.Count > 1 ? (inner - Gap) / 2 : inner;
            for (int i = 0; i < row.Count; i++)
            {
                float x = Pad + i * (width + Gap);
                canvas.Text(x, y, width, 26, OverlayAlign.Left, 80, OverlayColors.Muted, row[i].Label);
                canvas.Run(x, y, width, 26, OverlayAlign.Right, 80, JoinCells(canvas, row[i]));
            }
        }

        /// <summary>Two short lines share a row; a lone one waits for the next short one.</summary>
        private static List<List<OverlayReading>> PairShortLines(List<OverlayReading> lines)
        {
            var rows = new List<List<OverlayReading>>();
            List<OverlayReading> open = null;
            foreach (var line in lines)
            {
                if (line.IsShort && open != null)
                {
                    open.Add(line);
                    open = null;
                    continue;
                }
                var row = new List<OverlayReading> { line };
                rows.Add(row);
                if (line.IsShort) open = row;
            }
            return rows;
        }

        private static string JoinCells(OverlayCanvas canvas, OverlayReading reading)
        {
            var result = new StringBuilder();
            foreach (var cell in reading.AllCells())
            {
                if (result.Length > 0) result.Append("  ");
                result.Append(canvas.Colored(cell.Text, cell.Color));
            }
            return result.ToString();
        }

        // ---- Bar: rounded strips across the screen ----

        private struct BarPiece
        {
            public string Text;
            public string Color;
            public int Size;
            public float Width;
            public OverlayAlign Align;
            public bool IsGraph;
        }

        private static void DrawBar(OverlayCanvas canvas, OverlayContent content, float maxWidth)
        {
            const float End = 18, PieceGap = 8, GroupGap = 25, Height = 38;
            const int Size = 90;

            BarPiece Piece(string value, string widest, string color, int size, OverlayAlign align) => new BarPiece
            {
                Text = value,
                Color = color,
                Size = size,
                Align = align,
                Width = Math.Max(canvas.Measure(widest, size), value.IndexOf('<') < 0 ? canvas.Measure(value, size) : 0) + 2
            };

            var groups = new List<List<BarPiece>>();
            if (content.Fps != null)
            {
                var group = new List<BarPiece>
                {
                    Piece(content.Fps, content.FpsWidest, OverlayColors.Value, 135, OverlayAlign.Right),
                    Piece(content.FpsUnit, content.FpsUnit, OverlayColors.Muted, 75, OverlayAlign.Left)
                };
                if (content.BaseFps != null)
                {
                    group.Add(Piece(content.BaseFps + " FPS", "00 FPS", OverlayColors.Memory, Size, OverlayAlign.Left));
                }
                if (content.Upscaler != null)
                {
                    group.Add(Piece(content.Upscaler, content.Upscaler, OverlayColors.ChipText, 75, OverlayAlign.Left));
                }
                if (content.LowFps != null)
                {
                    group.Add(Piece("1% low", "1% low", OverlayColors.Muted, 75, OverlayAlign.Left));
                    group.Add(Piece(content.LowFps, content.FpsWidest, OverlayColors.Value, Size, OverlayAlign.Left));
                }
                if (content.Resolution != null)
                {
                    group.Add(Piece(content.Resolution, content.Resolution, OverlayColors.Muted, 75, OverlayAlign.Left));
                }
                if (content.RefreshRate != null)
                {
                    group.Add(Piece(content.RefreshRate, content.RefreshRate, OverlayColors.Muted, 75, OverlayAlign.Left));
                }
                groups.Add(group);
            }
            if (content.ShowGraph) groups.Add(new List<BarPiece> { new BarPiece { IsGraph = true, Width = 110 } });
            foreach (var reading in content.Readings)
            {
                var group = new List<BarPiece>();
                if (!reading.HideLabelInBar) group.Add(Piece(reading.Label, reading.Label, reading.Color, Size, OverlayAlign.Left));
                foreach (var cell in reading.AllCells()) group.Add(Piece(cell.Text, cell.Widest, cell.Color, Size, OverlayAlign.Right));
                groups.Add(group);
            }

            float GroupWidth(List<BarPiece> group) => group.Sum(p => p.Width) + (group.Count - 1) * PieceGap;

            // As many groups in a strip as the screen has room for, the rest in the next strip.
            float y = 0;
            for (int next = 0; next < groups.Count;)
            {
                var strip = new List<List<BarPiece>>();
                float width = 2 * End;
                while (next < groups.Count)
                {
                    float added = GroupWidth(groups[next]) + (strip.Count > 0 ? GroupGap : 0);
                    if (strip.Count > 0 && width + added > maxWidth) break;
                    width += added;
                    strip.Add(groups[next++]);
                }

                canvas.Box(0, y, width, Height, 18, OverlayColors.Background);
                float x = End;
                for (int i = 0; i < strip.Count; i++)
                {
                    if (i > 0)
                    {
                        canvas.Box(x + GroupGap / 2, y + 11, 1, Height - 22, 0, OverlayColors.Divider);
                        x += GroupGap;
                    }
                    foreach (var piece in strip[i])
                    {
                        if (piece.IsGraph) canvas.FrameTimeGraph(x, y + 8, piece.Width, Height - 16, content.GraphMaxMs, "E6FFFFFF", null);
                        else canvas.Text(x, y, piece.Width, Height, piece.Align, piece.Size, piece.Color, piece.Text);
                        x += piece.Width + PieceGap;
                    }
                    x -= PieceGap;
                }
                y += Height + 6;
            }

            if (content.CustomTags != null)
            {
                canvas.Run(End, y, maxWidth - End, 26, OverlayAlign.Left, Size, canvas.Colored(content.CustomTags, OverlayColors.Value));
            }
        }

        // ---- Text: columns without a background ----

        private static void DrawText(OverlayCanvas canvas, OverlayContent content)
        {
            const string Soft = "D5DCE5"; // Muted is too dark without a background
            const int Size = 85;
            const float Step = 27, NameStart = 11;
            float y = 0;

            if (content.Fps != null)
            {
                float x = canvas.Measure(content.FpsWidest, 260) + 8;
                canvas.Text(0, y, x, 60, OverlayAlign.Left, 260, OverlayColors.Value, content.Fps);
                string unit = canvas.Colored(content.FpsUnit, Soft);
                float unitWidth = canvas.Measure(content.FpsUnit, 80);
                if (content.Upscaler != null)
                {
                    unit += "  " + canvas.Colored(content.Upscaler, OverlayColors.ChipText);
                    unitWidth += canvas.Measure("  " + content.Upscaler, 80) + 10;
                }
                canvas.Run(x, y + 6, 280, 24, OverlayAlign.Left, 80, unit);
                canvas.Text(x, y + 28, 90, 24, OverlayAlign.Left, Size, content.BaseFps != null ? OverlayColors.Memory : Soft,
                    content.BaseFps != null ? content.BaseFps + " FPS" : content.FrameTime);
                if (content.LowFps != null)
                {
                    x += Math.Max(unitWidth, canvas.Measure(content.BaseFps != null ? "000 FPS" : "00.0 ms", Size)) + 22;
                    canvas.Text(x, y + 6, 90, 24, OverlayAlign.Left, 80, Soft, "1% low");
                    canvas.Text(x, y + 28, 90, 24, OverlayAlign.Left, Size, OverlayColors.Value, content.LowFps);
                    unitWidth = canvas.Measure("1% low", 80);
                }
                string display = string.Join("  ", new[] { content.Resolution, content.RefreshRate }.Where(part => part != null));
                if (display.Length > 0)
                {
                    x += Math.Max(unitWidth, content.LowFps != null ? 0 : canvas.Measure(content.BaseFps != null ? "000 FPS" : "00.0 ms", Size)) + 22;
                    canvas.Text(x, y + 6, 90, 24, OverlayAlign.Left, 80, Soft, "Display");
                    canvas.Text(x, y + 28, 160, 24, OverlayAlign.Left, Size, OverlayColors.Value, display);
                }
                y += 66;
            }

            void Graph()
            {
                canvas.FrameTimeGraph(0, y, 250, 34, content.GraphMaxMs, OverlayColors.Value, null);
                y += 42;
            }

            if (content.ShowGraph && !content.GraphAtBottom) Graph();

            string Color(OverlayCell cell) => cell.Color == OverlayColors.Muted ? Soft : cell.Color;

            // Names and numbers get columns as wide as the widest of them.
            float nameEnd = NameStart + 24 + content.Readings.Select(r => canvas.Measure(r.Label, Size)).DefaultIfEmpty(0).Max();
            float mainEnd = nameEnd + 40;

            // The first detail (power) is right-aligned too.
            var columns = content.Readings.Where(r => r.Main != null && r.Details.Count > 1).ToList();
            float powerEnd = mainEnd + 14 + (columns.Count > 0 ? columns.Max(r => Math.Max(canvas.Measure(r.Details[0].Widest, Size), canvas.Measure(r.Details[0].Text, Size))) : 0);

            foreach (var reading in content.Readings)
            {
                canvas.Box(0, y + 4, 3, 16, 1, reading.Color);
                canvas.Text(NameStart, y, nameEnd - NameStart, 24, OverlayAlign.Left, Size, reading.Color == OverlayColors.Muted ? Soft : reading.Color, reading.Label);

                float x = nameEnd;
                IEnumerable<OverlayCell> rest = reading.AllCells();
                if (reading.Main != null && (reading.IsMeter || reading.Details.Count > 0))
                {
                    canvas.Text(nameEnd - 10, y, mainEnd - nameEnd + 10, 24, OverlayAlign.Right, 95, Color(reading.Main), reading.Main.Text);
                    rest = rest.Skip(1);
                    x = mainEnd + 14;
                    if (reading.Details.Count > 1)
                    {
                        canvas.Text(mainEnd, y, powerEnd - mainEnd, 24, OverlayAlign.Right, Size, Color(reading.Details[0]), reading.Details[0].Text);
                        rest = rest.Skip(1);
                        x = powerEnd + 10;
                    }
                }

                string run = string.Join("  ", rest.Select(cell => canvas.Colored(cell.Text, Color(cell))));
                canvas.Run(x, y, 300, 24, OverlayAlign.Left, Size, run);
                y += Step;
            }

            if (content.ShowGraph && content.GraphAtBottom)
            {
                y += 6;
                Graph();
            }
            if (content.CustomTags != null)
            {
                canvas.Run(0, y, 400, 24, OverlayAlign.Left, Size, canvas.Colored(content.CustomTags, Soft));
            }
        }
    }
}
