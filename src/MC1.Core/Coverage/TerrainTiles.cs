namespace MC1.Core.Coverage;

/// <summary>
/// Web Mercator tile math and Terrarium elevation decoding for the antenna coverage tool.
/// Terrarium tiles are 256 px PNG tiles in the XYZ scheme; each pixel stores
/// <c>R * 256 + G + B / 256 - 32768</c> metres.
/// </summary>
public static class TerrainTiles
{
    public const int TileSize = 256;
    public const double MaxLatitude = 85.05112878;
    private const double MercatorRadius = 6378137.0;

    /// <summary>Zoom used for a radius, so one layer needs about five tiles across.</summary>
    public static int ZoomForRadius(double radiusMeters) => radiusMeters switch
    {
        <= 5000 => 13,
        <= 10000 => 12,
        <= 20000 => 11,
        <= 40000 => 10,
        _ => 9,
    };

    public static double WorldSize(int zoom) => TileSize * Math.Pow(2, zoom);

    public static double LonToPixelX(double longitude, int zoom) => (longitude + 180.0) / 360.0 * WorldSize(zoom);

    public static double LatToPixelY(double latitude, int zoom)
    {
        var lat = Math.Clamp(latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180.0;
        var y = Math.Log(Math.Tan(lat) + 1.0 / Math.Cos(lat));
        return (1.0 - y / Math.PI) / 2.0 * WorldSize(zoom);
    }

    public static double PixelXToLon(double x, int zoom) => x / WorldSize(zoom) * 360.0 - 180.0;

    public static double PixelYToLat(double y, int zoom)
    {
        var n = Math.PI * (1.0 - 2.0 * y / WorldSize(zoom));
        return Math.Atan(Math.Sinh(n)) * 180.0 / Math.PI;
    }

    /// <summary>Ground distance of one pixel at a latitude and zoom.</summary>
    public static double MetersPerPixel(double latitude, int zoom) =>
        2.0 * Math.PI * MercatorRadius * Math.Cos(latitude * Math.PI / 180.0) / WorldSize(zoom);

    /// <summary>
    /// Decodes Terrarium RGBA pixels into elevations in metres. Seabed depth is raised to 0: a radio path over the
    /// sea runs over the water surface.
    /// </summary>
    public static float[] DecodeTerrarium(ReadOnlySpan<byte> rgba)
    {
        var count = rgba.Length / 4;
        var output = new float[count];
        for (var i = 0; i < count; i++)
        {
            var o = i * 4;
            var elevation = rgba[o] * 256.0 + rgba[o + 1] + rgba[o + 2] / 256.0 - 32768.0;
            output[i] = elevation < 0 ? 0 : (float)elevation;
        }
        return output;
    }
}

/// <summary>One XYZ tile.</summary>
public readonly record struct TileId(int Z, int X, int Y)
{
    public override string ToString() => $"{Z}/{X}/{Y}";
}

/// <summary>The block of tiles, and the pixel window inside it, that covers a circle around a point.</summary>
public sealed record TileWindow(
    int Zoom, int MinTileX, int MaxTileX, int MinTileY, int MaxTileY,
    int OriginX, int OriginY, int Width, int Height)
{
    /// <summary>The window around a point that holds a circle of the radius, at <see cref="TerrainTiles.ZoomForRadius"/>.</summary>
    public static TileWindow Around(double latitude, double longitude, double radiusMeters, int? zoom = null)
    {
        var z = zoom ?? TerrainTiles.ZoomForRadius(radiusMeters);
        var cx = TerrainTiles.LonToPixelX(longitude, z);
        var cy = TerrainTiles.LatToPixelY(latitude, z);
        var radiusPx = radiusMeters / TerrainTiles.MetersPerPixel(latitude, z);
        var worldPx = (int)TerrainTiles.WorldSize(z);

        var left = Math.Max(0, (int)Math.Floor(cx - radiusPx) - 1);
        var top = Math.Max(0, (int)Math.Floor(cy - radiusPx) - 1);
        var right = Math.Min(worldPx - 1, (int)Math.Ceiling(cx + radiusPx) + 1);
        var bottom = Math.Min(worldPx - 1, (int)Math.Ceiling(cy + radiusPx) + 1);

        const int size = TerrainTiles.TileSize;
        return new TileWindow(z, left / size, right / size, top / size, bottom / size,
            left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>Every tile the window touches, row by row.</summary>
    public IReadOnlyList<TileId> Tiles
    {
        get
        {
            var list = new List<TileId>(TileCount);
            for (var y = MinTileY; y <= MaxTileY; y++)
                for (var x = MinTileX; x <= MaxTileX; x++)
                    list.Add(new TileId(Zoom, x, y));
            return list;
        }
    }

    public int TileCount => (MaxTileX - MinTileX + 1) * (MaxTileY - MinTileY + 1);

    /// <summary>Geographic bounds of the window: north, west, south, east.</summary>
    public (double North, double West, double South, double East) Bounds => (
        TerrainTiles.PixelYToLat(OriginY, Zoom),
        TerrainTiles.PixelXToLon(OriginX, Zoom),
        TerrainTiles.PixelYToLat(OriginY + Height, Zoom),
        TerrainTiles.PixelXToLon(OriginX + Width, Zoom));
}
