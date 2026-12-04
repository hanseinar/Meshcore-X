using System.Text.Json;
using System.Text.Json.Serialization;
using MC1.Core.Services;

namespace MC1.Core.Coverage;

/// <summary>One antenna site on the antenna coverage map.</summary>
public sealed record CoverageLayer
{
    /// <summary>Radii offered in the layer settings, in metres.</summary>
    public static readonly IReadOnlyList<double> RadiusOptions = [5000, 10000, 20000, 40000, 70000, 100000];

    public const double DefaultRadiusMeters = 20000;
    public const double DefaultTransmitterHeightMeters = 10;
    public const double DefaultReceiverHeightMeters = 2;
    public const double MaxAntennaHeightMeters = 120;

    /// <summary>Layer colours, chosen to stay apart when layers overlap on street, topographic and satellite maps.</summary>
    public static readonly IReadOnlyList<uint> Palette =
        [0xFF2563EB, 0xFFDC2626, 0xFF16A34A, 0xFF9333EA, 0xFFF59E0B, 0xFF0891B2, 0xFFDB2777, 0xFF65A30D];

    /// <summary>Overlay alpha, so the map shows through and overlaps mix.</summary>
    public const byte OverlayAlpha = 0x73;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = "";
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public double RadiusMeters { get; init; } = DefaultRadiusMeters;
    public double TransmitterHeightMeters { get; init; } = DefaultTransmitterHeightMeters;
    public double ReceiverHeightMeters { get; init; } = DefaultReceiverHeightMeters;

    /// <summary>Opaque layer colour, 0xFFRRGGBB.</summary>
    public uint Color { get; init; } = Palette[0];
    public bool Visible { get; init; } = true;

    /// <summary>The overlay colour: the layer colour at <see cref="OverlayAlpha"/>.</summary>
    [JsonIgnore]
    public uint OverlayColor => ((uint)OverlayAlpha << 24) | (Color & 0xFFFFFF);

    /// <summary>True when the other version needs a new calculation to show this layer.</summary>
    public bool NeedsRecalculation(CoverageLayer other) =>
        Latitude != other.Latitude || Longitude != other.Longitude || RadiusMeters != other.RadiusMeters ||
        TransmitterHeightMeters != other.TransmitterHeightMeters ||
        ReceiverHeightMeters != other.ReceiverHeightMeters || Color != other.Color;

    public CoverageRequest ToRequest() => new(Latitude, Longitude, RadiusMeters,
        TransmitterHeightMeters, ReceiverHeightMeters, OverlayColor);

    /// <summary>A copy with out-of-range values replaced, as read from a file that may be hand-edited or old.</summary>
    public CoverageLayer? Sanitized()
    {
        if (string.IsNullOrWhiteSpace(Id) || double.IsNaN(Latitude) || double.IsNaN(Longitude)) return null;
        if (Math.Abs(Latitude) > 90 || Math.Abs(Longitude) > 180) return null;
        static double Height(double value, double fallback) =>
            double.IsNaN(value) || value < 0 ? fallback : Math.Min(value, MaxAntennaHeightMeters);
        return this with
        {
            Name = Name ?? "",
            RadiusMeters = RadiusMeters > 0 && !double.IsNaN(RadiusMeters) ? RadiusMeters : DefaultRadiusMeters,
            TransmitterHeightMeters = Height(TransmitterHeightMeters, DefaultTransmitterHeightMeters),
            ReceiverHeightMeters = Height(ReceiverHeightMeters, DefaultReceiverHeightMeters),
            Color = Color | 0xFF000000,
        };
    }
}

/// <summary>
/// Saves the antenna coverage layers to <c>coverage_layers.json</c> in the data folder. Layers are planning data,
/// not radio data, so they are kept for the app as a whole rather than per radio.
/// </summary>
public sealed class CoverageLayerStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string? _path;

    public CoverageLayerStore(string? path = null) => _path = path;

    public string Path => _path ?? System.IO.Path.Combine(AppPaths.Root, "coverage_layers.json");

    public List<CoverageLayer> Load()
    {
        try
        {
            if (!File.Exists(Path)) return [];
            var layers = JsonSerializer.Deserialize<List<CoverageLayer?>>(File.ReadAllText(Path), Options) ?? [];
            return layers.Select(l => l?.Sanitized()).OfType<CoverageLayer>().ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public void Save(IEnumerable<CoverageLayer> layers)
    {
        var dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(layers.ToList(), Options));
        File.Move(temp, Path, overwrite: true);
    }
}
