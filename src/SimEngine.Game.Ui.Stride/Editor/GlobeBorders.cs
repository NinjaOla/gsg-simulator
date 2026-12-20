using System.Collections.Immutable;
using NetTopologySuite.Geometries;
using SimEngine.WorldEditor;
using Stride.CommunityToolkit.Engine;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Rendering;
using Stride.Rendering.Materials;
using Stride.Rendering.Materials.ComputeColors;

namespace SimEngine.Game.Ui.Stride;

internal sealed partial class WorldEditorScene
{
    private readonly Dictionary<int, Entity> _borders = [];
    private ImmutableArray<StateShape> _outlined = [];
    private int _outlinedState = -1, _borderOpacity;

    private void ClearBorders()
    {
        foreach (var key in _borders.Keys.ToArray()) RemoveBorder(key);
        _outlined = [];
    }

    private void RemoveBorder(int key)
    {
        if (!_borders.Remove(key, out var entity)) return;
        entity.Scene = null;
        var draw = entity.Get<ModelComponent>().Model.Meshes[0].Draw;
        draw.IndexBuffer.Buffer.Dispose();
        foreach (var binding in draw.VertexBuffers) binding.Buffer.Dispose();
    }

    private void UpdateBorders(Scene scene)
    {
        var layer = _world.Display(new(LayerKind.States));
        var visible = !_flat && layer.Visible && layer.Opacity > 0;
        foreach (var entity in _borders.Values) entity.Get<ModelComponent>().Enabled = visible;
        if (!visible) return;
        var states = _world.States;
        if (states.Length < _outlined.Length || _borderOpacity != layer.Opacity) ClearBorders();
        if (_outlined == states && _outlinedState == _state) return;

        // Only replace batches containing edited geometry. Keep selection separate from the grey lines.
        const int batch = 64;
        Material? normal = null;
        for (var start = 0; start < states.Length; start += batch)
        {
            var end = Math.Min(start + batch, states.Length);
            var changed = end > _outlined.Length;
            for (var i = start; i < end && !changed; i++)
                changed = !ReferenceEquals(states[i].Shape, _outlined[i].Shape);
            if (!changed) continue;
            Replace(start, end, normal ??= LineMaterial(new(154, 173, 183)), 4.502f);
        }
        if (_outlinedState != _state || _state >= _outlined.Length || !ReferenceEquals(states[_state].Shape, _outlined[_state].Shape))
            Replace(_state, _state + 1, LineMaterial(Color.Gold), 4.503f, selected: true);
        _outlined = states;
        _outlinedState = _state;
        _borderOpacity = layer.Opacity;

        Material LineMaterial(Color color) => layer.Opacity == 100 ? _game.CreateFlatMaterial(color) :
            Material.New(_game.GraphicsDevice, new MaterialDescriptor
            {
                Attributes =
                {
                    Emissive = new MaterialEmissiveMapFeature { EmissiveMap = new ComputeColor(color) },
                    Transparency = new MaterialTransparencyBlendFeature { Alpha = new ComputeFloat(layer.Opacity / 100f) },
                },
            });

        void Replace(int start, int end, Material material, float radius, bool selected = false)
        {
            var key = selected ? -1 : start;
            RemoveBorder(key);
            var segments = new List<GeoJsonBorderLines.Segment>();
            for (var i = start; i < end; i++)
            {
                if (states[i].Shape is not { } shape) continue;
                for (var p = 0; p < shape.NumGeometries; p++)
                {
                    if (shape.GetGeometryN(p) is not Polygon polygon) continue;
                    Ring(polygon.ExteriorRing.CoordinateSequence);
                    for (var r = 0; r < polygon.NumInteriorRings; r++) Ring(polygon.GetInteriorRingN(r).CoordinateSequence);
                }
            }
            if (segments.Count == 0) return;
            var model = new Model
            {
                new MaterialInstance { Material = material },
                new Mesh { Draw = GeoJsonBorderLines.CreateLines(_game.GraphicsDevice, segments, radius) },
            };
            var entity = new Entity("Editor borders") { new ModelComponent(model) };
            scene.Entities.Add(entity);
            _borders.Add(key, entity);

            void Ring(CoordinateSequence ring)
            {
                for (var i = 1; i < ring.Count; i++)
                {
                    var x = ring.GetX(i - 1);
                    var y = ring.GetY(i - 1);
                    var dx = Math.IEEERemainder(ring.GetX(i) - x, 360);
                    var dy = ring.GetY(i) - y;
                    // Long straight chords would disappear inside the sphere.
                    var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy))));
                    for (var j = 0; j < steps; j++)
                        segments.Add(new((float)(x + dx * j / steps), (float)(y + dy * j / steps),
                            (float)(x + dx * (j + 1) / steps), (float)(y + dy * (j + 1) / steps)));
                }
            }
        }
    }
}
