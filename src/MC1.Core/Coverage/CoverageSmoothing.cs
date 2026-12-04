namespace MC1.Core.Coverage;

/// <summary>
/// Turns the blocky one-pixel-per-terrain-sample coverage raster into a smoother overlay:
/// crops to the coloured area, upsamples the visibility mask bilinearly and draws the edge
/// along the half-way contour with a short alpha ramp. Visible samples are never removed:
/// each one stays coloured around its own centre.
/// </summary>
public static class CoverageSmoothing
{
    /// <summary>Largest side of the smoothed image in pixels, to keep memory per layer bounded.</summary>
    public const int DefaultMaxSide = 2600;

    /// <summary>Upsampling factor for a cropped raster of the given size.</summary>
    public static int FactorFor(int width, int height, int maxSide = DefaultMaxSide)
    {
        var side = Math.Max(width, height);
        if (side <= 0) return 1;
        return Math.Clamp(maxSide / side, 1, 4);
    }

    public static CoverageRaster Smooth(CoverageRaster raster, int maxSide = DefaultMaxSide)
    {
        int w = raster.Width, h = raster.Height;
        var src = raster.Bgra;

        // Bounding box of coloured pixels, with one pixel of margin for the edge ramp.
        int minX = w, minY = h, maxX = -1, maxY = -1;
        byte cb = 0, cg = 0, cr = 0, ca = 0;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var o = (y * w + x) * 4;
                if (src[o + 3] == 0) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
                if (ca == 0) { cb = src[o]; cg = src[o + 1]; cr = src[o + 2]; ca = src[o + 3]; }
            }
        }
        if (maxX < 0) return raster;
        minX = Math.Max(0, minX - 1);
        minY = Math.Max(0, minY - 1);
        maxX = Math.Min(w - 1, maxX + 1);
        maxY = Math.Min(h - 1, maxY + 1);
        var cw = maxX - minX + 1;
        var ch = maxY - minY + 1;

        var mask = new float[cw * ch];
        for (var y = 0; y < ch; y++)
            for (var x = 0; x < cw; x++)
                mask[y * cw + x] = src[((y + minY) * w + x + minX) * 4 + 3] == 0 ? 0f : 1f;

        var f = FactorFor(cw, ch, maxSide);
        var ow = cw * f;
        var oh = ch * f;
        var dst = new byte[ow * oh * 4];
        for (var oy = 0; oy < oh; oy++)
        {
            // Sample position in mask pixel units, centres at .5.
            var sy = (oy + 0.5) / f - 0.5;
            var y0 = (int)Math.Floor(sy);
            var fy = (float)(sy - y0);
            var ya = Math.Clamp(y0, 0, ch - 1);
            var yb = Math.Clamp(y0 + 1, 0, ch - 1);
            for (var ox = 0; ox < ow; ox++)
            {
                var sx = (ox + 0.5) / f - 0.5;
                var x0 = (int)Math.Floor(sx);
                var fx = (float)(sx - x0);
                var xa = Math.Clamp(x0, 0, cw - 1);
                var xb = Math.Clamp(x0 + 1, 0, cw - 1);
                var top = mask[ya * cw + xa] * (1 - fx) + mask[ya * cw + xb] * fx;
                var bottom = mask[yb * cw + xa] * (1 - fx) + mask[yb * cw + xb] * fx;
                var v = top * (1 - fy) + bottom * fy;
                var k = Coverage(v);
                if (k <= 0) continue;
                var o = (oy * ow + ox) * 4;
                dst[o] = (byte)(cb * k + 0.5f);
                dst[o + 1] = (byte)(cg * k + 0.5f);
                dst[o + 2] = (byte)(cr * k + 0.5f);
                dst[o + 3] = (byte)(ca * k + 0.5f);
            }
        }

        var originX = TerrainTiles.LonToPixelX(raster.West, raster.Zoom);
        var originY = TerrainTiles.LatToPixelY(raster.North, raster.Zoom);
        return raster with
        {
            Width = ow,
            Height = oh,
            Bgra = dst,
            North = TerrainTiles.PixelYToLat(originY + minY, raster.Zoom),
            West = TerrainTiles.PixelXToLon(originX + minX, raster.Zoom),
            South = TerrainTiles.PixelYToLat(originY + maxY + 1, raster.Zoom),
            East = TerrainTiles.PixelXToLon(originX + maxX + 1, raster.Zoom),
        };
    }

    /// <summary>Alpha weight for an interpolated mask value: a smooth step centred on 0.5.</summary>
    internal static float Coverage(float v)
    {
        const float lo = 0.35f, hi = 0.65f;
        if (v <= lo) return 0f;
        if (v >= hi) return 1f;
        var t = (v - lo) / (hi - lo);
        return t * t * (3 - 2 * t);
    }
}
