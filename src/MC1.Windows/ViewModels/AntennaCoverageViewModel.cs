using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MC1.Core.Coverage;
using MC1.Windows.Controls;
using MC1.Windows.Services;
using MeshCore;

namespace MC1.Windows.ViewModels;

/// <summary>A radius choice in the layer settings.</summary>
public sealed record CoverageRadiusOption(double Meters, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A colour choice in the layer settings.</summary>
public sealed record CoverageColorOption(uint Argb, string Hex, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// Antenna coverage: one line-of-sight layer per antenna site, drawn over each other on the map so the overlaps show
/// where links between sites are possible. Same method as the MeshCore Open HES fork.
/// </summary>
public sealed partial class AntennaCoverageViewModel : ToolPage
{
    private readonly CoverageLayerStore _store;
    private readonly CoverageService _service;
    private bool _loaded;

    public AntennaCoverageViewModel(MainWindowViewModel main, CoverageLayerStore? store = null, CoverageService? service = null)
    {
        _store = store ?? new CoverageLayerStore();
        _service = service ?? CoverageService.CreateDefault();
        _layerId = Core.Settings.Current.MapLayer is { Length: > 0 } id ? id : TileService.Layers[0].Id;
        ColorOptions = CoverageLayer.Palette
            .Select((c, i) => new CoverageColorOption(c, $"#{c & 0xFFFFFF:X6}", L.F("Colour {0}", i + 1)))
            .ToList();
    }

    public ObservableCollection<CoverageLayerItem> Layers { get; } = new();
    public ObservableCollection<MapImageOverlay> Overlays { get; } = new();
    public ObservableCollection<MapMarker> Markers { get; } = new();
    public ObservableCollection<LosPlace> Places { get; } = new();
    public IReadOnlyList<MapLayerInfo> MapLayers { get; } = TileService.Layers.Select(l => l with { Name = LayerName(l) }).ToList();
    public IReadOnlyList<CoverageColorOption> ColorOptions { get; }
    public IReadOnlyList<CoverageRadiusOption> RadiusOptions =>
        CoverageLayer.RadiusOptions.Select(r => new CoverageRadiusOption(r, FormatDistance(r))).ToList();
    public bool Metric => Core.Settings.Current.UseMetricUnits;

    [ObservableProperty] private double _centerLatitude = 59.0;
    [ObservableProperty] private double _centerLongitude = 6.0;
    [ObservableProperty] private double _zoom = 9;
    [ObservableProperty] private string _layerId;
    [ObservableProperty] private MapMarker? _selectedMarker;
    [ObservableProperty] private LosPlace? _pickPlace;
    [ObservableProperty] private CoverageLayerItem? _selectedLayer;

    public bool HasLayers => Layers.Count > 0;

    private static string LayerName(MapLayerInfo layer) => layer.Id switch
    {
        "Standard" => L.T("Standard"),
        "Dark" => L.T("Dark"),
        "Satellite" => L.T("Satellite"),
        "Topo" => L.T("Topographic"),
        _ => layer.Name,
    };

    public string FormatDistance(double meters) => Metric
        ? string.Create(CultureInfo.CurrentCulture, $"{meters / 1000:0.#} km")
        : string.Create(CultureInfo.CurrentCulture, $"{meters / 1609.344:0.#} mi");

    public override void OnShown()
    {
        OnPropertyChanged(nameof(Metric));
        OnPropertyChanged(nameof(RadiusOptions));
        Places.Clear();
        if (Core.SelfInfo is { } s && (s.Latitude != 0 || s.Longitude != 0)) Places.Add(new LosPlace(L.F("{0} (your radio)", s.Name), s.Latitude, s.Longitude));
        foreach (var c in Core.Contacts.GetAll().Where(c => c.HasLocation).OrderBy(c => c.ContactType != ContactType.Repeater).ThenBy(c => c.DisplayName))
            Places.Add(new LosPlace(c.DisplayName, c.Latitude, c.Longitude));

        if (!_loaded)
        {
            _loaded = true;
            foreach (var layer in _store.Load()) AddItem(layer, calculate: layer.Visible);
            if (Layers.Count > 0) CenterOn(Layers[0].Layer.Latitude, Layers[0].Layer.Longitude, 10);
            else if (Places.Count > 0) CenterOn(Places[0].Lat, Places[0].Lon, 10);
        }
        RefreshMarkers();
    }

    private void CenterOn(double lat, double lon, double zoom)
    {
        CenterLatitude = lat;
        CenterLongitude = lon;
        Zoom = zoom;
    }

    partial void OnLayerIdChanged(string value) => RefreshMarkers();

    partial void OnPickPlaceChanged(LosPlace? value)
    {
        if (value is null) return;
        AddSite(value.Lat, value.Lon, value.Name);
        Dispatcher.UIThread.Post(() => PickPlace = null);
    }

    partial void OnSelectedMarkerChanged(MapMarker? value)
    {
        if (value?.Tag is CoverageLayerItem item) SelectedLayer = item;
        else if (value?.Tag is LosPlace place) AddSite(place.Lat, place.Lon, place.Name);
        if (value is not null) Dispatcher.UIThread.Post(() => SelectedMarker = null);
    }

    /// <summary>Adds a site at a map position (from the map's right-click menu).</summary>
    public void AddSiteAt(double lat, double lon) => AddSite(lat, lon, null);

    private void AddSite(double lat, double lon, string? name)
    {
        var color = CoverageLayer.Palette[Layers.Count % CoverageLayer.Palette.Count];
        var layer = new CoverageLayer
        {
            Name = name ?? L.F("Site {0}", Layers.Count + 1),
            Latitude = Math.Round(lat, 6),
            Longitude = Math.Round(lon, 6),
            Color = color,
        };
        var item = AddItem(layer, calculate: true);
        SelectedLayer = item;
        Save();
    }

    private CoverageLayerItem AddItem(CoverageLayer layer, bool calculate)
    {
        var item = new CoverageLayerItem(this, layer);
        Layers.Add(item);
        OnPropertyChanged(nameof(HasLayers));
        if (calculate) _ = item.Recalculate();
        RefreshMarkers();
        return item;
    }

    internal void Save()
    {
        try { _store.Save(Layers.Select(l => l.Layer)); }
        catch (Exception ex) { Core.Log.Warn("Coverage", $"Could not save coverage layers: {ex.Message}"); }
    }

    internal CoverageService Service => _service;

    internal void RefreshOverlays()
    {
        Overlays.Clear();
        foreach (var item in Layers)
            if (item.Visible && item.Overlay is { } o) Overlays.Add(o);
    }

    internal void RefreshMarkers()
    {
        Markers.Clear();
        foreach (var place in Places)
            Markers.Add(new MapMarker { Id = "place:" + place.Name, Latitude = place.Lat, Longitude = place.Lon, Label = place.Name, Kind = MapMarkerKind.Discovered, Color = "#64748B", Tag = place });
        foreach (var item in Layers)
            Markers.Add(new MapMarker { Id = "site:" + item.Layer.Id, Latitude = item.Layer.Latitude, Longitude = item.Layer.Longitude, Label = item.Name, Kind = MapMarkerKind.Repeater, Color = item.ColorHex, Tag = item });
    }

    [RelayCommand]
    private void GoTo(CoverageLayerItem item)
    {
        var zoom = item.Layer.RadiusMeters switch { <= 5000 => 12, <= 10000 => 11, <= 20000 => 10, _ => 9 };
        CenterOn(item.Layer.Latitude, item.Layer.Longitude, zoom);
        SelectedLayer = item;
    }

    [RelayCommand]
    private async Task Remove(CoverageLayerItem item)
    {
        if (!await AppHost.Dialogs.Confirm(L.T("Remove layer?"), L.F("{0} is removed from the map.", item.Name), L.T("Remove"), true)) return;
        item.Cancel();
        Layers.Remove(item);
        OnPropertyChanged(nameof(HasLayers));
        if (SelectedLayer == item) SelectedLayer = null;
        Save();
        RefreshOverlays();
        RefreshMarkers();
    }

    [RelayCommand]
    private async Task RemoveAll()
    {
        if (Layers.Count == 0) return;
        if (!await AppHost.Dialogs.Confirm(L.T("Remove all layers?"), L.T("All antenna sites are removed from the map."), L.T("Remove all"), true)) return;
        foreach (var item in Layers) item.Cancel();
        Layers.Clear();
        OnPropertyChanged(nameof(HasLayers));
        SelectedLayer = null;
        Save();
        RefreshOverlays();
        RefreshMarkers();
    }

    /// <summary>Turns a calculated raster into a bitmap overlay.</summary>
    internal static MapImageOverlay ToOverlay(CoverageRaster raster)
    {
        var bitmap = new WriteableBitmap(new PixelSize(raster.Width, raster.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var fb = bitmap.Lock())
        {
            for (var y = 0; y < raster.Height; y++)
                Marshal.Copy(raster.Bgra, y * raster.Width * 4, fb.Address + y * fb.RowBytes, raster.Width * 4);
        }
        return new MapImageOverlay { Image = bitmap, North = raster.North, West = raster.West, South = raster.South, East = raster.East };
    }
}

/// <summary>One site in the layer list, with its settings, calculation state and overlay.</summary>
public sealed partial class CoverageLayerItem : ObservableObject
{
    private readonly AntennaCoverageViewModel _owner;
    private CancellationTokenSource? _cts;
    private DispatcherTimer? _debounce;

    public CoverageLayerItem(AntennaCoverageViewModel owner, CoverageLayer layer)
    {
        _owner = owner;
        Layer = layer;
        _name = layer.Name;
        _visible = layer.Visible;
        _transmitterHeight = layer.TransmitterHeightMeters;
        _receiverHeight = layer.ReceiverHeightMeters;
        _radius = owner.RadiusOptions.FirstOrDefault(r => r.Meters == layer.RadiusMeters)
                  ?? new CoverageRadiusOption(layer.RadiusMeters, owner.FormatDistance(layer.RadiusMeters));
        _color = owner.ColorOptions.FirstOrDefault(c => c.Argb == layer.Color)
                 ?? new CoverageColorOption(layer.Color, $"#{layer.Color & 0xFFFFFF:X6}", L.T("Custom"));
    }

    public CoverageLayer Layer { get; private set; }
    public MapImageOverlay? Overlay { get; private set; }

    [ObservableProperty] private string _name;
    [ObservableProperty] private bool _visible;
    [ObservableProperty] private double _transmitterHeight;
    [ObservableProperty] private double _receiverHeight;
    [ObservableProperty] private CoverageRadiusOption _radius;
    [ObservableProperty] private CoverageColorOption _color;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private double _progress;

    public string ColorHex => Color.Hex;
    public string Summary => L.F("{0} · site {1} m · receiver {2} m", Radius.Label, TransmitterHeight.ToString("0.#", CultureInfo.CurrentCulture), ReceiverHeight.ToString("0.#", CultureInfo.CurrentCulture));

    partial void OnNameChanged(string value) => Update(Layer with { Name = value.Trim() }, recalculate: false);
    partial void OnVisibleChanged(bool value)
    {
        Update(Layer with { Visible = value }, recalculate: false);
        if (value && Overlay is null && !IsBusy) _ = Recalculate();
    }
    partial void OnTransmitterHeightChanged(double value) => Update(Layer with { TransmitterHeightMeters = Math.Clamp(value, 0, CoverageLayer.MaxAntennaHeightMeters) }, recalculate: true);
    partial void OnReceiverHeightChanged(double value) => Update(Layer with { ReceiverHeightMeters = Math.Clamp(value, 0, CoverageLayer.MaxAntennaHeightMeters) }, recalculate: true);
    partial void OnRadiusChanged(CoverageRadiusOption value) => Update(Layer with { RadiusMeters = value.Meters }, recalculate: true);
    partial void OnColorChanged(CoverageColorOption value)
    {
        OnPropertyChanged(nameof(ColorHex));
        Update(Layer with { Color = value.Argb }, recalculate: true);
    }

    private void Update(CoverageLayer updated, bool recalculate)
    {
        if (updated == Layer) return;
        Layer = updated;
        OnPropertyChanged(nameof(Summary));
        _owner.Save();
        _owner.RefreshOverlays();
        _owner.RefreshMarkers();
        if (recalculate && Visible) ScheduleRecalculate();
    }

    /// <summary>Waits briefly so dragging a value does not start a calculation per step.</summary>
    private void ScheduleRecalculate()
    {
        _debounce ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _debounce.Stop();
        _debounce.Tick -= OnDebounce;
        _debounce.Tick += OnDebounce;
        _debounce.Start();
    }

    private void OnDebounce(object? sender, EventArgs e)
    {
        _debounce?.Stop();
        _ = Recalculate();
    }

    internal void Cancel()
    {
        _debounce?.Stop();
        _cts?.Cancel();
    }

    [RelayCommand]
    public async Task Recalculate()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var layer = Layer;
        IsBusy = true;
        HasError = false;
        Progress = 0;
        Status = L.T("Loading terrain…");
        var progress = new Progress<(int Loaded, int Total)>(p =>
        {
            if (cts.IsCancellationRequested) return;
            Progress = p.Total == 0 ? 0 : 100.0 * p.Loaded / p.Total;
            Status = p.Loaded < p.Total ? L.F("Loading terrain {0} of {1}", p.Loaded, p.Total) : L.T("Calculating line of sight");
        });
        try
        {
            var raster = await _owner.Service.CalculateAsync(layer.ToRequest(), progress, cts.Token);
            if (cts.IsCancellationRequested || layer.NeedsRecalculation(Layer)) return;
            var smooth = await Task.Run(() => CoverageSmoothing.Smooth(raster), cts.Token);
            if (cts.IsCancellationRequested || layer.NeedsRecalculation(Layer)) return;
            Overlay = AntennaCoverageViewModel.ToOverlay(smooth);
            Status = L.F("{0}% in line of sight · ground {1} m", (raster.VisibleFraction * 100).ToString("0", CultureInfo.CurrentCulture), raster.SiteElevationMeters.ToString("0", CultureInfo.CurrentCulture));
            IsBusy = false;
            _owner.RefreshOverlays();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested) return;
            AppHost.Core?.Log.Warn("Coverage", $"Antenna coverage failed: {ex.Message}");
            IsBusy = false;
            HasError = true;
            Status = L.T("Terrain data unavailable. Check the connection and try again.");
        }
    }
}
