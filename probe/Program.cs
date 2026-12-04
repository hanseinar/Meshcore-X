using MC1.Core.Coverage;
var src = new TerrainTileSource(cacheDir: "/tmp/terrain");
var service = new CoverageService(src.GetPngAsync);
// Find the highest ground within 15 km of Hjelmeland and compute coverage from it.
var w = TileWindow.Around(59.22, 6.25, 15000);
var pngs = new List<byte[]>();
foreach (var t in w.Tiles) pngs.Add(PngDecoder.DecodeRgba(await src.GetPngAsync(t, default)).Rgba);
var g = ElevationGrid.FromTiles(w, pngs);
int bx = 0, by = 0; float best = -1;
for (var y = 0; y < g.Height; y++) for (var x = 0; x < g.Width; x++) if (g.At(x, y) > best) { best = g.At(x, y); bx = x; by = y; }
var lat = TerrainTiles.PixelYToLat(w.OriginY + by + 0.5, w.Zoom); var lon = TerrainTiles.PixelXToLon(w.OriginX + bx + 0.5, w.Zoom);
Console.WriteLine($"summit {lat:0.00000},{lon:0.00000} elev {best:0} m (zoom {w.Zoom})");
foreach (var r in new[] { 20000.0, 40000.0 })
{
    var res = await service.CalculateAsync(new CoverageRequest(lat, lon, r, 10, 2, 0x80FF0000));
    Console.WriteLine($"summit r={r/1000} km visible={res.VisibleFraction:P1} ground={res.SiteElevationMeters:0}");
}
// Same with a point 400 m east of the summit (on the slope).
foreach (var off in new[] { 0.002, 0.005, 0.01 })
{
    var res = await service.CalculateAsync(new CoverageRequest(lat, lon + off, 40000, 10, 2, 0x80FF0000));
    Console.WriteLine($"offset lon+{off} visible={res.VisibleFraction:P1} ground={res.SiteElevationMeters:0}");
}
