namespace MC1.Core.Coverage;

/// <summary>Elevations in metres on a grid of Web Mercator pixels, row by row.</summary>
public sealed class ElevationGrid
{
    public ElevationGrid(int width, int height, float[] data)
    {
        if (data.Length != width * height) throw new ArgumentException("Grid size does not match the data");
        Width = width;
        Height = height;
        Data = data;
    }

    public int Width { get; }
    public int Height { get; }
    public float[] Data { get; }

    public float At(int x, int y) => Data[y * Width + x];

    /// <summary>Builds the window's grid from its tiles' RGBA pixels, given in <see cref="TileWindow.Tiles"/> order.</summary>
    public static ElevationGrid FromTiles(TileWindow window, IReadOnlyList<byte[]> tilePixels)
    {
        const int size = TerrainTiles.TileSize;
        var tiles = window.Tiles;
        if (tilePixels.Count != tiles.Count) throw new ArgumentException($"Expected {tiles.Count} tiles");
        var data = new float[window.Width * window.Height];
        for (var t = 0; t < tiles.Count; t++)
        {
            if (tilePixels[t].Length != size * size * 4)
                throw new ArgumentException($"Tile {tiles[t]} is not 256×256 RGBA");
            var elevations = TerrainTiles.DecodeTerrarium(tilePixels[t]);
            var tileLeft = tiles[t].X * size - window.OriginX;
            var tileTop = tiles[t].Y * size - window.OriginY;
            var x0 = Math.Max(0, tileLeft);
            var y0 = Math.Max(0, tileTop);
            var x1 = Math.Min(window.Width, tileLeft + size);
            var y1 = Math.Min(window.Height, tileTop + size);
            for (var y = y0; y < y1; y++)
            {
                var src = (y - tileTop) * size;
                var dst = y * window.Width;
                for (var x = x0; x < x1; x++) data[dst + x] = elevations[src + x - tileLeft];
            }
        }
        return new ElevationGrid(window.Width, window.Height, data);
    }
}

/// <summary>Everything a viewshed needs.</summary>
/// <param name="ObserverX">Observer position in grid pixels.</param>
/// <param name="MetersPerPixel">Ground distance of one pixel near the observer.</param>
/// <param name="KFactor">Effective earth radius factor for refraction (4/3 is standard).</param>
public sealed record ViewshedInput(
    ElevationGrid Grid, double ObserverX, double ObserverY, double RadiusPixels, double MetersPerPixel,
    double TransmitterHeightMeters, double ReceiverHeightMeters, double KFactor);

public static class Viewshed
{
    public const double DefaultKFactor = 4.0 / 3.0;
    private const double EarthRadius = 6371000.0;

    /// <summary>
    /// Line-of-sight viewshed. Casts a ray from the observer to every pixel on the square around the radius and walks
    /// it one pixel at a time. A pixel is visible when the line from the observer antenna to an antenna
    /// <see cref="ViewshedInput.ReceiverHeightMeters"/> above it clears all terrain nearer the observer on the ray.
    /// Earth curvature uses the effective radius <c>KFactor * 6371 km</c>.
    /// </summary>
    /// <returns>One byte per grid pixel: 1 visible, 0 hidden or outside the radius.</returns>
    public static byte[] Compute(ViewshedInput input)
    {
        var grid = input.Grid;
        var mask = new byte[grid.Width * grid.Height];
        var ox = input.ObserverX;
        var oy = input.ObserverY;
        var oxi = (int)Math.Round(ox);
        var oyi = (int)Math.Round(oy);
        if (oxi < 0 || oyi < 0 || oxi >= grid.Width || oyi >= grid.Height) return mask;

        var observerHeight = grid.At(oxi, oyi) + input.TransmitterHeightMeters;
        var effectiveRadius = input.KFactor * EarthRadius;
        var radius = input.RadiusPixels;
        var reach = (int)Math.Ceiling(radius);
        mask[oyi * grid.Width + oxi] = 1;

        void CastRay(int targetX, int targetY)
        {
            var dx = targetX - oxi;
            var dy = targetY - oyi;
            var steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            if (steps == 0) return;
            var maxSlope = double.NegativeInfinity;
            for (var i = 1; i <= steps; i++)
            {
                var x = oxi + (double)dx * i / steps;
                var y = oyi + (double)dy * i / steps;
                var distancePx = Math.Sqrt((x - ox) * (x - ox) + (y - oy) * (y - oy));
                if (distancePx > radius) break;
                var cx = (int)Math.Round(x);
                var cy = (int)Math.Round(y);
                if (cx < 0 || cy < 0 || cx >= grid.Width || cy >= grid.Height) break;
                if (distancePx < 0.5) continue;

                var distance = distancePx * input.MetersPerPixel;
                var drop = distance * distance / (2.0 * effectiveRadius);
                var ground = grid.At(cx, cy) - drop;
                var targetSlope = (ground + input.ReceiverHeightMeters - observerHeight) / distance;
                if (targetSlope >= maxSlope) mask[cy * grid.Width + cx] = 1;
                var terrainSlope = (ground - observerHeight) / distance;
                if (terrainSlope > maxSlope) maxSlope = terrainSlope;
            }
        }

        for (var i = -reach; i <= reach; i++)
        {
            CastRay(oxi + i, oyi - reach);
            CastRay(oxi + i, oyi + reach);
            CastRay(oxi - reach, oyi + i);
            CastRay(oxi + reach, oyi + i);
        }
        return mask;
    }
}

/// <summary>What to calculate for one coverage layer.</summary>
/// <param name="ColorArgb">Overlay colour as 0xAARRGGBB, alpha included.</param>
public sealed record CoverageRequest(
    double Latitude, double Longitude, double RadiusMeters,
    double TransmitterHeightMeters, double ReceiverHeightMeters, uint ColorArgb,
    double KFactor = Viewshed.DefaultKFactor);

/// <summary>A calculated layer: a BGRA overlay (premultiplied, for direct use as a bitmap) and its bounds.</summary>
/// <param name="Bgra">Premultiplied BGRA pixels: the layer colour where in sight, transparent elsewhere.</param>
/// <param name="VisibleFraction">Visible share of the area inside the radius, 0 to 1.</param>
public sealed record CoverageRaster(
    int Width, int Height, byte[] Bgra, double North, double West, double South, double East,
    double VisibleFraction, double SiteElevationMeters, int Zoom);

public static class CoverageCalculator
{
    /// <summary>Runs the viewshed for a request over the window's tiles (RGBA, in <see cref="TileWindow.Tiles"/> order).</summary>
    public static CoverageRaster Run(CoverageRequest request, TileWindow window, IReadOnlyList<byte[]> tilePixels)
    {
        var zoom = window.Zoom;
        var grid = ElevationGrid.FromTiles(window, tilePixels);
        var metersPerPixel = TerrainTiles.MetersPerPixel(request.Latitude, zoom);
        var input = new ViewshedInput(
            grid,
            TerrainTiles.LonToPixelX(request.Longitude, zoom) - window.OriginX,
            TerrainTiles.LatToPixelY(request.Latitude, zoom) - window.OriginY,
            request.RadiusMeters / metersPerPixel,
            metersPerPixel,
            request.TransmitterHeightMeters,
            request.ReceiverHeightMeters,
            request.KFactor);
        var mask = Viewshed.Compute(input);

        var a = (byte)(request.ColorArgb >> 24);
        // Premultiplied colour channels.
        var r = (byte)(((request.ColorArgb >> 16) & 0xFF) * a / 255);
        var g = (byte)(((request.ColorArgb >> 8) & 0xFF) * a / 255);
        var b = (byte)((request.ColorArgb & 0xFF) * a / 255);
        var bgra = new byte[mask.Length * 4];
        var visible = 0;
        var inside = 0;
        var radiusSquared = input.RadiusPixels * input.RadiusPixels;
        for (var y = 0; y < grid.Height; y++)
        {
            var ddy = y - input.ObserverY;
            for (var x = 0; x < grid.Width; x++)
            {
                var ddx = x - input.ObserverX;
                if (ddx * ddx + ddy * ddy > radiusSquared) continue;
                inside++;
                var i = y * grid.Width + x;
                if (mask[i] == 0) continue;
                visible++;
                var o = i * 4;
                bgra[o] = b;
                bgra[o + 1] = g;
                bgra[o + 2] = r;
                bgra[o + 3] = a;
            }
        }

        var siteX = Math.Clamp((int)Math.Round(input.ObserverX), 0, grid.Width - 1);
        var siteY = Math.Clamp((int)Math.Round(input.ObserverY), 0, grid.Height - 1);
        var (north, west, south, east) = window.Bounds;
        return new CoverageRaster(grid.Width, grid.Height, bgra, north, west, south, east,
            inside == 0 ? 0 : (double)visible / inside, grid.At(siteX, siteY), zoom);
    }
}
