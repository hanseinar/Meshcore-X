using MC1.Core.Coverage;
using Xunit;

namespace MC1.Core.Tests;

public class CoverageSmoothingTests
{
    private static readonly byte[] Pixel = [100, 50, 25, 128];

    private static CoverageRaster Raster(int w, int h, Func<int, int, bool> on, int zoom = 12)
    {
        var bgra = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (on(x, y)) Pixel.CopyTo(bgra, (y * w + x) * 4);
        var ox = TerrainTiles.LonToPixelX(6.0, zoom);
        var oy = TerrainTiles.LatToPixelY(59.3, zoom);
        return new CoverageRaster(w, h, bgra, 59.3, 6.0, TerrainTiles.PixelYToLat(oy + h, zoom), TerrainTiles.PixelXToLon(ox + w, zoom), 0.5, 123, zoom);
    }

    private static byte AlphaAt(CoverageRaster r, int x, int y) => r.Bgra[(y * r.Width + x) * 4 + 3];

    [Fact]
    public void Empty_raster_is_returned_unchanged()
    {
        var r = Raster(10, 10, (_, _) => false);
        Assert.Same(r, CoverageSmoothing.Smooth(r));
    }

    [Fact]
    public void Crops_to_the_coloured_area_and_keeps_its_position()
    {
        var r = Raster(100, 80, (x, y) => x is >= 40 and < 50 && y is >= 30 and < 40);
        var s = CoverageSmoothing.Smooth(r, maxSide: 48);
        // 10 px block plus 1 px margin each side = 12, factor 4.
        Assert.Equal(48, s.Width);
        Assert.Equal(48, s.Height);
        var ox = TerrainTiles.LonToPixelX(r.West, r.Zoom);
        var oy = TerrainTiles.LatToPixelY(r.North, r.Zoom);
        Assert.Equal(39, TerrainTiles.LonToPixelX(s.West, r.Zoom) - ox, 6);
        Assert.Equal(51, TerrainTiles.LonToPixelX(s.East, r.Zoom) - ox, 6);
        Assert.Equal(29, TerrainTiles.LatToPixelY(s.North, r.Zoom) - oy, 6);
        Assert.Equal(41, TerrainTiles.LatToPixelY(s.South, r.Zoom) - oy, 6);
        Assert.Equal(r.VisibleFraction, s.VisibleFraction);
        Assert.Equal(r.SiteElevationMeters, s.SiteElevationMeters);
        Assert.Equal(r.Zoom, s.Zoom);
    }

    [Fact]
    public void Inside_is_full_colour_and_outside_is_clear()
    {
        var r = Raster(40, 40, (x, y) => x is >= 10 and < 30 && y is >= 10 and < 30);
        var s = CoverageSmoothing.Smooth(r, maxSide: 88);
        Assert.Equal(4, s.Width / 22);
        var c = s.Width / 2;
        Assert.Equal(Pixel, s.Bgra[((c * s.Width) + c) * 4..((c * s.Width) + c) * 4 + 4]);
        Assert.Equal(0, AlphaAt(s, 0, 0));
        Assert.Equal(0, AlphaAt(s, s.Width - 1, s.Height - 1));
    }

    [Fact]
    public void Staircase_corners_get_intermediate_alpha()
    {
        // Diagonal staircase: visible where x > y.
        var r = Raster(20, 20, (x, y) => x > y);
        var s = CoverageSmoothing.Smooth(r, maxSide: 84);
        var partial = 0;
        for (var i = 0; i < s.Bgra.Length; i += 4)
            if (s.Bgra[i + 3] is > 0 and < 128) partial++;
        Assert.True(partial > 0, "the edge should be anti-aliased");
    }

    [Fact]
    public void A_single_visible_sample_is_not_removed()
    {
        var r = Raster(9, 9, (x, y) => x == 4 && y == 4);
        foreach (var max in new[] { 3, 6, 12 })
        {
            var s = CoverageSmoothing.Smooth(r, maxSide: max);
            var best = 0;
            for (var i = 3; i < s.Bgra.Length; i += 4) best = Math.Max(best, s.Bgra[i]);
            Assert.True(best >= 64, $"factor for side {max}: max alpha {best}");
        }
    }

    [Theory]
    [InlineData(1020, 1020, 2)]
    [InlineData(1273, 1273, 2)]
    [InlineData(400, 300, 4)]
    [InlineData(3000, 10, 1)]
    public void Factor_keeps_the_image_bounded(int w, int h, int factor)
    {
        Assert.Equal(factor, CoverageSmoothing.FactorFor(w, h));
        Assert.True(Math.Max(w, h) * factor <= CoverageSmoothing.DefaultMaxSide || factor == 1);
    }

    [Fact]
    public void Coverage_ramp_is_monotonic_and_centred()
    {
        Assert.Equal(0f, CoverageSmoothing.Coverage(0.35f));
        Assert.Equal(1f, CoverageSmoothing.Coverage(0.65f));
        Assert.Equal(0.5f, CoverageSmoothing.Coverage(0.5f), 3);
        var prev = 0f;
        for (var v = 0f; v <= 1f; v += 0.01f)
        {
            var k = CoverageSmoothing.Coverage(v);
            Assert.True(k >= prev);
            prev = k;
        }
    }
}
