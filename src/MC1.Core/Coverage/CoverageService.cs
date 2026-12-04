using MC1.Core.Services;

namespace MC1.Core.Coverage;

/// <summary>
/// Terrarium terrain tiles from the AWS Open Data terrain tiles (Mapzen/Tilezen), cached on disk under
/// <c>%APPDATA%\MeshCore\terrain</c>. For Norway the tiles use Kartverket's 10 m terrain model at these zooms.
/// The EU replica of the bucket refuses anonymous requests, so the main bucket is used.
/// </summary>
public sealed class TerrainTileSource
{
    public const string UrlTemplate = "https://elevation-tiles-prod.s3.amazonaws.com/terrarium/{0}/{1}/{2}.png";

    private readonly HttpClient _http;
    private readonly string? _cacheDir;

    public TerrainTileSource(HttpClient? http = null, string? cacheDir = null)
    {
        _http = http ?? CreateClient();
        _cacheDir = cacheDir;
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MeshCore-Windows/1.0");
        return http;
    }

    public static string Url(TileId tile) => string.Format(UrlTemplate, tile.Z, tile.X, tile.Y);

    /// <summary>The cache folder, read when used because the data folder can move at start-up.</summary>
    public string CacheDir => _cacheDir ?? Path.Combine(AppPaths.Root, "terrain");

    public string CachePath(TileId tile) => Path.Combine(CacheDir, $"{tile.Z}", $"{tile.X}", $"{tile.Y}.png");

    /// <summary>The tile's PNG bytes, from the cache or downloaded and cached.</summary>
    public async Task<byte[]> GetPngAsync(TileId tile, CancellationToken cancellationToken)
    {
        var path = CachePath(tile);
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > 0) return await File.ReadAllBytesAsync(path, cancellationToken);
        }
        catch (IOException) { /* unreadable cache entry: download again */ }

        var bytes = await _http.GetByteArrayAsync(Url(tile), cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            await File.WriteAllBytesAsync(temp, bytes, cancellationToken);
            File.Move(temp, path, overwrite: true);
        }
        catch (IOException) { /* caching is best effort */ }
        catch (UnauthorizedAccessException) { /* caching is best effort */ }
        return bytes;
    }
}

/// <summary>Calculates antenna coverage layers: loads the tiles around a site and runs the viewshed off the UI thread.</summary>
public sealed class CoverageService
{
    private const int ParallelDownloads = 6;
    private readonly Func<TileId, CancellationToken, Task<byte[]>> _loadPng;

    public CoverageService(Func<TileId, CancellationToken, Task<byte[]>> loadPng) => _loadPng = loadPng;

    public static CoverageService CreateDefault() => new(new TerrainTileSource().GetPngAsync);

    /// <summary>Calculates one layer. Progress reports tiles loaded out of the total.</summary>
    /// <exception cref="Exception">A tile could not be loaded or decoded.</exception>
    public async Task<CoverageRaster> CalculateAsync(
        CoverageRequest request, IProgress<(int Loaded, int Total)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var window = TileWindow.Around(request.Latitude, request.Longitude, request.RadiusMeters);
        var tiles = window.Tiles;
        var pixels = new byte[tiles.Count][];
        var loaded = 0;
        progress?.Report((0, tiles.Count));
        using var gate = new SemaphoreSlim(ParallelDownloads);
        var jobs = tiles.Select(async (tile, index) =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var png = await _loadPng(tile, cancellationToken);
                var (width, height, rgba) = PngDecoder.DecodeRgba(png);
                if (width != TerrainTiles.TileSize || height != TerrainTiles.TileSize)
                    throw new InvalidDataException($"Terrain tile {tile} is not 256×256");
                pixels[index] = rgba;
                progress?.Report((Interlocked.Increment(ref loaded), tiles.Count));
            }
            finally { gate.Release(); }
        }).ToList();
        await Task.WhenAll(jobs);

        return await Task.Run(() => CoverageCalculator.Run(request, window, pixels), cancellationToken);
    }
}
