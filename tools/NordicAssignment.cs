#:project ../src/SimEngine.Game/SimEngine.Game.csproj
#:property PublishAot=false

using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using NetTopologySuite.Algorithm.Locate;
using NetTopologySuite.Densify;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.IO;
using NetTopologySuite.Operation.Distance;
using NetTopologySuite.Operation.Overlay;
using NetTopologySuite.Operation.OverlayNG;
using SimEngine.Game.Worlds;

// From the repository root: dotnet run -c Release --file tools/NordicAssignment.cs
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var timer = Stopwatch.StartNew();
var output = args.Length switch
{
    0 => "artifacts/nordic-assignment",
    1 => args[0],
    _ => throw new ArgumentException("Expected an optional output directory.")
};
var world = WorldCatalog.Browse("src/SimEngine.Game/data").Single(w => w.WorldId == "earth-demo");
var grid = PopulationGrid.Load("tools/nordic-source/nordic.csv.gz");
if (grid.Tiles != null || grid.Year != 2021)
    throw new InvalidDataException("Expected Nordic EPSG:3035 census cells for 2021.");
var reader = new GeoJsonReader();
var physicalLand = reader.Read<Geometry>(File.ReadAllText(world.PhysicalLandPath!));
var land = new IndexedPointInAreaLocator(physicalLand);
var provinces = reader.Read<FeatureCollection>(File.ReadAllText(world.MapPath))
    .Select(f => new Province(Convert.ToUInt32(f.Attributes["province_id"], CultureInfo.InvariantCulture),
        (string)f.Attributes["name"], f.Geometry.EnvelopeInternal, new IndexedPointInAreaLocator(f.Geometry),
        DryLand(f.Geometry, physicalLand)))
    .OrderBy(p => p.Id).ToArray();
var totals = provinces.ToDictionary(p => p.Id, _ => new Tally());
var outcomes = new Dictionary<string, Tally>
{
    ["interior"] = new(), ["boundary"] = new(), ["coastal"] = new(),
    ["coastal-multiple"] = new(), ["fitted"] = new(), ["nearest-populated"] = new()
};
var loaded = timer.Elapsed;
Directory.CreateDirectory(output);
var distribution = Path.Combine(output, "nordic.csv.gz");
using (var file = File.Create(distribution))
using (var gzip = new GZipStream(file, CompressionLevel.SmallestSize))
using (var pack = new StreamWriter(gzip) { NewLine = "\n" })
using (var review = new StreamWriter(Path.Combine(output, "review.csv")))
using (var index = new StreamWriter(Path.Combine(output, "cells.csv")))
{
    pack.WriteLine($"EPSG:3035,1000,{grid.Year},assigned-v1");
    review.WriteLine("east_km,north_km,residents,longitude,latitude,reason,nearby_provinces,target_east_km,target_north_km,province_id,square_distance_km");
    index.WriteLine("east_km,north_km,residents,province_id,status,centre_candidates,dry_overlap_m2,anchor_east_km,anchor_north_km,distance_km");
    var candidates = new List<uint>();
    var placements = new List<Placement>(grid.Cells.Count);
    foreach (var ((east, north), residents) in grid.Cells.OrderBy(c => c.Key))
    {
        var (lon, lat) = PopulationGrid.CellCentre(east, north);
        var point = new Coordinate(lon, lat);
        candidates.Clear();
        var interiors = 0;
        foreach (var province in provinces)
        {
            if (!province.Bounds.Contains(point))
                continue;
            var location = province.Area.Locate(point);
            if (location == Location.Exterior)
                continue;
            candidates.Add(province.Id);
            if (location == Location.Interior)
                interiors++;
        }

        var status = land.Locate(point) == Location.Exterior ? "water"
            : candidates.Count == 0 ? "uncovered"
            : interiors > 1 ? "conflict"
            : interiors == 0 || candidates.Count > 1 ? "boundary" : "interior";
        uint? assigned = null;
        var overlaps = "";
        var nearby = "";
        var centre = new Point(east + 0.5, north + 0.5);
        var anchor = centre;
        if (status is "interior" or "boundary")
            assigned = candidates[0];
        else if (status == "water")
        {
            var bounds = new Envelope(east, east + 1, north, north + 1);
            var cell = GeometryFactory.Default.ToGeometry(bounds);
            var ranked = provinces.Where(p => p.Dry.Geometry.EnvelopeInternal.Intersects(bounds) && p.Dry.Intersects(cell))
                .Select(p => (Province: p, Part: Intersection(p.Dry.Geometry, cell)))
                .Where(p => p.Part.Area > 0)
                .OrderByDescending(p => p.Part.Area).ThenBy(p => p.Province.Id).ToArray();
            Province? destination = null;
            if (ranked.Length > 0)
            {
                destination = ranked[0].Province;
                anchor = ranked[0].Part.InteriorPoint;
                status = ranked.Length == 1 ? "coastal" : "coastal-multiple";
                overlaps = string.Join('|', ranked.Select(p => $"{p.Province.Id}:{p.Part.Area * 1_000_000:R}"));
            }
            else
            {
                var options = provinces.Where(p => p.Dry.Geometry.EnvelopeInternal.Distance(centre.EnvelopeInternal) <= 5)
                    .Select(p => (Province: p, Distance: p.Distance.Distance(centre)))
                    .Where(o => o.Distance <= 5).ToArray();
                nearby = string.Join('|', options.Select(o => o.Province.Id));
                if (options.Length > 1)
                    status = "ambiguous";
                else if (options.Length == 1)
                {
                    destination = options[0].Province;
                    // Take an interior point in a small cap just beyond the nearest shoreline.
                    var radius = Math.Min(5, options[0].Distance + 0.05);
                    var cap = Intersection(destination.Dry.Geometry, centre.Buffer(radius, 32));
                    anchor = cap.Area > 0 ? cap.InteriorPoint : Point.Empty;
                    status = "fitted";
                }
            }
            if (destination != null)
            {
                if (!anchor.IsEmpty && centre.Distance(anchor) <= 5)
                {
                    var (x, y) = PopulationGrid.Unproject(anchor.X, anchor.Y);
                    var location = new Coordinate(x, y);
                    if (land.Locate(location) == Location.Interior && destination.Area.Locate(location) == Location.Interior)
                        assigned = destination.Id;
                }
                if (assigned == null)
                    status = "invalid-anchor";
            }
        }
        placements.Add(new(east, north, residents, assigned, status, string.Join('|', candidates), overlaps, nearby,
            assigned == null ? centre.X : anchor.X, assigned == null ? centre.Y : anchor.Y));
    }

    // Freeze populated targets before the fallback. The first source in stable grid order
    // supplies the anchor if the same province has several records in a square.
    var targets = placements.Where(p => p.Province != null)
        .OrderBy(p => (int)p.X).ThenBy(p => (int)p.Y).ThenBy(p => p.Province)
        .DistinctBy(p => ((int)p.X, (int)p.Y)).ToArray();
    foreach (var source in placements)
    {
        var target = source;
        var status = source.Status;
        if (source.Province == null)
        {
            var (lon, lat) = PopulationGrid.CellCentre(source.East, source.North);
            var nearest = NearestSquare(source, targets);
            target = nearest.Target;
            status = "nearest-populated";
            review.WriteLine($"{source.East},{source.North},{source.Residents},{lon:R},{lat:R},{source.Status},{source.Nearby},{(int)target.X},{(int)target.Y},{target.Province},{nearest.Distance:R}");
        }
        var id = target.Province ?? throw new InvalidDataException("No populated destination.");
        totals[id].Add(source.Residents);
        outcomes[status].Add(source.Residents);
        var distance = double.Hypot(target.X - source.East - 0.5, target.Y - source.North - 0.5);
        var correction = distance == 0 ? "" : $",{target.X:R},{target.Y:R}";
        pack.WriteLine($"{source.East},{source.North},{source.Residents},{id}{correction}");
        index.WriteLine($"{source.East},{source.North},{source.Residents},{id},{status},{source.Candidates},{source.Overlaps},{target.X:R},{target.Y:R},{distance:R}");
    }
}

var assignedCells = totals.Values.Sum(t => t.Cells);
var assignedResidents = totals.Values.Sum(t => t.Residents);
var generated = PopulationGrid.Load(distribution);
if (generated.Assignments.Count != assignedCells || generated.Cells.Values.Sum(v => (long)v) != assignedResidents ||
    assignedCells != grid.Cells.Count || assignedResidents != grid.Cells.Values.Sum(v => (long)v))
    throw new InvalidDataException("Assignment does not reconcile to the census.");

using (var report = new StreamWriter(Path.Combine(output, "coverage.csv")))
{
    report.WriteLine("province_id,name,cells,residents");
    foreach (var province in provinces)
    {
        var tally = totals[province.Id];
        report.WriteLine($"{province.Id},\"{province.Name.Replace("\"", "\"\"")}\",{tally.Cells},{tally.Residents}");
    }
}
WriteReviewMap(output, provinces);
Console.WriteLine($"Earth Demo {grid.Year}: {provinces.Length} provinces, {totals.Values.Count(t => t.Cells > 0)} populated");
foreach (var (status, tally) in outcomes)
    Console.WriteLine($"{status}: {tally.Cells:N0} cells, {tally.Residents:N0} residents");
Console.WriteLine($"Assigned all {assignedCells:N0} cells, {assignedResidents:N0} residents");
Console.WriteLine($"Load {loaded.TotalSeconds:F2}s, total {timer.Elapsed.TotalSeconds:F2}s, peak working set {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0:F1} MiB");
Console.WriteLine($"Reports: {output}");
Console.WriteLine($"Map: {Path.GetFullPath(Path.Combine(output, "review.html"))}");

static (Placement Target, double Distance) NearestSquare(Placement source, Placement[] targets)
{
    // Integer centre-to-centre distances in EPSG:3035. Equal distances retain the first sorted square.
    Placement? best = null;
    var minimum = long.MaxValue;
    foreach (var target in targets)
    {
        long dx = (int)target.X - source.East;
        long dy = (int)target.Y - source.North;
        var squared = dx * dx + dy * dy;
        if (squared >= minimum)
            continue;
        minimum = squared;
        best = target;
    }
    return (best ?? throw new InvalidDataException("No populated land squares."), Math.Sqrt(minimum));
}

static void WriteReviewMap(string output, Province[] provinces)
{
    var shapes = provinces.Select(p => new { id = p.Id, name = p.Name, path = Outline(p.Dry.Geometry) });
    var cells = File.ReadLines(Path.Combine(output, "review.csv")).Skip(1).Select(line =>
    {
        var fields = line.Split(',');
        return new
        {
            east = int.Parse(fields[0]), north = int.Parse(fields[1]), residents = int.Parse(fields[2]),
            lon = double.Parse(fields[3]), lat = double.Parse(fields[4]), reason = fields[5],
            nearby = fields[6].Split('|', StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse),
            target = new { x = int.Parse(fields[7]) + 0.5, y = int.Parse(fields[8]) + 0.5 },
            province = uint.Parse(fields[9]), distance = double.Parse(fields[10])
        };
    }).OrderByDescending(c => c.residents);
    var bounds = new Envelope();
    foreach (var province in provinces)
        bounds.ExpandToInclude(province.Dry.Geometry.EnvelopeInternal);

    File.WriteAllText(Path.Combine(output, "review.html"), $$"""
        <!doctype html>
        <html lang="en"><meta charset="utf-8">
        <meta name="viewport" content="width=device-width,initial-scale=1">
        <title>Nordic population review · Earth Demo</title>
        <style>
        * { box-sizing:border-box }
        body { margin:0; display:grid; grid-template-columns:310px 1fr; height:100dvh; background:#102331;
          color:#edf6f6; font:15px/1.45 system-ui,sans-serif }
        aside { padding:18px; display:flex; flex-direction:column; gap:12px; min-height:0; background:#162e3b }
        h1 { font-size:21px; margin:0 }
        small,footer { color:#b3ced5; font-size:12px }
        button,select { color:inherit; background:#244352; border:1px solid #466271; border-radius:6px;
          font:inherit; padding:6px 10px; cursor:pointer }
        button:hover,button[aria-current=true] { background:#366170 }
        #list { overflow:auto; min-height:0; flex:1 }
        #list button { display:flex; width:100%; justify-content:space-between; margin-bottom:4px; font-size:13px }
        main { position:relative; min-width:0; min-height:0 }
        canvas { display:block; width:100%; height:100%; touch-action:none; cursor:grab }
        nav { position:absolute; top:14px; right:14px }
        #details { white-space:pre-line; background:#0c2330; border-radius:6px; padding:10px }
        footer { position:absolute; bottom:0; right:0; background:#102331e6; padding:5px 10px }
        a { color:inherit }
        @media(max-width:680px) {
          body { grid-template-columns:1fr; grid-template-rows:58% 42% }
          main { grid-row:1 } aside { padding:10px; gap:5px; overflow:auto } #list { min-height:90px }
        }
        </style>
        <aside>
          <h1>Nearest populated squares</h1>
          <small>EARTH DEMO · 2021 CENSUS · 1 KM GRID</small>
          <div id="summary"></div>
          <small>Within 5 km: <span style="color:#ffae57">● No province</span> · <span style="color:#72edff">● Multiple</span></small>
          <select id="filter" aria-label="Reason"><option value="">All reasons</option></select>
          <div id="details">Select a source to see its destination in green.</div>
          <small>Most residents first · EPSG:3035 east, north</small>
          <div id="list"></div>
          <small>Drag to pan · scroll to zoom · <a href="review.csv">Review CSV</a></small>
        </aside>
        <main>
          <canvas aria-label="Relocated census cells and Earth Demo provinces"></canvas>
          <nav><button id="plus" aria-label="Zoom in">+</button> <button id="minus" aria-label="Zoom out">−</button>
            <button id="reset">Overview</button></nav>
          <footer>Earth Demo: © Kartverket / Natural Earth · Relocated cells: © EU, Eurostat
            <a href="https://creativecommons.org/licenses/by/4.0/">CC BY 4.0</a>. Eurostat is not responsible for changes.</footer>
        </main>
        <script>
        const shapes = {{JsonSerializer.Serialize(shapes)}};
        const cells = {{JsonSerializer.Serialize(cells)}};
        const bounds = [{{bounds.MinX}}, {{bounds.MinY}}, {{bounds.MaxX}}, {{bounds.MaxY}}];
        for (const p of shapes) p.path = new Path2D(p.path);
        for (const c of cells) {
          c.x = c.east + .5; c.y = c.north + .5;
          bounds[0] = Math.min(bounds[0], c.x); bounds[1] = Math.min(bounds[1], c.y);
          bounds[2] = Math.max(bounds[2], c.x); bounds[3] = Math.max(bounds[3], c.y);
        }
        const el = id => document.getElementById(id);
        const canvas = document.querySelector('canvas'), ctx = canvas.getContext('2d');
        const reason = {water:'No province within 5 km', ambiguous:'Multiple provinces within 5 km'};
        const color = c => ({water:'#ffae57', ambiguous:'#72edff'}[c.reason] || '#ed9dff');
        const count = n => n.toLocaleString('en-US');
        let visible, selected, x, y, scale, minimum, w, h, drag;
        const sx = c => w/2 + (c.x-x)*scale, sy = c => h/2 - (c.y-y)*scale;
        function draw() {
          const d = devicePixelRatio;
          ctx.setTransform(d,0,0,d,0,0);
          ctx.clearRect(0,0,w,h);
          ctx.save();
          ctx.translate(w/2,h/2); ctx.scale(scale,-scale); ctx.translate(-x,-y);
          ctx.strokeStyle = '#8caca6'; ctx.lineWidth = .75/scale;
          for (const p of shapes) {
            ctx.fillStyle = selected?.nearby.includes(p.id) ? '#537961' : '#30524e';
            ctx.fill(p.path,'evenodd'); ctx.stroke(p.path);
          }
          ctx.restore();
          for (const c of visible) {
            const a = sx(c), b = sy(c);
            if (a < -scale-8 || b < -scale-8 || a > w+scale+8 || b > h+scale+8) continue;
            ctx.fillStyle = color(c); ctx.strokeStyle = '#0b1c28'; ctx.lineWidth = 1;
            ctx.beginPath();
            if (scale >= 12) ctx.rect(a-scale/2,b-scale/2,scale,scale);
            else ctx.arc(a,b,Math.min(7,2+Math.log10(c.residents)),0,2*Math.PI);
            ctx.fill(); ctx.stroke();
          }
          if (selected) {
            ctx.strokeStyle = 'white'; ctx.lineWidth = 2;
            ctx.strokeRect(sx(selected)-scale/2,sy(selected)-scale/2,scale,scale);
            const t = selected.target;
            ctx.strokeStyle = '#a0ff8c';
            ctx.beginPath(); ctx.moveTo(sx(selected),sy(selected)); ctx.lineTo(sx(t),sy(t)); ctx.stroke();
            ctx.strokeRect(sx(t)-scale/2,sy(t)-scale/2,scale,scale);
          }
          const km = [1,2,5,10,20,50,100,200,500].filter(n => n*scale <= 120).pop() || 1;
          ctx.fillStyle = 'white'; ctx.font = '13px system-ui';
          ctx.fillRect(16,46,km*scale,2); ctx.fillText(km+' km',16,39);
        }
        function overview() {
          const [west,south,east,north] = bounds;
          x = (west+east)/2; y = (south+north)/2;
          minimum = scale = .88*Math.min(w/(east-west),h/(north-south));
          draw();
        }
        function resize() {
          w = canvas.clientWidth; h = canvas.clientHeight;
          canvas.width = w*devicePixelRatio; canvas.height = h*devicePixelRatio;
          overview();
        }
        function zoom(factor,a=w/2,b=h/2) {
          const next = Math.max(minimum,Math.min(160,scale*factor));
          x += (a-w/2)*(1/scale-1/next); y -= (b-h/2)*(1/scale-1/next);
          scale = next; draw();
        }
        function select(c) {
          selected?.row.removeAttribute('aria-current');
          selected = c; c.row.setAttribute('aria-current','true'); c.row.scrollIntoView({block:'nearest'});
          x = (c.x+c.target.x)/2; y = (c.y+c.target.y)/2;
          scale = Math.min(w,h)/Math.max(12,c.distance+6);
          const names = c.nearby.map(id => `${shapes.find(p => p.id === id).name} (${id})`);
          const destination = shapes.find(p => p.id === c.province).name;
          el('details').textContent = [`${count(c.residents)} residents · ${c.east}, ${c.north}`,
            `→ ${c.target.x-.5}, ${c.target.y-.5} · ${c.distance.toFixed(2)} km`, `${destination} (${c.province})`,
            `${c.lat.toFixed(5)}° N, ${c.lon.toFixed(5)}° E`, reason[c.reason] || c.reason, ...names].join('\n');
          draw();
        }
        function filter() {
          visible = cells.filter(c => !el('filter').value || c.reason === el('filter').value);
          selected = null;
          el('details').textContent = 'Select a source to see its destination in green.';
          el('summary').textContent = `${count(visible.length)} cells · ${count(visible.reduce((n,c)=>n+c.residents,0))} residents`;
          el('list').replaceChildren(...visible.map(c => {
            const row = document.createElement('button'), label = document.createElement('span');
            label.style.color = color(c); label.textContent = `● ${c.east}, ${c.north}`;
            row.append(label,count(c.residents)); row.title = reason[c.reason] || c.reason;
            row.onclick = () => select(c); c.row = row; return row;
          }));
          el('list').scrollTop = 0; overview();
        }
        for (const key of new Set(cells.map(c => c.reason)))
          el('filter').add(new Option(reason[key] || key,key));
        el('filter').onchange = filter;
        el('plus').onclick = () => zoom(2); el('minus').onclick = () => zoom(.5);
        el('reset').onclick = overview;
        canvas.onwheel = e => { e.preventDefault(); zoom(Math.exp(-e.deltaY*.002),e.offsetX,e.offsetY); };
        canvas.onpointerdown = e => {
          canvas.setPointerCapture(e.pointerId);
          drag = {a:e.offsetX,b:e.offsetY,x,y};
        };
        canvas.onpointermove = e => {
          if (!drag) return;
          x = drag.x-(e.offsetX-drag.a)/scale; y = drag.y+(e.offsetY-drag.b)/scale; draw();
        };
        canvas.onpointercancel = () => drag = null;
        canvas.onpointerup = e => {
          if (!drag) return;
          const click = Math.hypot(e.offsetX-drag.a,e.offsetY-drag.b) < 4;
          drag = null;
          if (!click) return;
          let best, distance = Math.max(9,scale*.72);
          for (const c of visible) {
            const delta = Math.hypot(sx(c)-e.offsetX,sy(c)-e.offsetY);
            if (delta < distance) { best = c; distance = delta; }
          }
          if (best) select(best);
        };
        window.onresize = resize;
        visible = []; resize(); filter();
        </script></html>
        """);

    static string Outline(Geometry geometry)
    {
        var path = new StringBuilder();
        Append(geometry);
        return path.ToString();

        void Append(Geometry part)
        {
            if (part is GeometryCollection collection)
                foreach (var child in collection.Geometries)
                    Append(child);
            if (part is not Polygon polygon || polygon.IsEmpty)
                return;
            Ring(polygon.ExteriorRing);
            foreach (var hole in polygon.InteriorRings)
                Ring(hole);
        }

        void Ring(LineString ring)
        {
            path.Append('M');
            foreach (var point in ring.Coordinates)
                path.Append($"{point.X:F4} {point.Y:F4} ");
            path.Append('Z');
        }
    }
}

static Geometry Intersection(Geometry a, Geometry b) =>
    OverlayNGRobust.Overlay(a, b, SpatialFunction.Intersection);

static IPreparedGeometry DryLand(Geometry province, Geometry land)
{
    // Clip in the map's native coordinates, then approximate curved edges in the equal-area grid.
    // Overlay and densification can share coordinates with the geographic centre indexes.
    var dry = Densifier.Densify(Intersection(province, land), 0.01).Copy();
    dry.Apply(new ProjectToGrid());
    return PreparedGeometryFactory.Prepare(dry);
}

sealed class ProjectToGrid : ICoordinateSequenceFilter
{
    public bool Done => false;
    public bool GeometryChanged => true;

    public void Filter(CoordinateSequence sequence, int i)
    {
        var (east, north) = PopulationGrid.Project(sequence.GetX(i), sequence.GetY(i));
        sequence.SetX(i, east);
        sequence.SetY(i, north);
    }
}

sealed record Province(uint Id, string Name, Envelope Bounds, IndexedPointInAreaLocator Area, IPreparedGeometry Dry)
{
    public IndexedFacetDistance Distance { get; } = new(Dry.Geometry);
}

sealed record Placement(int East, int North, int Residents, uint? Province, string Status,
    string Candidates, string Overlaps, string Nearby, double X, double Y);

sealed class Tally
{
    public int Cells { get; private set; }
    public long Residents { get; private set; }

    public void Add(int residents)
    {
        Cells++;
        Residents += residents;
    }
}
