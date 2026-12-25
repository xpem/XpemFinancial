using XpemFinancial.VMs;

namespace XpemFinancial.Utils
{
    /// <summary>
    /// Desenha o saldo da reserva mês a mês (hoje → +12 meses), com a área sob a curva preenchida e,
    /// quando a reserva zera dentro da janela, uma marca vertical no mês em que isso acontece.
    ///
    /// Segue o mesmo visual de <see cref="AveragesChartDrawable"/> (cores, grade, eixos).
    /// </summary>
    public class RunwayChartDrawable : IDrawable
    {
        // ── data ──────────────────────────────────────────────────────────────
        public List<ChartPoint> BalancePoints { get; set; } = [];
        public string[]? XAxisLabels { get; set; }
        public decimal MaxValue { get; set; } = 1;

        /// <summary>Ponto (1-based) em que o saldo chega a zero, ou null se não zera na janela.</summary>
        public int? ZeroPointIndex { get; set; }

        // ── colours ───────────────────────────────────────────────────────────
        private static readonly Color BalanceColor = Color.FromArgb("#6cc8ef");
        private static readonly Color ZeroColor = Color.FromArgb("#f75c5c");
        private static readonly Color GridColor = Color.FromArgb("#2b3548");
        private static readonly Color AxisLabelColor = Color.FromArgb("#9da9b9");
        private static readonly Color BackgroundColor = Color.FromArgb("#191d24");

        // ── layout constants (in device-independent pixels) ───────────────────
        private const float PadLeft = 58f;
        // Half of the last X label (36 wide, centered on its point) must fit here.
        private const float PadRight = 20f;
        private const float PadTop = 22f;
        private const float PadBottom = 32f;
        private const float LabelFontSize = 10f;
        private const int YGridLines = 5;

        /// <summary>Com 13 pontos os rótulos não cabem todos: mostra de 3 em 3 meses.</summary>
        private const int LabelEvery = 3;

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            float w = dirtyRect.Width;
            float h = dirtyRect.Height;

            float plotW = w - PadLeft - PadRight;
            float plotH = h - PadTop - PadBottom;

            if (plotW <= 0 || plotH <= 0) return;

            canvas.FillColor = BackgroundColor;
            canvas.FillRectangle(dirtyRect);

            // ── Y grid lines & labels ──────────────────────────────────────────
            canvas.FontSize = LabelFontSize;
            canvas.FontColor = AxisLabelColor;
            canvas.StrokeColor = GridColor;
            canvas.StrokeSize = 1f;

            for (int i = 0; i <= YGridLines; i++)
            {
                float ratio = i / (float)YGridLines;
                float y = PadTop + plotH - ratio * plotH;

                canvas.DrawLine(PadLeft, y, PadLeft + plotW, y);
                canvas.DrawString(FormatValue((double)MaxValue * ratio), 0, y - LabelFontSize / 2f, PadLeft - 4f, LabelFontSize + 2f,
                    HorizontalAlignment.Right, VerticalAlignment.Center);
            }

            int count = BalancePoints.Count;

            // ── X axis labels ──────────────────────────────────────────────────
            if (XAxisLabels is not null)
            {
                for (int i = 0; i < XAxisLabels.Length; i += LabelEvery)
                {
                    float x = PadLeft + PointToX(i + 1, count, plotW);
                    canvas.FontColor = AxisLabelColor;
                    canvas.DrawString(XAxisLabels[i], x - 18f, PadTop + plotH + 4f, 36f, LabelFontSize + 2f,
                        HorizontalAlignment.Center, VerticalAlignment.Top);
                }
            }

            if (count > 0)
            {
                // ── Area under the curve ──────────────────────────────────────
                var area = new PathF();
                area.MoveTo(PadLeft + PointToX(1, count, plotW), PadTop + plotH);
                foreach (var pt in BalancePoints)
                    area.LineTo(PadLeft + PointToX(pt.Day, count, plotW), PadTop + ValueToY((double)pt.Value, plotH));
                area.LineTo(PadLeft + PointToX(count, count, plotW), PadTop + plotH);
                area.Close();

                canvas.FillColor = BalanceColor.WithAlpha(0.15f);
                canvas.FillPath(area);

                // ── Balance line ──────────────────────────────────────────────
                var line = new PathF();
                bool first = true;
                foreach (var pt in BalancePoints)
                {
                    float x = PadLeft + PointToX(pt.Day, count, plotW);
                    float y = PadTop + ValueToY((double)pt.Value, plotH);
                    if (first) { line.MoveTo(x, y); first = false; }
                    else line.LineTo(x, y);
                }

                canvas.StrokeColor = BalanceColor;
                canvas.StrokeSize = 2f;
                canvas.StrokeLineCap = LineCap.Round;
                canvas.StrokeLineJoin = LineJoin.Round;
                canvas.DrawPath(line);

                canvas.FillColor = BalanceColor;
                foreach (var pt in BalancePoints)
                    canvas.FillCircle(PadLeft + PointToX(pt.Day, count, plotW), PadTop + ValueToY((double)pt.Value, plotH), 3f);

                // ── Marker where the reserve runs out ─────────────────────────
                if (ZeroPointIndex is { } zeroIndex)
                {
                    float zeroX = PadLeft + PointToX(zeroIndex, count, plotW);

                    canvas.StrokeColor = ZeroColor;
                    canvas.StrokeSize = 1.5f;
                    canvas.StrokeDashPattern = [4, 4];
                    canvas.DrawLine(zeroX, PadTop, zeroX, PadTop + plotH);
                    canvas.StrokeDashPattern = null;

                    canvas.FontColor = ZeroColor;
                    canvas.DrawString("sem reserva", zeroX - 40f, 2f, 80f, LabelFontSize + 4f,
                        HorizontalAlignment.Center, VerticalAlignment.Center);
                }
            }

            // ── Axes (drawn on top of grid) ───────────────────────────────────
            canvas.StrokeColor = AxisLabelColor;
            canvas.StrokeSize = 1.5f;
            canvas.DrawLine(PadLeft, PadTop, PadLeft, PadTop + plotH);
            canvas.DrawLine(PadLeft, PadTop + plotH, PadLeft + plotW, PadTop + plotH);
        }

        // Maps an index (1..count) → X offset inside the plot area
        private static float PointToX(int index, int count, float plotW)
            => (index - 1) / (float)(count - 1 <= 0 ? 1 : count - 1) * plotW;

        // Maps a value (0..MaxValue) → Y offset inside the plot area (Y increases downward)
        private float ValueToY(double value, float plotH)
            => plotH - (float)(value / (double)MaxValue) * plotH;

        private static string FormatValue(double v)
        {
            if (v >= 1_000_000) return $"{v / 1_000_000:0.#}M";
            if (v >= 1_000) return $"{v / 1_000:0.#}k";
            return $"{v:0}";
        }
    }
}
