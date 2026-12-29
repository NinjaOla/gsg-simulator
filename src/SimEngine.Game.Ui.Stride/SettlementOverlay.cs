using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using SimEngine.Game.Packs;
using Stride.CommunityToolkit.Engine;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal sealed class SettlementOverlay : IDisposable
{
    public const float HubMinZoom = 12;
    internal sealed record Place(string Name, string Label, double Longitude, double Latitude, SettlementType Style,
        MapLayers Layer)
    {
        public bool Area => Layer == MapLayers.UrbanAreas;
    }
    private sealed record Area(Place Place, Geometry Shape);
    private readonly List<Area> _areas = [];
    private readonly List<(float MinZoom, GlobeLand Mesh)> _areaMeshes = [];
    private readonly record struct Marker(Vector3 Normal, Place Place, Border Dot);
    private readonly List<Marker> _markers = [];
    private readonly Canvas _canvas;
    private readonly TextBlock _label;
    private readonly Border _tip;
    private readonly float _radius;
    private readonly ModelComponent _surface;
    public MapLayers Layers { get; set; }

    public SettlementOverlay(IReadOnlyList<Settlement> places, IReadOnlyList<TransportHub> hubs, Canvas canvas, SpriteFont font, float radius, Entity globe, GraphicsDevice device)
    {
        _canvas = canvas;
        _radius = radius;
        _surface = globe.Get<ModelComponent>();
        var names = places.ToDictionary(p => p.Id, p => p.Name);
        var ink = new Color(20, 30, 46);
        var reader = new GeoJsonReader();
        foreach (var town in places.OrderBy(p => p.Population))
        {
            var year = town.PopulationYear is { } date ? $" ({date})" : "";
            var label = town.PopulationIncludedIn is { } parent
                ? $"{town.Name}   Counted in {names[parent]}"
                : $"{town.Name}   {town.Population:N0} residents{year}";
            var place = new Place(town.Name, label, town.Longitude, town.Latitude, town.Style,
                town.Footprint == null ? MapLayers.Towns : MapLayers.UrbanAreas);
            if (town.Footprint is { } footprint)
            {
                var shape = reader.Read<Geometry>(footprint.GetRawText());
                if (shape.IsEmpty || !shape.IsValid)
                    throw new InvalidDataException($"Invalid settlement footprint for '{town.Id}'.");
                _areas.Add(new(place, shape));
                continue;
            }
            Add(town.Id, place, null);
        }
        // Share GPU resources without merging the shapes used for picking.
        foreach (var group in _areas.GroupBy(a => (a.Place.Style.MinZoom, a.Place.Style.Color)))
        {
            var shapes = new GeometryCollection(group.Select(a => a.Shape).ToArray());
            var mesh = new GlobeLand(device, globe, shapes, radius + AreaLift, GlobeSurface.ParseColor(group.Key.Color));
            _areaMeshes.Add((group.Key.MinZoom, mesh));
        }
        foreach (var hub in hubs)
        {
            var kind = hub.Airport ? "airport" : "port";
            var role = hub.Role == "dual" ? "international / military" : hub.Role;
            var style = new SettlementType(16, hub.Airport ? "#B4EDFF" : "#66E1B7", HubMinZoom);
            Add(hub.Id, new Place($"{hub.Name} ({kind})", $"{hub.Name}   {role} {kind}", hub.Longitude, hub.Latitude, style,
                hub.Airport ? MapLayers.Airports : MapLayers.Ports),
                new TextBlock { Font = font, Text = hub.Airport ? "A" : "P", TextSize = 13, TextColor = ink, HorizontalAlignment = HorizontalAlignment.Center });
        }

        void Add(string id, Place place, TextBlock? symbol)
        {
            var dot = new Border
            {
                Name = id, Width = place.Style.Size, Height = place.Style.Size, Content = symbol,
                BackgroundColor = GlobeSurface.ParseColor(place.Style.Color),
                BorderColor = ink, BorderThickness = new Thickness(1, 1, 1, 1),
            };
            dot.SetCanvasPinOrigin(new Vector3(0.5f, 0.5f, 0));
            _markers.Add(new(GeoProjection.ToUnitSphere((float)place.Longitude, (float)place.Latitude), place, dot));
        }
        _label = new TextBlock { Font = font, TextSize = 17, TextColor = Color.White };
        _tip = new Border { Content = _label, BackgroundColor = ink, Padding = new Thickness(7, 4, 7, 4) };
        canvas.Children.Add(_tip);
    }

    private const float AreaLift = 0.0001f;

    public Place? Update(GlobeOrbitCameraController orbit, InputManager input, bool overPanel)
    {
        var show = (Layers & (MapLayers.Places | MapLayers.Airports | MapLayers.Ports)) != 0 &&
            !orbit.InOverview && orbit.Target.IsHome && !_surface.Materials.ContainsKey(0);
        var showAreas = show && (Layers & MapLayers.UrbanAreas) != 0;
        _canvas.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (minZoom, mesh) in _areaMeshes)
            mesh.Update(showAreas && orbit.Zoom >= minZoom);
        if (!show) return null;

        var eye = orbit.Camera.Entity.Transform.Position - orbit.Target.Center;
        var mouse = input.MousePosition;
        var nearest = float.PositiveInfinity;
        Place? hovered = null;
        // Even collapsed children consume Stride UI depth. Keep only on-screen
        // markers attached, in draw order, with the tooltip always last.
        var index = 0;
        foreach (var (normal, place, dot) in _markers)
        {
            var attached = _canvas.Children[index] == dot;
            if ((Layers & place.Layer) == 0 || orbit.Zoom < place.Style.MinZoom || Vector3.Dot(eye, normal) <= _radius)
            {
                if (attached) _canvas.Children.RemoveAt(index);
                continue;
            }
            var point = Vector3.TransformCoordinate(orbit.Target.Center + normal * _radius, orbit.Camera.ViewProjectionMatrix);
            if (MathF.Abs(point.X) >= 1 || MathF.Abs(point.Y) >= 1)
            {
                if (attached) _canvas.Children.RemoveAt(index);
                continue;
            }
            if (!attached) _canvas.Children.Insert(index, dot);
            index++;
            var x = 0.5f + point.X / 2;
            var y = 0.5f - point.Y / 2;
            dot.SetCanvasRelativePosition(new Vector3(x, y, 0));
            var delta = new Vector2((mouse.X - x) * _canvas.ActualWidth, (mouse.Y - y) * _canvas.ActualHeight);
            var distance = delta.LengthSquared();
            var radius = Math.Max(10, place.Style.Size * 0.5f + 4);
            if (distance <= radius * radius && distance <= nearest)
            {
                nearest = distance;
                hovered = place;
            }
        }

        _tip.Visibility = Visibility.Collapsed;
        if (overPanel || input.IsMouseButtonDown(MouseButton.Right)) return null;
        if (showAreas && hovered == null && _areas.Count > 0 &&
            GlobePickScript.TryIntersectSphere(orbit.Camera.GetPickRay(mouse), orbit.Target.Center, _radius + AreaLift, out var hit))
        {
            var (lon, lat) = GeoProjection.ToLonLat(hit - orbit.Target.Center);
            foreach (var area in _areas)
            {
                if (orbit.Zoom >= area.Place.Style.MinZoom && area.Shape.EnvelopeInternal.Contains(lon, lat) &&
                    area.Shape.Covers(new NetTopologySuite.Geometries.Point(lon, lat)))
                {
                    hovered = area.Place;
                    break;
                }
            }
        }
        if (hovered == null) return null;
        _label.Text = hovered.Label;
        _tip.SetCanvasPinOrigin(new Vector3(mouse.X > 0.6f ? 1 : 0, mouse.Y > 0.1f ? 1 : 0, 0));
        _tip.SetCanvasRelativePosition(new Vector3(mouse.X, mouse.Y + (mouse.Y > 0.1f ? -0.02f : 0.02f), 0));
        _tip.Visibility = Visibility.Visible;
        return hovered;
    }

    public void Dispose()
    {
        foreach (var (_, mesh) in _areaMeshes) mesh.Dispose();
    }
}
