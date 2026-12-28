using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;

namespace XboxGamingBarHelper.RTSS.Styles
{
    /// <summary>Where text sits in its box. The numbers are those of the RTSS extent tag.</summary>
    internal enum OverlayAlign
    {
        Left = 3,
        Center = 4,
        Right = 5
    }

    /// <summary>
    /// Draws boxes, text and frame time graphs as RTSS layers. All sizes are design units;
    /// the scale turns them into pixels. Needs RTSS 7.3.7 for its own font and rounded corners.
    /// </summary>
    internal sealed class OverlayCanvas
    {
        private static readonly Bitmap MeasureBitmap = new Bitmap(1, 1);
        private static readonly Dictionary<string, float> MeasuredWidths = new Dictionary<string, float>();

        private readonly StringBuilder text = new StringBuilder();
        private readonly List<OverlayGraph> graphs = new List<OverlayGraph>();
        private readonly string font;
        private readonly float fontHeight;
        private readonly float scale;
        private readonly int left;
        private readonly int top;
        private readonly float brightness;
        private int layer;

        /// <param name="fontHeight">Letter height of size 100, in design units.</param>
        /// <param name="left">Left edge in pixels.</param>
        /// <param name="top">Top edge in pixels.</param>
        /// <param name="opacity">10 to 100, darkens everything but the background to protect OLED screens.</param>
        public OverlayCanvas(string font, float fontHeight, float scale, int left, int top, int opacity)
        {
            this.font = font;
            this.fontHeight = fontHeight;
            this.scale = scale;
            this.left = left;
            this.top = top;
            brightness = opacity / 100f;
            text.Append($"<FNT={font},{-Math.Max(6, Pixels(fontHeight))},600,1>");
        }

        public string Markup => text.ToString();

        public void Box(float x, float y, float width, float height, float radius, string color)
        {
            int w = Pixels(x + width) - Pixels(x);
            int h = Math.Max(1, Pixels(y + height) - Pixels(y));
            if (w <= 0) return; // RTSS takes 0 for "as wide as the text"

            // From half the height on, RTSS draws square corners.
            int r = Math.Min(Pixels(radius), (Math.Min(w, h) - 1) / 2);
            string corners = r > 0 ? ",R" + r : "";
            StartLayer(x, y);
            text.Append($"<C={Shade(color)}><B={w},{h}{corners}><C>");
        }

        /// <param name="size">Percent of the font height.</param>
        public void Text(float x, float y, float width, float height, OverlayAlign align, int size, string color, string value)
        {
            Run(x, y, width, height, align, size, Colored(value, color));
        }

        /// <summary>Text that already holds color or size tags, see Colored.</summary>
        public void Run(float x, float y, float width, float height, OverlayAlign align, int size, string markup)
        {
            if (string.IsNullOrEmpty(markup)) return;
            StartLayer(x, y);
            text.Append($"<E={Math.Max(1, Pixels(width))},{Math.Max(1, Pixels(height))},{(int)align}><S={size}>{markup}<S>");
        }

        public string Colored(string value, string color) => $"<C={Shade(color)}>{value}<C>";

        /// <summary>Frame time graph of the game, filled by RTSS itself.</summary>
        public void FrameTimeGraph(float x, float y, float width, float height, float maxMs, string lineColor, string fillColor)
        {
            if (fillColor != null)
            {
                AddGraph(x, y, width, height, maxMs, fillColor, isFilled: true);
            }
            AddGraph(x, y, width, height, maxMs, lineColor, isFilled: false);
        }

        /// <summary>Width of a text in design units. Digits all count as 0, so numbers don't wobble.</summary>
        public float Measure(string value, int size)
        {
            string key = font + size + "|" + fontHeight.ToString(CultureInfo.InvariantCulture) + "|" + value;
            if (MeasuredWidths.TryGetValue(key, out float width)) return width;

            var plain = new StringBuilder();
            foreach (char c in value) plain.Append(char.IsDigit(c) ? '0' : c);

            // Measured big, then scaled down, so that rounding to pixels doesn't matter.
            const float Big = 100;
            using (var graphics = Graphics.FromImage(MeasureBitmap))
            using (var face = new Font(font, Big, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap })
            {
                width = graphics.MeasureString(plain.ToString(), face, PointF.Empty, format).Width / Big * fontHeight * size / 100;
            }

            if (MeasuredWidths.Count > 500) MeasuredWidths.Clear();
            MeasuredWidths[key] = width;
            return width;
        }

        /// <returns>Another overlay that asks for a different font, null if there is none.</returns>
        public string Show(string owner) => OverlaySlot.Show(owner, Markup, graphs.ToArray());

        private void AddGraph(float x, float y, float width, float height, float maxMs, string color, bool isFilled)
        {
            StartLayer(x, y);
            text.Append($"<C={Shade(color)}><OBJ={OverlaySlot.GraphOffset(graphs.Count):X8}><C>");
            graphs.Add(new OverlayGraph { Width = Pixels(width), Height = Pixels(height), MaxMs = maxMs, IsFilled = isFilled });
        }

        private void StartLayer(float x, float y)
        {
            text.Append($"<P={left + Pixels(x)},{top + Pixels(y)}><L{layer++}>");
        }

        private int Pixels(float units) => (int)Math.Round(units * scale);

        /// <summary>Darkens a color. An alpha value in front stays.</summary>
        private string Shade(string color)
        {
            if (brightness >= 1 || color == OverlayColors.Background) return color;
            int start = color.Length - 6;
            var result = new StringBuilder(color.Substring(0, start));
            for (int i = start; i < color.Length; i += 2)
            {
                result.Append(((int)(Convert.ToByte(color.Substring(i, 2), 16) * brightness)).ToString("X2"));
            }
            return result.ToString();
        }
    }
}
