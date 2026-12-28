using Stride.CommunityToolkit.Engine;
using Stride.CommunityToolkit.Rendering.Utilities;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Graphics;
using Stride.Rendering;
using System.Text.Json;

namespace SimEngine.Game.Ui.Stride;

internal static class GeoJsonBorderLines
{
    public static Entity CreateEntity(
        global::Stride.Engine.Game game,
        string geoJsonPath,
        float borderRadius,
        Color borderColor,
        int maxSegments,
        bool followSurface = false)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentException.ThrowIfNullOrWhiteSpace(geoJsonPath);

        if (!File.Exists(geoJsonPath))
        {
            throw new FileNotFoundException($"GeoJSON file not found: {geoJsonPath}", geoJsonPath);
        }

        using var stream = File.OpenRead(geoJsonPath);
        var segments = ReadSegments(stream, maxSegments);
        var model = new Model
        {
            new MaterialInstance { Material = game.CreateFlatMaterial(borderColor) },
            new Mesh { Draw = CreateLines(game.GraphicsDevice, segments, borderRadius, followSurface), MaterialIndex = 0 },
        };

        return new Entity("GeoJsonBorders")
        {
            new ModelComponent(model),
        };
    }

    internal static MeshDraw CreateLines(GraphicsDevice device, IEnumerable<Segment> segments, float borderRadius,
        bool followSurface = false)
    {
        using var meshBuilder = new MeshBuilder();
        meshBuilder.WithPrimitiveType(PrimitiveType.LineList);
        meshBuilder.WithIndexType(IndexingType.Int32);
        var positionElement = meshBuilder.WithPosition<Vector3>();

        foreach (var segment in segments)
        {
            var start = new Vector2(segment.StartLon, segment.StartLat);
            var end = new Vector2(segment.EndLon, segment.EndLat);
            if (followSurface && Math.Abs(end.X - start.X) > 180)
                end.X += end.X < start.X ? 360 : -360;
            // Keep long chords above the surface without lifting the entire outline.
            var steps = followSurface ? Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(start, end) / 0.5f)) : 1;
            for (var i = 0; i <= steps; i++)
            {
                var point = Vector2.Lerp(start, end, (float)i / steps);
                var vertex = meshBuilder.AddVertex();
                meshBuilder.SetElement(vertex, positionElement, GeoProjection.ToUnitSphere(point.X, point.Y) * borderRadius);
                meshBuilder.AddIndex(vertex);
                if (i > 0 && i < steps) meshBuilder.AddIndex(vertex);
            }
        }

        return meshBuilder.ToMeshDraw(device);
    }

    private static List<Segment> ReadSegments(Stream geoJson, int maxSegments)
    {
        using var doc = JsonDocument.Parse(geoJson);
        var root = doc.RootElement;
        var segments = new List<Segment>(Math.Min(maxSegments, 16_384));

        if (!root.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
        {
            return segments;
        }

        foreach (var feature in features.EnumerateArray())
        {
            if (segments.Count >= maxSegments)
            {
                break;
            }

            if (!feature.TryGetProperty("geometry", out var geometry) || geometry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            AppendGeometrySegments(geometry, segments, maxSegments);
        }

        return segments;
    }

    private static void AppendGeometrySegments(JsonElement geometry, List<Segment> segments, int maxSegments)
    {
        var type = geometry.TryGetProperty("type", out var typeEl) ? typeEl.GetString() : null;
        if (!geometry.TryGetProperty("coordinates", out var coordinates))
        {
            return;
        }

        switch (type)
        {
            case "Polygon":
                AppendPolygonSegments(coordinates, segments, maxSegments);
                break;
            case "MultiPolygon":
                foreach (var polygon in coordinates.EnumerateArray())
                {
                    if (segments.Count >= maxSegments)
                    {
                        break;
                    }

                    AppendPolygonSegments(polygon, segments, maxSegments);
                }
                break;
        }
    }

    private static void AppendPolygonSegments(JsonElement polygon, List<Segment> segments, int maxSegments)
    {
        foreach (var ring in polygon.EnumerateArray())
        {
            if (segments.Count >= maxSegments)
            {
                break;
            }

            var points = new List<(float Lon, float Lat)>();
            foreach (var position in ring.EnumerateArray())
            {
                if (position.ValueKind != JsonValueKind.Array || position.GetArrayLength() < 2)
                {
                    continue;
                }

                var lon = (float)position[0].GetDouble();
                var lat = (float)position[1].GetDouble();
                points.Add((lon, lat));
            }

            if (points.Count < 2)
            {
                continue;
            }

            var last = points.Count - 1;
            for (var i = 0; i < last && segments.Count < maxSegments; i++)
            {
                var start = points[i];
                var end = points[i + 1];
                segments.Add(new Segment(start.Lon, start.Lat, end.Lon, end.Lat));
            }

            var firstPoint = points[0];
            var lastPoint = points[last];
            if (segments.Count < maxSegments && !AreNear(firstPoint, lastPoint))
            {
                segments.Add(new Segment(lastPoint.Lon, lastPoint.Lat, firstPoint.Lon, firstPoint.Lat));
            }
        }
    }

    private static bool AreNear((float Lon, float Lat) a, (float Lon, float Lat) b)
    {
        return MathF.Abs(a.Lon - b.Lon) < 0.0001f && MathF.Abs(a.Lat - b.Lat) < 0.0001f;
    }

    internal readonly record struct Segment(float StartLon, float StartLat, float EndLon, float EndLat);
}





