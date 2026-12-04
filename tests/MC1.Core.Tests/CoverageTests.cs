using System.Buffers.Binary;
using System.IO.Compression;
using MC1.Core.Coverage;
using Xunit;

namespace MC1.Core.Tests;

public class CoverageTests
{
    /// <summary>Encodes an 8-bit PNG (filter 0 or 1 per row). The decoder does not check CRCs, so they are zero.</summary>
    internal static byte[] EncodePng(int width, int height, int colorType, byte[] pixels, byte[]? palette = null, byte filter = 0)
    {
        var channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        var stride = width * channels;
        var raw = new byte[height * (stride + 1)];
        for (var y = 0; y < height; y++)
        {
            raw[y * (stride + 1)] = filter;
            for (var x = 0; x < stride; x++)
            {
                var value = pixels[y * stride + x];
                var left = filter == 1 && x >= channels ? pixels[y * stride + x - channels] : 0;
                raw[y * (stride + 1) + 1 + x] = (byte)(value - left);
            }
        }
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(raw);

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string type, byte[] data)
        {
            Span<byte> len = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
            png.Write(len);
            png.Write(System.Text.Encoding.ASCII.GetBytes(type));
            png.Write(data);
            png.Write(new byte[4]);
        }
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)height);
        ihdr[8] = 8;
        ihdr[9] = (byte)colorType;
        Chunk("IHDR", ihdr);
        if (palette is not null) Chunk("PLTE", palette);
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", []);
        return png.ToArray();
    }

    /// <summary>A 256×256 RGB Terrarium PNG with every pixel at the height.</summary>
    internal static byte[] TerrariumPng(int height, byte filter = 0)
    {
        var value = height + 32768;
        var pixels = new byte[256 * 256 * 3];
        for (var i = 0; i < 256 * 256; i++)
        {
            pixels[i * 3] = (byte)(value >> 8);
            pixels[i * 3 + 1] = (byte)(value & 0xFF);
        }
        return EncodePng(256, 256, 2, pixels, filter: filter);
    }

    private static byte[] TerrariumRgba(int height) => PngDecoder.DecodeRgba(TerrariumPng(height)).Rgba;

    // ---- Terrain tiles ----

    [Fact]
    public void Terrarium_decodes_heights_and_raises_seabed_to_sea_level()
    {
        byte[] rgba = [128, 0, 0, 255, 129, 0, 0, 255, 128, 100, 128, 255, 131, 232, 0, 255, 127, 0, 0, 255];
        Assert.Equal(new float[] { 0f, 256f, 100.5f, 1000f, 0f }, TerrainTiles.DecodeTerrarium(rgba));
    }

    [Fact]
    public void Mercator_conversions_round_trip_and_match_the_standard_scale()
    {
        Assert.Equal(128, TerrainTiles.LonToPixelX(0, 0), 9);
        Assert.Equal(128, TerrainTiles.LatToPixelY(0, 0), 9);
        var x = TerrainTiles.LonToPixelX(6.05, 12);
        var y = TerrainTiles.LatToPixelY(59.2, 12);
        Assert.Equal(6.05, TerrainTiles.PixelXToLon(x, 12), 9);
        Assert.Equal(59.2, TerrainTiles.PixelYToLat(y, 12), 9);
        Assert.Equal(156543.03, TerrainTiles.MetersPerPixel(0, 0), 2);
        Assert.InRange(TerrainTiles.MetersPerPixel(60, 11), 38.15, 38.25);
    }

    [Theory]
    [InlineData(5000, 13)]
    [InlineData(10000, 12)]
    [InlineData(20000, 11)]
    [InlineData(40000, 10)]
    [InlineData(70000, 9)]
    [InlineData(100000, 9)]
    public void Window_zoom_follows_the_radius_and_needs_at_most_36_tiles(double radius, int zoom)
    {
        var window = TileWindow.Around(59.2, 6.05, radius);
        Assert.Equal(zoom, window.Zoom);
        Assert.InRange(window.TileCount, 1, 36);
        Assert.Equal(window.TileCount, window.Tiles.Count);

        var cx = TerrainTiles.LonToPixelX(6.05, zoom) - window.OriginX;
        var cy = TerrainTiles.LatToPixelY(59.2, zoom) - window.OriginY;
        var r = radius / TerrainTiles.MetersPerPixel(59.2, zoom);
        Assert.True(cx - r >= 0 && cy - r >= 0 && cx + r < window.Width && cy + r < window.Height);
        var (north, west, south, east) = window.Bounds;
        Assert.True(north > 59.2 && south < 59.2 && west < 6.05 && east > 6.05);
    }

    // ---- PNG ----

    [Fact]
    public void Png_decoder_keeps_terrain_heights_with_and_without_row_filters()
    {
        foreach (byte filter in new byte[] { 0, 1 })
        {
            var (w, h, rgba) = PngDecoder.DecodeRgba(TerrariumPng(1234, filter));
            Assert.Equal(256, w);
            Assert.Equal(256, h);
            var heights = TerrainTiles.DecodeTerrarium(rgba);
            Assert.All(new[] { heights[0], heights[^1], heights[300] }, v => Assert.Equal(1234f, v));
        }
    }

    [Fact]
    public void Png_decoder_reads_rgba_grey_and_palette()
    {
        var rgba = PngDecoder.DecodeRgba(EncodePng(1, 1, 6, [1, 2, 3, 4])).Rgba;
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, rgba);
        var grey = PngDecoder.DecodeRgba(EncodePng(1, 1, 0, [9])).Rgba;
        Assert.Equal(new byte[] { 9, 9, 9, 255 }, grey);
        var pal = PngDecoder.DecodeRgba(EncodePng(1, 1, 3, [1], palette: [0, 0, 0, 7, 8, 9])).Rgba;
        Assert.Equal(new byte[] { 7, 8, 9, 255 }, pal);
    }

    [Fact]
    public void Png_decoder_rejects_other_data()
    {
        Assert.Throws<InvalidDataException>(() => PngDecoder.DecodeRgba([1, 2, 3]));
        Assert.Throws<InvalidDataException>(() => PngDecoder.DecodeRgba(System.Text.Encoding.ASCII.GetBytes("<Error>AccessDenied</Error>")));
    }

    // ---- Viewshed ----

    private static ElevationGrid Flat(int size, float height)
    {
        var data = new float[size * size];
        Array.Fill(data, height);
        return new ElevationGrid(size, size, data);
    }

    private static ViewshedInput Input(ElevationGrid grid, double radius = 100, double mpp = 10, double tx = 10, double rx = 2) =>
        new(grid, grid.Width / 2, grid.Height / 2, radius, mpp, tx, rx, Viewshed.DefaultKFactor);

    private static bool Visible(byte[] mask, ElevationGrid grid, int x, int y) => mask[y * grid.Width + x] == 1;

    [Fact]
    public void Everything_within_the_radius_is_visible_on_flat_ground()
    {
        var grid = Flat(201, 50);
        var mask = Viewshed.Compute(Input(grid));
        for (var y = 0; y < grid.Height; y++)
            for (var x = 0; x < grid.Width; x++)
            {
                var d = Math.Sqrt((x - 100) * (x - 100) + (y - 100) * (y - 100));
                if (d <= 99) Assert.True(Visible(mask, grid, x, y), $"{x},{y}");
                if (d > 101) Assert.False(Visible(mask, grid, x, y), $"{x},{y}");
            }
    }

    [Fact]
    public void A_ridge_hides_the_ground_behind_it_but_not_from_a_high_site()
    {
        var grid = Flat(201, 0);
        for (var y = 0; y < grid.Height; y++) grid.Data[y * grid.Width + 120] = 200;
        var mask = Viewshed.Compute(Input(grid));
        Assert.True(Visible(mask, grid, 110, 100));
        Assert.True(Visible(mask, grid, 120, 100));
        Assert.False(Visible(mask, grid, 130, 100));
        Assert.False(Visible(mask, grid, 190, 100));
        Assert.True(Visible(mask, grid, 10, 100));

        var low = Flat(201, 0);
        for (var y = 0; y < low.Height; y++) low.Data[y * low.Width + 120] = 5;
        low.Data[100 * low.Width + 100] = 500;
        Assert.True(Visible(Viewshed.Compute(Input(low)), low, 190, 100));
    }

    [Fact]
    public void Earth_curvature_limits_the_range_over_flat_ground()
    {
        // 300 px at 100 m: 30 km. With 1 m antennas the radio horizon is about 8 km.
        var grid = Flat(601, 0);
        var mask = Viewshed.Compute(Input(grid, radius: 300, mpp: 100, tx: 1, rx: 1));
        Assert.True(Visible(mask, grid, 330, 300));
        Assert.False(Visible(mask, grid, 500, 300));
    }

    [Fact]
    public void An_observer_outside_the_grid_sees_nothing()
    {
        var grid = Flat(11, 0);
        var mask = Viewshed.Compute(new ViewshedInput(grid, -5, 5, 5, 10, 10, 2, Viewshed.DefaultKFactor));
        Assert.All(mask, v => Assert.Equal(0, v));
    }

    [Fact]
    public void Window_grid_places_each_tile_at_its_position()
    {
        var window = new TileWindow(12, 10, 11, 20, 20, 10 * 256 + 200, 20 * 256 + 10, 100, 50);
        var grid = ElevationGrid.FromTiles(window, [TerrariumRgba(100), TerrariumRgba(300)]);
        Assert.Equal(100, grid.At(0, 0));
        Assert.Equal(100, grid.At(55, 49));
        Assert.Equal(300, grid.At(56, 0));
        Assert.Equal(300, grid.At(99, 49));
        Assert.Throws<ArgumentException>(() => ElevationGrid.FromTiles(window, [TerrariumRgba(0)]));
    }

    // ---- Service ----

    [Fact]
    public async Task Service_colours_visible_ground_inside_the_radius()
    {
        var png = TerrariumPng(20);
        var requested = new System.Collections.Concurrent.ConcurrentBag<TileId>();
        var service = new CoverageService((tile, _) => { requested.Add(tile); return Task.FromResult(png); });
        var progress = new List<(int, int)>();
        var request = new CoverageRequest(59.2, 6.05, 5000, 10, 2, 0x802563EB);

        var raster = await service.CalculateAsync(request, new SyncProgress(progress));

        var window = TileWindow.Around(59.2, 6.05, 5000);
        Assert.Equal(window.Tiles.ToHashSet(), requested.ToHashSet());
        Assert.Equal((0, window.TileCount), progress[0]);
        Assert.Contains((window.TileCount, window.TileCount), progress);
        Assert.Equal(13, raster.Zoom);
        Assert.Equal(window.Width * window.Height * 4, raster.Bgra.Length);
        Assert.True(raster.VisibleFraction > 0.99);
        Assert.Equal(20, raster.SiteElevationMeters);
        Assert.True(raster.North > 59.2 && raster.South < 59.2);

        var o = (raster.Height / 2 * raster.Width + raster.Width / 2) * 4;
        // Premultiplied BGRA of 0x802563EB.
        Assert.Equal(new byte[] { 0xEB * 0x80 / 255, 0x63 * 0x80 / 255, 0x25 * 0x80 / 255, 0x80 }, raster.Bgra[o..(o + 4)]);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, raster.Bgra[0..4]);
    }

    [Fact]
    public async Task Service_fails_when_a_tile_cannot_be_loaded_or_is_not_a_tile()
    {
        var request = new CoverageRequest(59.2, 6.05, 5000, 10, 2, 0x802563EB);
        var offline = new CoverageService((_, _) => throw new HttpRequestException("offline"));
        await Assert.ThrowsAsync<HttpRequestException>(() => offline.CalculateAsync(request));
        var denied = new CoverageService((_, _) => Task.FromResult(System.Text.Encoding.ASCII.GetBytes("<Error/>")));
        await Assert.ThrowsAsync<InvalidDataException>(() => denied.CalculateAsync(request));
    }

    [Fact]
    public async Task Tile_source_caches_downloads_on_disk()
    {
        var dir = Directory.CreateTempSubdirectory("terrain-test").FullName;
        var handler = new CountingHandler(TerrariumPng(7));
        var source = new TerrainTileSource(new HttpClient(handler), dir);
        var tile = new TileId(11, 1058, 597);

        var first = await source.GetPngAsync(tile, CancellationToken.None);
        var second = await source.GetPngAsync(tile, CancellationToken.None);

        Assert.Equal(1, handler.Calls);
        Assert.Equal("https://elevation-tiles-prod.s3.amazonaws.com/terrarium/11/1058/597.png", handler.LastUrl);
        Assert.Equal(first, second);
        Assert.True(File.Exists(Path.Combine(dir, "11", "1058", "597.png")));
    }

    // ---- Layers ----

    [Fact]
    public void Layers_round_trip_through_the_store_and_bad_entries_are_dropped()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("layers-test").FullName, "coverage_layers.json");
        var store = new CoverageLayerStore(path);
        var site = new CoverageLayer { Name = "Høge Knuten", Latitude = 59.25, Longitude = 6.31, RadiusMeters = 40000, TransmitterHeightMeters = 6, ReceiverHeightMeters = 1.5, Color = 0xFFDC2626, Visible = false };
        store.Save([site, site with { Id = "b", Name = "Second", Visible = true }]);

        var loaded = store.Load();
        Assert.Equal(2, loaded.Count);
        Assert.Equal(site, loaded[0]);
        Assert.Equal("Second", loaded[1].Name);

        File.WriteAllText(path, """[{"Id":"x","Name":"Bad","Latitude":120,"Longitude":6},{"Id":"y","Name":"Ok","Latitude":59,"Longitude":6,"TransmitterHeightMeters":-3,"ReceiverHeightMeters":500,"RadiusMeters":0,"Color":255}]""");
        var cleaned = store.Load();
        Assert.Single(cleaned);
        Assert.Equal(CoverageLayer.DefaultTransmitterHeightMeters, cleaned[0].TransmitterHeightMeters);
        Assert.Equal(CoverageLayer.MaxAntennaHeightMeters, cleaned[0].ReceiverHeightMeters);
        Assert.Equal(CoverageLayer.DefaultRadiusMeters, cleaned[0].RadiusMeters);
        Assert.Equal(0xFF0000FFu, cleaned[0].Color);

        File.WriteAllText(path, "{not json");
        Assert.Empty(store.Load());
    }

    [Fact]
    public void Renaming_or_hiding_does_not_need_a_new_calculation()
    {
        var site = new CoverageLayer { Name = "A", Latitude = 59, Longitude = 6 };
        Assert.False(site.NeedsRecalculation(site with { Name = "B", Visible = false }));
        Assert.True(site.NeedsRecalculation(site with { RadiusMeters = 5000 }));
        Assert.True(site.NeedsRecalculation(site with { Color = CoverageLayer.Palette[1] }));
        Assert.Equal(0x732563EBu, site.OverlayColor);
    }

    private sealed class SyncProgress(List<(int, int)> list) : IProgress<(int Loaded, int Total)>
    {
        public void Report((int Loaded, int Total) value) { lock (list) list.Add(value); }
    }

    private sealed class CountingHandler(byte[] body) : HttpMessageHandler
    {
        public int Calls;
        public string? LastUrl;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            LastUrl = request.RequestUri?.ToString();
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }
}
