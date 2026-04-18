namespace DesktopChaos;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

/// <summary>
/// Renders each letter of a word separately, samples filled pixels,
/// and distributes icons equally across all letters.
/// Result: a clear word shape on screen with equal icon count per letter.
/// </summary>
public sealed class TextFormation
{
    public float ViewportWidth { get; set; } = 1920f;
    public float ViewportHeight { get; set; } = 1080f;

    private readonly Dictionary<string, List<(float X, float Y)>> _cache = [];

    public List<(float X, float Y)> GetPositions(string text, int count)
    {
        string key = $"{text}|{count}|{ViewportWidth:F0}x{ViewportHeight:F0}";
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        var positions = BuildPositions(text, count);
        _cache[key] = positions;
        return positions;
    }

    private List<(float X, float Y)> BuildPositions(string text, int count)
    {
        if (string.IsNullOrWhiteSpace(text) || count <= 0)
            return [];

        // 1. Measure all letters together to find the font size that fills viewport
        float fontSize = FindFontSize(text, (int)ViewportWidth, (int)ViewportHeight);
        using var font = new Font("Segoe UI Bold", fontSize, FontStyle.Bold);

        // 2. Measure each letter's width
        int vpW = (int)ViewportWidth;
        int vpH = (int)ViewportHeight;
        using var measureBmp = new Bitmap(1, 1);
        using var measureG = Graphics.FromImage(measureBmp);

        var letters = new List<char>(text.Length);
        var letterWidths = new List<float>(text.Length);
        float totalWidth = 0;
        foreach (var ch in text)
        {
            letters.Add(ch);
            var sz = measureG.MeasureString(ch.ToString(), font);
            letterWidths.Add(sz.Width);
            totalWidth += sz.Width;
        }

        // 3. Center the word: compute X offset for each letter
        float wordX = (vpW - totalWidth) / 2f;
        float wordY = vpH * 0.1f; // top 10% margin, text fills vertically

        // 4. Icons per letter (equal distribution, remainder goes to last letters)
        int iconsPerLetter = count / letters.Count;
        int remainder = count % letters.Count;

        var positions = new List<(float X, float Y)>(count);
        float cursorX = wordX;

        for (int li = 0; li < letters.Count; li++)
        {
            int nForThisLetter = iconsPerLetter + (li < remainder ? 1 : 0);
            if (nForThisLetter <= 0) { cursorX += letterWidths[li]; continue; }

            // Render this single letter to its own bitmap
            int lW = (int)letterWidths[li] + 4;
            int lH = (int)(fontSize * 1.3f); // enough height for the glyph

            using var lbmp = new Bitmap(lW, lH);
            using var lg = Graphics.FromImage(lbmp);
            lg.SmoothingMode = SmoothingMode.AntiAlias;
            lg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            lg.Clear(Color.Black);
            lg.DrawString(letters[li].ToString(), font, Brushes.White, 0, 0);

            // Collect filled pixel positions within this letter bitmap
            var filled = new List<(float X, float Y)>();
            for (int y = 0; y < lH; y++)
            for (int x = 0; x < lW; x++)
            {
                if (lbmp.GetPixel(x, y).R > 80)
                    filled.Add((x, y));
            }

            if (filled.Count == 0)
            {
                // Fallback: stack at letter center
                float cx = cursorX + letterWidths[li] / 2f;
                float cy = vpH / 2f;
                for (int i = 0; i < nForThisLetter; i++)
                    positions.Add((cx, cy));
                cursorX += letterWidths[li];
                continue;
            }

            // Sample nForThisLetter evenly-spaced positions from filled pixels
            // Sort reading order for even distribution
            filled.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));

            float letterTopOnScreen = wordY;
            for (int i = 0; i < nForThisLetter; i++)
            {
                float t = (nForThisLetter == 1) ? 0.5f : (float)i / (nForThisLetter - 1);
                int idx = (int)(t * (filled.Count - 1));
                // Convert letter-local pixel to screen position
                float sx = cursorX + filled[idx].X;
                float sy = letterTopOnScreen + filled[idx].Y;
                positions.Add((sx, sy));
            }

            cursorX += letterWidths[li];
        }

        return positions;
    }

    /// <summary>
    /// Binary search for the largest font size where the text fits
    /// within 90% of viewport width and 80% of viewport height.
    /// </summary>
    private float FindFontSize(string text, int vpW, int vpH)
    {
        float targetW = vpW * 0.90f;
        float targetH = vpH * 0.80f;
        float lo = 10f, hi = 2000f;

        for (int i = 0; i < 24; i++)
        {
            float mid = (lo + hi) / 2f;
            using var f = new Font("Segoe UI Bold", mid, FontStyle.Bold);
            using var mb = new Bitmap(1, 1);
            using var mg = Graphics.FromImage(mb);
            var s = mg.MeasureString(text, f);
            if (s.Width <= targetW && s.Height <= targetH)
                lo = mid;
            else
                hi = mid;
        }
        return lo;
    }

    public void ClearCache() => _cache.Clear();
}
