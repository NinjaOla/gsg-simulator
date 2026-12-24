// Live map for WeatherSim. No libraries: one canvas for the map, one for the moving streaks.
const start = await (await fetch("/api/world")).json();              // the server knows which grid it was built with
const NX = start.nx, NY = start.ny, SUB = start.sub, SX = NX * SUB, SY = NY * SUB, NONE = -32768;
const CLIMATE = new Set(["sea", "current", "ice", "height", "monsoon", "quake"]);   // slow layers: no night shade or pressure lines on top
const $ = id => document.getElementById(id);
const calm = matchMedia("(prefers-reduced-motion: reduce)").matches;

// Colour ramps: [value, colour] stops. Temperature diverges around freezing; amounts run light to dark in one hue.
const LAYERS = {
  temperature: { group: "Air", name: "Temperature", unit: "°C", ramp: [[-60, "#221a4d"], [-40, "#1d4a8f"], [-20, "#5f97cc"], [-5, "#c3d9e9"], [0, "#eeeeee"], [8, "#f3cfb1"], [18, "#e39464"], [28, "#c24f35"], [45, "#6e1722"]], ticks: [-40, -20, 0, 20, 40] },
  rain: { group: "Air", name: "Rain and snow", title: "Snow (violet) and rain (blue), mm per hour", unit: "mm/h", over: true, ramp: [[-4, "#3d2a78"], [-1, "#7a62b8"], [-0.2, "#b9abdc"], [-0.03, "#e6e0f3", 0], [0, "#ffffff", 0], [0.03, "#cfe1f1", 0], [0.3, "#86b4dd"], [1.2, "#3a7abd"], [4, "#164a8f"], [10, "#08234f"]], ticks: [-4, -1, 0, 1, 4, 10], warp: x => Math.sign(x) * Math.sqrt(Math.abs(x)) },
  pressure: { group: "Air", name: "Pressure", title: "Sea-level pressure, hPa", unit: "hPa", digits: 0, ramp: [[970, "#1d4a8f"], [990, "#6fa3d3"], [1005, "#cbdde9"], [1012, "#eeeeee"], [1020, "#f1cdb2"], [1032, "#d9805a"], [1050, "#8f2f27"]], ticks: [970, 990, 1010, 1030, 1050] },
  wind: { group: "Air", name: "Wind", title: "Wind in the lowest kilometre, m/s", unit: "m/s", ramp: [[0, "#f1f5f4"], [5, "#c0ddd6"], [10, "#7dbbb0"], [18, "#2f8a80"], [30, "#0c4a48"]], ticks: [0, 5, 10, 20, 30] },
  hurricane: { group: "Air", name: "Hurricanes", title: "Strongest wind, m/s. Dashed: where hurricanes can form", unit: "m/s", digits: 0, ramp: [[0, "#f3f5f6"], [10, "#d3e0e6"], [17, "#a9c4d4"], [25, "#f0c987"], [33, "#e08a3c"], [50, "#b8382a"], [70, "#5c1238"]], ticks: [0, 17, 33, 50, 70] },
  cloud: { group: "Air", name: "Cloud cover", unit: "%", factor: 100, digits: 0, over: true, ramp: [[0, "#8fa3b2", 0], [0.2, "#9fb0bd", 0.25], [0.6, "#d5dce1", 0.85], [1, "#ffffff", 1]], ticks: [0, 0.5, 1] },
  sun: { group: "Sun", name: "Sunlight at ground", title: "Sunlight reaching the ground, W/m²", unit: "W/m²", digits: 0, ramp: [[0, "#26323d"], [150, "#6b6138"], [400, "#b8962f"], [700, "#ecc84a"], [1050, "#fff6c9"]], ticks: [0, 250, 500, 750, 1000] },
  sea: { group: "Sea", name: "Sea temperature", unit: "°C", ramp: [[-2, "#1d4a8f"], [4, "#5f97cc"], [10, "#c3d9e9"], [14, "#eeeeee"], [19, "#f3cfb1"], [25, "#dd7f55"], [32, "#8a2424"]], ticks: [-2, 5, 14, 23, 32] },
  current: { group: "Sea", name: "Currents", title: "Surface current, m/s", unit: "m/s", digits: 2, ramp: [[0, "#eff4f3"], [0.08, "#bcdcd5"], [0.2, "#6fb3a8"], [0.4, "#23817a"], [0.8, "#083f40"]], ticks: [0, 0.2, 0.4, 0.6, 0.8] },
  ice: { group: "Land and ice", name: "Snow and sea ice", title: "Snow (mm of water) and sea ice", unit: "mm", digits: 0, over: true, ramp: [[0, "#7f8fd0", 0], [3, "#c9d0ee", 0.6], [60, "#8d97d2"], [300, "#4a4f9c"]], ticks: [0, 100, 200, 300] },
  height: { group: "Land and ice", name: "Terrain", title: "Height of the ground, m", unit: "m", digits: 0, ramp: [[0, "#dfe8d6"], [300, "#bccb9f"], [1000, "#a59a66"], [2500, "#7d5d42"], [5500, "#3c2723"]], ticks: [0, 1000, 2500, 4000, 5500] },
  quake: { group: "Below ground", name: "Quakes and tsunamis", title: "Tsunami height, m: open sea and coasts (dots)", unit: "m", over: true, digits: 1, ramp: [[0, "#ffffff", 0], [0.02, "#e3eef0", 0.5], [0.3, "#a9d0cf"], [1, "#e9c46a"], [3, "#e07b39"], [10, "#b02a2a"], [30, "#4a0d2e"]], ticks: [0, 1, 3, 10, 30], warp: Math.sqrt },
  ash: { group: "Below ground", name: "Volcanic ash", title: "Sunlight taken away by ash, %", unit: "%", digits: 0, over: true, ramp: [[0, "#8a7f78", 0], [2, "#b5aaa2", 0.5], [15, "#8a7f78"], [40, "#5a504b"], [100, "#1e1816"]], ticks: [0, 20, 40, 60, 80, 100] },
  monsoon: { group: "Findings", name: "Monsoons", over: true, ramp: [[0, "#ffffff", 0], [0.9, "#ffffff", 0], [1, "#d99a2b"], [1.9, "#d99a2b"], [2, "#a8322d"]], keys: [["#a8322d", "Monsoon: wet summer and the wind turns round"], ["#d99a2b", "Wet summer, dry winter only"]] },
};

let layer = location.hash.slice(1) in LAYERS ? location.hash.slice(1) : "temperature";
let frame = null, ground = null, coast = null, world = null, place = null, playing = true;
const view = { x: SX / 2, y: SY / 2, zoom: 1 };          // centre in subcells; zoom 1 = whole width
const map = $("map"), flow = $("flow"), g = map.getContext("2d"), fg = flow.getContext("2d");
const picture = offscreen(SX, SY), base = offscreen(SX, SY), night = offscreen(NX, NY);

function offscreen(w, h) { const c = document.createElement("canvas"); c.width = w; c.height = h; return c; }
const rgb = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16));

// ---- colour lookup ----
const luts = {};
function lut(name) {
  if (luts[name]) return luts[name];
  const { ramp, warp = x => x } = LAYERS[name], n = 1024, lo = warp(ramp[0][0]), hi = warp(ramp.at(-1)[0]), out = new Uint8Array(n * 4);
  for (let k = 0; k < n; k++) {
    const v = lo + (hi - lo) * k / (n - 1);
    let i = 0; while (i < ramp.length - 2 && v > warp(ramp[i + 1][0])) i++;
    const a = ramp[i], b = ramp[i + 1], t = Math.min(1, Math.max(0, (v - warp(a[0])) / (warp(b[0]) - warp(a[0])))), p = rgb(a[1]), q = rgb(b[1]);
    for (let c = 0; c < 3; c++) out[k * 4 + c] = p[c] + (q[c] - p[c]) * t;
    out[k * 4 + 3] = 255 * ((a[2] ?? 1) + ((b[2] ?? 1) - (a[2] ?? 1)) * t);
  }
  return luts[name] = { out, at: v => 4 * Math.max(0, Math.min(n - 1, Math.round((warp(v) - lo) / (hi - lo) * (n - 1)))) };
}

function drawLegend() {
  const L = LAYERS[layer], ticks = $("ticks");
  $("legendTitle").textContent = L.title ?? `${L.name}${L.unit ? ", " + L.unit : ""}`;
  $("ramp").style.display = L.keys ? "none" : "block";
  ticks.className = L.keys ? "keys" : "";
  if (L.keys) { ticks.innerHTML = L.keys.map(([c, t]) => `<div style="--key:${c}">${t}</div>`).join("") + (frame && frame.head.climateDays < 330 ? "<p>Needs a year of weather first.</p>" : ""); return; }
  const c = $("ramp").getContext("2d"), { out } = lut(layer), img = c.createImageData(260, 10);
  for (let x = 0; x < 260; x++) for (let y = 0; y < 10; y++) { const k = Math.round(x / 259 * 1023) * 4, o = (y * 260 + x) * 4, a = out[k + 3] / 255; for (let i = 0; i < 3; i++) img.data[o + i] = out[k + i] * a + 235 * (1 - a); img.data[o + 3] = 255; }
  c.putImageData(img, 0, 0);
  const w = L.warp ?? (x => x), lo = w(L.ramp[0][0]), hi = w(L.ramp.at(-1)[0]);
  ticks.innerHTML = L.ticks.map(t => `<span style="left:${Math.min(100, Math.max(0, (w(t) - lo) / (hi - lo) * 100))}%">${L.factor ? t * L.factor : Math.abs(t)
    * (t < 0 && layer !== "rain" ? -1 : 1)}</span>`).join("");
}

// ---- data ----
async function fetchFrame() {
  const buf = await (await fetch(`/api/frame?layer=${layer}`)).arrayBuffer();
  const n = new DataView(buf).getInt32(0, true), head = JSON.parse(new TextDecoder().decode(new Uint8Array(buf, 4, n)));
  if (head.layer !== layer) return;
  const all = new Int16Array(buf, 4 + n), s = SX * SY, c = NX * NY;
  frame = { head, data: all.subarray(0, s), slp: all.subarray(s, s + c), e: all.subarray(s + c, s + 2 * c), n: all.subarray(s + 2 * c, s + 3 * c) };
  paint();
}

function paint() {
  const { data, head } = frame, table = lut(layer), over = LAYERS[layer].over, c = picture.getContext("2d"), img = c.createImageData(SX, SY), px = img.data;
  for (let y = 0; y < SY; y++) {
    const o0 = (SY - 1 - y) * SX;
    for (let x = 0; x < SX; x++) {
      const v = data[y * SX + x], o = (o0 + x) * 4;
      if (v === NONE) continue;
      const k = table.at(v / head.scale);
      px[o] = table.out[k]; px[o + 1] = table.out[k + 1]; px[o + 2] = table.out[k + 2]; px[o + 3] = table.out[k + 3];
    }
  }
  c.putImageData(img, 0, 0);
  paintNight(head);
  const t = new Date(head.time);
  $("date").textContent = t.toLocaleDateString("en-GB", { day: "numeric", month: "long", year: "numeric", timeZone: "UTC" });
  $("time").textContent = t.toLocaleTimeString("en-GB", { hour: "2-digit", minute: "2-digit", timeZone: "UTC" }) + " UTC";
  $("global").textContent = `World average ${head.meanTemperature.toFixed(1)} °C, ${head.meanRain.toFixed(1)} mm/day`;
  render();
}

function paintNight(head) {
  const t = new Date(head.time), hour = t.getUTCHours() + t.getUTCMinutes() / 60 - 0.5, d = head.declination * Math.PI / 180;
  const c = night.getContext("2d"), img = c.createImageData(NX, NY);
  for (let j = 0; j < NY; j++) {
    const lat = (90 - (j + .5) * 180 / NY) * Math.PI / 180;
    for (let i = 0; i < NX; i++) {
      const h = (hour - 12) / 24 * 2 * Math.PI + (-180 + (i + .5) * 360 / NX) * Math.PI / 180;
      const s = Math.sin(lat) * Math.sin(d) + Math.cos(lat) * Math.cos(d) * Math.cos(h), o = (j * NX + i) * 4;
      img.data[o] = 12; img.data[o + 1] = 24; img.data[o + 2] = 48; img.data[o + 3] = 85 * Math.min(1, Math.max(0, (0.06 - s) / 0.22));
    }
  }
  c.putImageData(img, 0, 0);
}

function buildGround(bytes) {
  ground = bytes;
  const c = base.getContext("2d"), img = c.createImageData(SX, SY), path = new Path2D();
  const at = (x, y) => y < 0 || y >= SY ? 0 : bytes[y * SX + (x + SX) % SX];
  for (let y = 0; y < SY; y++) for (let x = 0; x < SX; x++) {
    const land = at(x, y), o = ((SY - 1 - y) * SX + x) * 4, col = land ? [244, 246, 242] : [205, 220, 230];
    img.data[o] = col[0]; img.data[o + 1] = col[1]; img.data[o + 2] = col[2]; img.data[o + 3] = 255;
    const Y = SY - y;
    if (x < SX - 1 && land !== at(x + 1, y)) { path.moveTo(x + 1, Y); path.lineTo(x + 1, Y - 1); }
    if (land !== at(x, y + 1)) { path.moveTo(x, Y - 1); path.lineTo(x + 1, Y - 1); }
  }
  c.putImageData(img, 0, 0); coast = path;
}

// ---- map drawing ----
const scale = () => map.width / SX * view.zoom;
function clampView() {
  const s = scale(), half = map.height / 2 / s;
  view.x = ((view.x % SX) + SX) % SX;
  view.y = SY <= 2 * half ? SY / 2 : Math.min(SY - half, Math.max(half, view.y));
}
function eachCopy(ctx, draw) {
  const s = scale(), left = map.width / 2 - view.x * s, top = map.height / 2 - view.y * s;
  for (const k of [-1, 0, 1]) { const x = left + k * SX * s; if (x < map.width && x + SX * s > 0) { ctx.save(); ctx.translate(x, top); ctx.scale(s, s); draw(s); ctx.restore(); } }
}

function render() {
  if (!frame || !coast) return;
  clampView();
  g.setTransform(1, 0, 0, 1, 0, 0); g.fillStyle = "#d5e1e8"; g.fillRect(0, 0, map.width, map.height);
  const cells = $("showCells").checked, iso = $("showIso").checked && !CLIMATE.has(layer) ? isobars() : null, dpr = devicePixelRatio || 1;
  eachCopy(g, s => {
    g.imageSmoothingEnabled = !cells; g.imageSmoothingQuality = "high";
    g.drawImage(base, 0, 0); g.drawImage(picture, 0, 0);
    if ($("showNight").checked && layer !== "sun" && !CLIMATE.has(layer)) { g.imageSmoothingEnabled = true; g.drawImage(night, 0, 0, SX, SY); }
    g.lineWidth = 1 * dpr / s; g.strokeStyle = "#14293dc0"; g.stroke(coast);
    if (cells && s * SUB > 9) {
      g.beginPath(); for (let x = 0; x <= SX; x += SUB) { g.moveTo(x, 0); g.lineTo(x, SY); } for (let y = 0; y <= SY; y += SUB) { g.moveTo(0, y); g.lineTo(SX, y); }
      g.lineWidth = .6 / s; g.strokeStyle = "#14293d70"; g.stroke();
    }
    if (iso) {
      g.lineWidth = 1.1 * dpr / s; g.strokeStyle = "#14293d99"; g.stroke(iso.lines);
      g.scale(1 / s, 1 / s);                             // letters in screen pixels, so they stay crisp
      g.textAlign = "center"; g.textBaseline = "middle"; g.lineJoin = "round"; g.lineWidth = 4 * dpr;
      g.font = `600 ${18 * dpr}px Seravek, "Gill Sans Nova", Ubuntu, Calibri, sans-serif`;
      for (const c of iso.centres) {
        g.strokeStyle = "#ffffffe0"; g.fillStyle = c.high ? "#1f5fa8" : "#b8382a";
        g.strokeText(c.high ? "H" : "L", c.x * s, c.y * s); g.fillText(c.high ? "H" : "L", c.x * s, c.y * s);
      }
      g.scale(s, s);
    }
    drawStorms(s, dpr); drawBelow(s, dpr);
    if (place) { g.lineWidth = 2 * dpr / s; g.strokeStyle = "#b8382a"; g.strokeRect(place.i * SUB, SY - (place.j + 1) * SUB, SUB, SUB); }
  });
}

// Hurricanes: the seas they can form in, where they have been, and the eye. A number is the category; TS is a tropical storm.
function drawStorms(s, dpr) {
  const X = lon => (lon + 180) / 360 * SX, Y = lat => SY - (lat + 90) / 180 * SY;
  if (layer === "hurricane") {
    g.lineWidth = 1.2 * dpr / s; g.strokeStyle = "#14293da0"; g.setLineDash([5 * dpr / s, 4 * dpr / s]);
    for (const b of world.basins) for (const turn of b.east > 180 ? [0, -360] : [0]) {
      g.save(); g.beginPath(); g.rect(0, 0, SX, SY); g.clip(); g.strokeRect(X(b.west + turn), Y(b.north), X(b.east) - X(b.west), Y(b.south) - Y(b.north)); g.restore();
    }
    g.setLineDash([]);
  }
  if (CLIMATE.has(layer)) return;
  for (const h of frame.head.storms ?? []) {
    g.beginPath(); let last = null;
    for (const [lon, lat] of [...h.track, [h.lon, h.lat]]) { if (last === null || Math.abs(lon - last) > 180) g.moveTo(X(lon), Y(lat)); else g.lineTo(X(lon), Y(lat)); last = lon; }
    g.lineWidth = 2 * dpr / s; g.strokeStyle = "#5c1238"; g.stroke();
    const r = 9 * dpr / s, x = X(h.lon), y = Y(h.lat);
    g.beginPath(); g.arc(x, y, r, 0, 7); g.fillStyle = h.category > 0 ? "#b8382a" : "#5c7285"; g.fill(); g.strokeStyle = "#fff"; g.lineWidth = 1.5 * dpr / s; g.stroke();
    g.save(); g.scale(1 / s, 1 / s); g.fillStyle = "#fff"; g.textAlign = "center"; g.textBaseline = "middle"; g.font = `600 ${10 * dpr}px Ubuntu, Calibri, sans-serif`; g.fillText(h.category > 0 ? h.category : "TS", x * s, y * s); g.restore();
  }
}
// Quakes: plate edges (red = ring of fire), volcanoes (triangles), quakes of the last 30 days (rings), and a tsunami's coasts and first wave.
let plates = null; const edgePaths = {};
fetch("/api/plates").then(r => r.json()).then(p => {
  plates = p;
  for (const k of ["ring", "other"]) edgePaths[k] = new Path2D();
  for (const [a, o, b, u, , z] of p.edges) { if (Math.abs(o - u) > 180) continue; const e = edgePaths[p.zones[z]?.ring ? "ring" : "other"]; e.moveTo(lonX(o), latY(a)); e.lineTo(lonX(u), latY(b)); }
  render(); buildSetOff();
});
const lonX = lon => (lon + 180) / 360 * SX, latY = lat => SY - (lat + 90) / 180 * SY;
function triangle(x, y, r) { g.beginPath(); g.moveTo(x, y - r); g.lineTo(x + r, y + r * .8); g.lineTo(x - r, y + r * .8); g.closePath(); }
function drawBelow(s, dpr) {
  if (layer !== "quake" && layer !== "ash") return;
  const px = dpr / s;
  if (layer === "quake") {
    if (plates) {
      g.lineWidth = 1.6 * px; g.strokeStyle = "#7d8b96"; g.stroke(edgePaths.other); g.strokeStyle = "#c2412f"; g.stroke(edgePaths.ring);
      g.fillStyle = "#5a504b"; for (const [, lat, lon] of plates.volcanoes) { triangle(lonX(lon), latY(lat), 2.6 * px); g.fill(); }
    }
    const t = lut("quake"), dot = Math.max(1, 1.8 * px);
    for (const [x, y, cm, h] of [...frame.head.coasts].sort((a, b) => a[2] - b[2])) {
      const k = t.at(cm / 100), r = cm >= 100 ? dot : dot * .6; g.fillStyle = `rgba(${t.out[k]},${t.out[k + 1]},${t.out[k + 2]},${h < -1 ? .45 : 1})`; g.fillRect(x + .5 - r, SY - y - .5 - r, 2 * r, 2 * r);
    }
    g.fillStyle = "#14293d"; const f = frame.head.front, w = Math.max(.5, .7 * px); for (let i = 0; i < f.length; i += 2) g.fillRect(f[i] + .5 - w, SY - f[i + 1] - .5 - w, 2 * w, 2 * w);
    for (const q of frame.head.quakes) {
      g.beginPath(); g.arc(lonX(q.lon), latY(q.lat), (2 + Math.max(0, q.size - 5) * 3) * px, 0, 7); g.lineWidth = (q.hours < 24 ? 2.4 : 1.2) * px; g.strokeStyle = q.hours < 24 ? "#b8382a" : "#14293da0"; g.stroke();
    }
  }
  for (const e of frame.head.eruptions) { triangle(lonX(e.lon), latY(e.lat), (3 + e.size * 1.2) * px); g.fillStyle = e.blowing ? "#e0531f" : "#7a4b3a"; g.fill(); g.strokeStyle = "#fff"; g.lineWidth = px; g.stroke(); }
}
const ago = h => h < 1 ? "just now" : h < 48 ? `${h} h ago` : `${Math.round(h / 24)} days ago`;
function belowAt(p) {
  if (layer !== "quake" && layer !== "ash") return null;
  const near = Math.max(.6, 4 / view.zoom), far = (lat, lon) => { const d = Math.abs(lon - p.lon); return Math.hypot(Math.min(d, 360 - d) * Math.cos(p.lat * Math.PI / 180), lat - p.lat); };
  const best = (list, at) => list.map(x => [far(...at(x)), x]).filter(x => x[0] < near).sort((a, b) => a[0] - b[0])[0]?.[1];
  const e = best(frame.head.eruptions, x => [x.lat, x.lon]); if (e) return `${e.name}: eruption of size ${e.size}, ${ago(e.hours)}`;
  if (layer === "ash") return null;
  const q = best(frame.head.quakes, x => [x.lat, x.lon]); if (q) return `Magnitude ${q.size.toFixed(1)}, ${q.depth.toFixed(0)} km deep, ${ago(q.hours)}${q.tsunami ? ", with a tsunami" : ""}`;
  const c = best(frame.head.coasts, x => [x[1] / SY * 180 - 90, x[0] / SX * 360 - 180]); if (c) return `Tsunami ${(c[2] / 100).toFixed(1)} m, ${c[3] < 0 ? "has arrived" : c[3] < 1 ? "within the hour" : `in ${c[3]} h`}`;
  if (!plates) return null;
  const v = best(plates.volcanoes, x => [x[1], x[2]]), z = plates.zones[v ? v[3] : best(plates.edges, x => [x[0], x[1]])?.[5]];
  const chance = z && `${z.name}: ${z.quake}% a day for a quake of 6+, ${z.eruption}% for an eruption`;
  return v ? `${v[0]}. ${chance}` : chance ?? null;
}
const stormAt = p => (frame?.head.storms ?? []).find(h => { const d = Math.abs(h.lon - p.lon); return Math.hypot(Math.min(d, 360 - d) * Math.cos(p.lat * Math.PI / 180), h.lat - p.lat) < Math.max(1, 5 / view.zoom); });

function isobars() {
  // light smoothing, then marching squares every 5 hPa
  const p = new Float32Array(NX * NY), raw = frame.slp;
  for (let j = 0; j < NY; j++) for (let i = 0; i < NX; i++) {
    const a = Math.max(0, j - 1) * NX, b = j * NX, c = Math.min(NY - 1, j + 1) * NX, l = (i + NX - 1) % NX, r = (i + 1) % NX;
    p[b + i] = (4 * raw[b + i] + 2 * (raw[b + l] + raw[b + r] + raw[a + i] + raw[c + i]) + raw[a + l] + raw[a + r] + raw[c + l] + raw[c + r]) / 160;
  }
  const lines = new Path2D(), X = i => (i + .5) * SUB, Y = j => SY - (j + .5) * SUB;
  for (let j = 4; j < NY - 5; j++) for (let i = 0; i < NX; i++) {
    const r = (i + 1) % NX, a = p[j * NX + i], b = p[j * NX + r], c = p[(j + 1) * NX + r], d = p[(j + 1) * NX + i];
    const lo = Math.min(a, b, c, d), hi = Math.max(a, b, c, d);
    for (let v = Math.ceil(lo / 5) * 5; v <= hi; v += 5) {
      const q = [], cut = (m, n, x0, y0, x1, y1) => { if (m < v !== n < v) { const t = (v - m) / (n - m); q.push(X(x0 + (x1 - x0) * t), Y(y0 + (y1 - y0) * t)); } };
      cut(a, b, i, j, i + 1, j); cut(b, c, i + 1, j, i + 1, j + 1); cut(d, c, i, j + 1, i + 1, j + 1); cut(a, d, i, j, i, j + 1);
      for (let k = 0; k + 3 < q.length; k += 4) { lines.moveTo(q[k], q[k + 1]); lines.lineTo(q[k + 2], q[k + 3]); }
    }
  }
  const centres = [], R = 7;
  for (let j = 12; j < NY - 12; j++) for (let i = 0; i < NX; i++) {
    const v = p[j * NX + i]; let top = true, low = true, sum = 0;
    for (let y = -R; y <= R && (top || low); y++) for (let x = -R; x <= R; x++) { const w = p[(j + y) * NX + (i + x + NX) % NX]; sum += w; if (w > v) top = false; if (w < v) low = false; }
    if ((top || low) && Math.abs(v - sum / (2 * R + 1) ** 2) > 4 && !centres.some(c => Math.hypot(c.x - X(i), c.y - Y(j)) < 5 * SUB)) centres.push({ x: X(i), y: Y(j), high: top });
  }
  return { lines, centres };
}

// ---- moving streaks ----
const bits = Array.from({ length: 2600 }, () => ({ x: 0, y: 0, age: 1e9 }));
function flowAt(x, y) {
  const i = x / SUB - .5, j = y / SUB - .5, i0 = Math.floor(i), j0 = Math.min(NY - 2, Math.max(0, Math.floor(j))), a = i - i0, b = Math.min(1, Math.max(0, j - j0));
  const l = (i0 + NX) % NX, r = (l + 1) % NX, mix = f => (f[j0 * NX + l] * (1 - a) + f[j0 * NX + r] * a) * (1 - b) + (f[(j0 + 1) * NX + l] * (1 - a) + f[(j0 + 1) * NX + r] * a) * b;
  return [mix(frame.e), mix(frame.n)];
}
function animate() {
  requestAnimationFrame(animate);
  if (!frame || !$("showFlow").checked || document.hidden) return;
  const s = scale(), dpr = devicePixelRatio || 1, sea = frame.head.flow === "sea", speed = (sea ? 0.0040 : 0.00055) / Math.sqrt(view.zoom);
  fg.setTransform(1, 0, 0, 1, 0, 0); fg.globalCompositeOperation = "destination-in"; fg.fillStyle = "rgba(0,0,0,.93)"; fg.fillRect(0, 0, flow.width, flow.height); fg.globalCompositeOperation = "source-over";
  fg.strokeStyle = layer === "sun" ? "#ffffffb0" : "#14293db0"; fg.lineWidth = 1.1 * dpr; fg.beginPath();
  const w = Math.min(SX, map.width / s), h = Math.min(SY, map.height / s);
  for (const b of bits) {
    if (b.age++ > 90) { b.x = view.x + (Math.random() - .5) * w; b.y = SY - view.y + (Math.random() - .5) * h; b.age = Math.random() * 60; continue; }
    if (b.y < 6 || b.y > SY - 6) { b.age = 1e9; continue; }
    const wx = ((b.x % SX) + SX) % SX, [e, n] = flowAt(wx, b.y);
    if (sea && (ground[Math.floor(b.y) * SX + Math.floor(wx)] || !e && !n)) { b.age = 1e9; continue; }
    const c = Math.max(.25, Math.cos((b.y / SY - .5) * Math.PI)), x = b.x + e * speed / c, y = b.y + n * speed;
    fg.moveTo((b.x - view.x) * s + flow.width / 2, (SY - b.y - view.y) * s + flow.height / 2); fg.lineTo((x - view.x) * s + flow.width / 2, (SY - y - view.y) * s + flow.height / 2);
    b.x = x; b.y = y;
  }
  fg.stroke();
}
function stillArrows() {        // shown instead of streaks when the system asks for reduced motion
  if (!frame) return; fg.clearRect(0, 0, flow.width, flow.height); if (!$("showFlow").checked) return;
  const s = scale(), k = frame.head.flow === "sea" ? 0.05 : 0.012; fg.strokeStyle = "#14293db0"; fg.lineWidth = 1.2; fg.beginPath();
  for (let py = 14; py < flow.height; py += 28) for (let px = 14; px < flow.width; px += 28) {
    const x = ((view.x + (px - flow.width / 2) / s) % SX + SX) % SX, y = SY - view.y - (py - flow.height / 2) / s; if (y < 4 || y > SY - 4) continue;
    const [e, n] = flowAt(x, y), len = Math.hypot(e, n), f = Math.min(12, len * k) / (len || 1), dx = e * f, dy = -n * f;
    fg.moveTo(px - dx, py - dy); fg.lineTo(px + dx, py + dy); fg.lineTo(px + dx * .4 - dy * .4, py + dy * .4 + dx * .4);
  }
  fg.stroke();
}

// ---- pointing, zooming, choosing ----
function toMap(ev) {
  const r = map.getBoundingClientRect(), k = map.width / r.width, s = scale();
  const x = ((view.x + ((ev.clientX - r.left) * k - map.width / 2) / s) % SX + SX) % SX, y = SY - (view.y + ((ev.clientY - r.top) * k - map.height / 2) / s);
  return y < 0 || y >= SY ? null : { x, y, lat: y / SY * 180 - 90, lon: x / SX * 360 - 180 };
}
const degrees = (v, pos, neg) => `${Math.abs(v).toFixed(0)}° ${v >= 0 ? pos : neg}`;
let drag = null;
map.addEventListener("pointerdown", ev => { drag = { x: ev.clientX, y: ev.clientY, vx: view.x, vy: view.y, moved: false }; map.setPointerCapture(ev.pointerId); });
map.addEventListener("pointermove", ev => {
  if (drag) {
    const k = (devicePixelRatio || 1) / scale(), dx = ev.clientX - drag.x, dy = ev.clientY - drag.y;
    if (Math.abs(dx) + Math.abs(dy) > 4) drag.moved = true;
    if (drag.moved) { view.x = drag.vx - dx * k; view.y = drag.vy - dy * k; fg.clearRect(0, 0, flow.width, flow.height); render(); }
  }
  const p = toMap(ev), tip = $("tip"); if (!p || !frame) { tip.style.opacity = 0; return; }
  const v = frame.data[Math.floor(p.y) * SX + Math.floor(p.x)], L = LAYERS[layer], n = v / frame.head.scale;
  let text = v === NONE ? "Land" : layer === "monsoon" ? ["No monsoon", "Wet summer, dry winter", "Monsoon"][n] : layer === "rain" ? (n === 0 ? "Dry" : `${Math.abs(n).toFixed(2)} mm/h ${n < 0 ? "snow" : "rain"}`) : `${(n * (L.factor ?? 1)).toFixed(L.digits ?? 1)} ${L.unit}`;
  if (layer === "height" && v === NONE) text = "Sea";
  const h = CLIMATE.has(layer) ? null : stormAt(p);
  if (h) text = `${h.name}: ${h.category > 0 ? "hurricane, category " + h.category : "tropical storm"}, ${h.wind.toFixed(0)} m/s, ${h.pressure.toFixed(0)} hPa, ${h.days.toFixed(0)} days old. ${text}`;
  const below = belowAt(p);
  if (below) text = below; else if (layer === "quake" && n < .02) text = "No tsunami"; else if (layer === "quake") text = `Tsunami ${n < .1 ? n.toFixed(2) : n.toFixed(1)} m in open water`;
  tip.textContent = `${text} at ${degrees(p.lat, "N", "S")}, ${degrees(p.lon, "E", "W")}`;
  const r = $("stage").getBoundingClientRect(), x = ev.clientX - r.left, y = ev.clientY - r.top;
  tip.style.left = Math.min(x + 14, r.width - tip.offsetWidth - 6) + "px"; tip.style.top = Math.max(6, y - 32) + "px"; tip.style.opacity = 1;
});
map.addEventListener("pointerup", ev => { if (drag && !drag.moved) { const p = toMap(ev); if (p) choose(p.lat, p.lon); } drag = null; });
map.addEventListener("pointerleave", () => $("tip").style.opacity = 0);
map.addEventListener("wheel", ev => { ev.preventDefault(); const p = toMap(ev); zoomBy(Math.exp(-ev.deltaY * .0015), p); }, { passive: false });
map.addEventListener("keydown", ev => {
  const s = 30 / view.zoom, move = { ArrowLeft: [-s, 0], ArrowRight: [s, 0], ArrowUp: [0, -s], ArrowDown: [0, s] }[ev.key];
  if (move) { view.x += move[0]; view.y += move[1]; } else if (ev.key === "+") zoomBy(1.4); else if (ev.key === "-") zoomBy(1 / 1.4); else return;
  ev.preventDefault(); fg.clearRect(0, 0, flow.width, flow.height); render();
});
function zoomBy(f, p) {
  const old = view.zoom; view.zoom = Math.min(24, Math.max(1, old * f));
  if (p) { const k = 1 - old / view.zoom; let dx = p.x - view.x; if (dx > SX / 2) dx -= SX; if (dx < -SX / 2) dx += SX; view.x += dx * k; view.y += (SY - p.y - view.y) * k; }
  fg.clearRect(0, 0, flow.width, flow.height); render();
}

async function choose(lat, lon) {
  place = { i: Math.min(NX - 1, Math.floor((lon + 180) / 360 * NX)), j: Math.min(NY - 1, Math.floor((lat + 90) / 180 * NY)), lat, lon };
  render(); showSpot(); showAhead(); await showPlace();
}
const compass = (e, n) => ["north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west"][Math.round(((Math.atan2(-e, -n) * 180 / Math.PI + 360) % 360) / 45) % 8];
async function showPlace() {
  if (!place) { $("place").innerHTML = `<h2>Pick a place</h2><p>Click the map to see one of the ${(NX * NY).toLocaleString("en")} cells: its weather now, its subcells, and its last twelve months.</p>`; return; }
  const c = await (await fetch(`/api/cell?lat=${place.lat}&lon=${place.lon}`)).json(), f = (v, d = 1) => v.toFixed(d);
  const wind = Math.hypot(c.windE, c.windN), cur = Math.hypot(c.currentE, c.currentN), sum = c.monthlyRain.reduce((a, b) => a + b, 0) * 365 / 12;
  const rows = [["Air", `${f(c.airT)} °C`], [c.land ? "Ground" : "Sea surface", `${f(c.land ? c.groundT : c.seaT)} °C`], ["Wind", `${f(wind)} m/s from the ${compass(c.windE, c.windN)}`], ["Pressure", `${f(c.pressure, 0)} hPa`],
    ["Rain and snow", `${f(c.rain + c.snow, 2)} mm/h`], ["Humidity", `${f(c.humidity * 100, 0)}%`], ["Cloud", `${f(c.cloud * 100, 0)}%`], ["Sunlight", `${f(c.sun, 0)} W/m²`], ["Day length", `${Math.floor(c.dayLength)} h ${Math.floor(c.dayLength % 1 * 60)} min`]];
  if (c.tsunami > 0) rows.unshift(["Tsunami", `${f(c.tsunami)} m ${c.tsunamiHours > 1 ? `in ${f(c.tsunamiHours, 0)} h` : c.tsunamiHours > 0 ? "within the hour" : "has arrived"}`]);
  if (c.ash > .01) rows.push(["Volcanic ash", `${f(100 * (1 - Math.exp(-.35 * c.ash)), 0)}% of the sun`]);
  if (cur > .001) rows.push(["Current", `${f(cur, 2)} m/s toward the ${compass(-c.currentE, -c.currentN)}`]);
  const tiles = c.tiles.length === 16 ? `<h3>Subcells</h3><p>Height and air temperature, about 50 km each.</p><div class="tiles">${[3, 2, 1, 0].flatMap(y => [0, 1, 2, 3].map(x => c.tiles[y * 4 + x])).map(t => `<div class="${t.land ? "land" : ""}">${f(t.airT, 0)}°<br><small>${t.land ? f(t.height, 0) + " m" : "sea"}</small></div>`).join("")}</div>` : "";
  $("place").innerHTML = `<h2>${degrees(c.lat, "N", "S")}, ${degrees(c.lon, "E", "W")}</h2><p>${c.land ? "Land" : "Ocean"} cell ${c.index}${c.range ? ", " + c.range : ""}${c.land ? `, ${f(c.height, 0)} m` : ""}</p>
    <dl>${rows.map(([a, b]) => `<dt>${a}</dt><dd>${b}</dd>`).join("")}</dl>${tiles}
    <h3>Rain by month</h3><p>${c.monthlyT.some(x => x < -200) ? "Still recording the first year." : f(sum, 0) + " mm in the last twelve months."}${c.monsoon === 2 ? ` Monsoon: the wind turns ${f(c.windTurn, 0)}° between January and July.` : ""}</p>${bars(c.monthlyRain, "mm/day")}
    <h3>Temperature by month</h3>${line(c.monthlyT, "°C")}`;
}
const M = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
const hits = (v, unit) => v.map((x, i) => `<rect class="hit" x="${28 + i * 21}" y="0" width="21" height="78"><title>${M[i]}: ${x.toFixed(1)} ${unit}</title></rect>`).join("") + v.map((_, i) => `<text x="${38.5 + i * 21}" y="90" text-anchor="middle">${M[i][0]}</text>`).join("");
function bars(v, unit) {
  const top = Math.max(2, ...v), y = x => 76 - x / top * 64;
  return `<svg class="chart" viewBox="0 0 282 92" role="img" aria-label="Rain by month, ${unit}"><line x1="28" x2="280" y1="76.5" y2="76.5" stroke="#c3ced6"/><text x="24" y="16" text-anchor="end">${top.toFixed(0)}</text><text x="24" y="79" text-anchor="end">0</text>
    ${v.map((x, i) => { const h = Math.max(0, 76 - y(x)), r = Math.min(3, h); return `<path d="M${31 + i * 21} 76v${-(h - r)}q0 ${-r} ${r} ${-r}h${15 - 2 * r}q${r} 0 ${r} ${r}v${h - r}z" fill="#3a7abd"/>`; }).join("")}${hits(v, unit)}</svg>`;
}
function line(v, unit) {
  if (v.some(x => x < -200)) return `<p>Shown once every month has been simulated.</p>`;
  const lo = Math.min(...v), hi = Math.max(...v), span = Math.max(4, hi - lo), y = x => 70 - (x - lo) / span * 56, pts = v.map((x, i) => `${38.5 + i * 21},${y(x).toFixed(1)}`);
  return `<svg class="chart" viewBox="0 0 282 92" role="img" aria-label="Temperature by month, ${unit}"><text x="24" y="${y(hi) + 4}" text-anchor="end">${hi.toFixed(0)}°</text>${hi - lo > 2 ? `<text x="24" y="${y(lo) + 4}" text-anchor="end">${lo.toFixed(0)}°</text>` : ""}
    <polyline points="${pts.join(" ")}" fill="none" stroke="#c24f35" stroke-width="2" stroke-linejoin="round"/>${hits(v, unit)}</svg>`;
}

// ---- controls ----
function buildLayers() {
  let group = ""; $("layers").innerHTML = Object.entries(LAYERS).map(([k, L]) => (L.group !== group ? `<h2>${group = L.group}</h2>` : "") + `<button data-layer="${k}" aria-pressed="${k === layer}">${L.name}</button>`).join("");
}
$("layers").addEventListener("click", ev => {
  const k = ev.target.dataset?.layer; if (k) pick(k);
});
function pick(k) {
  layer = k; location.hash = k; buildLayers(); for (const id of ["showIso", "showNight"]) $(id).disabled = CLIMATE.has(k); drawLegend(); fg.clearRect(0, 0, flow.width, flow.height); fetchFrame();
}
const post = (url, body) => fetch(url, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body ?? {}) });
const run = (step = 0) => post("/api/run", { playing, hoursPerSecond: +$("speed").value, step });
$("play").onclick = () => { playing = !playing; $("play").textContent = playing ? "Pause" : "Play"; run(); };
$("step").onclick = async () => { playing = false; $("play").textContent = "Play"; await run(1); setTimeout(refresh, 120); };
$("speed").onchange = () => run();
for (const id of ["showIso", "showNight", "showCells"]) $(id).onchange = render;
$("showFlow").onchange = () => { fg.clearRect(0, 0, flow.width, flow.height); if (calm) stillArrows(); };

function buildWhatIf() {
  const w = world, down = w.ranges.filter(r => !r.enabled);
  $("whatif").innerHTML = `<h2>What if</h2><p>Remove a cause and watch its effect fade. Rotation and mountains take ten days to go, then winds react within days and seas within months.</p>
    <label><input type="checkbox" data-key="rotation" ${w.rotation ? "checked" : ""}> Earth's rotation (Coriolis effect)</label>
    <label><input type="checkbox" data-key="seasons" ${w.seasons ? "checked" : ""}> Tilted axis (seasons)</label>
    <label><input type="checkbox" data-key="currents" ${w.currents ? "checked" : ""}> Ocean currents</label>
    <label><input type="checkbox" data-key="sinking" ${w.sinking ? "checked" : ""}> Sinking water in the North Atlantic</label>
    <p class="note">Where it sinks is assumed, not simulated. Warm water flowing in to replace it helps keep Norway mild. The change takes a year or more.</p>
    <label><input type="checkbox" data-key="leaveCoast" ${w.leaveCoast ? "checked" : ""}> Warm currents leave the coast at 35 N</label>
    <p class="note">Also assumed: cells 200 km wide cannot show the Kuroshio and the Gulf Stream shooting out to sea. Without it the water off Japan and New England gets far too warm.</p>
    <label><input type="checkbox" data-key="hurricanes" ${w.hurricanes ? "checked" : ""}> Hurricanes</label>
    <p class="note">Their eyes are smaller than a cell, so they are added: born where the simulated sea and air allow it, then carried and fed by them.</p>
    <label><input type="checkbox" data-key="quakes" ${w.quakes ? "checked" : ""}> Random quakes and eruptions</label>
    <p class="note">Each zone has its own chance, taken from what happened there since 1976 (quakes) and 1900 (eruptions).</p>
    <select id="rate" aria-label="How often">${[...new Set([1, 10, 100, w.quakeRate])].sort((a, b) => a - b).map(r => `<option value="${r}" ${r === w.quakeRate ? "selected" : ""}>${r === 1 ? "As often as in nature" : r + " times as often"}</option>`).join("")}</select>
    <h3>Calculation</h3><label><input type="checkbox" data-key="gpu" ${w.gpu ? "checked" : ""} ${w.gpuFound || w.gpu ? "" : "disabled"}> Use the graphics card</label>
    <p class="note">${w.gpuNote}</p>
    <h3>Mountains</h3><select id="flatten" aria-label="Flatten a mountain range"><option value="">Flatten a range</option>${w.ranges.filter(r => r.enabled).map(r => `<option value="${r.name}">${r.name} (${r.cells} cells)</option>`).join("")}</select>
    ${down.map(r => `<label><input type="checkbox" data-range="${r.name}"> Bring back ${r.name}</label>`).join("")}
    <button id="restart">Start over</button>`;
  $("flatten").onchange = ev => ev.target.value && whatIf({ range: ev.target.value, standing: false });
  $("rate").onchange = ev => { ev.stopPropagation(); whatIf({ quakeRate: +ev.target.value }); };
  $("restart").onclick = async () => { world = await (await post("/api/restart")).json(); buildWhatIf(); refresh(); };
}
$("whatif").addEventListener("change", ev => { const d = ev.target.dataset; if (d.key) whatIf({ [d.key]: ev.target.checked }); if (d.range) whatIf({ range: d.range, standing: true }); });
async function whatIf(q) { world = await (await post("/api/whatif", q)).json(); buildWhatIf(); }

// ---- looking ahead: a copy of the world runs on in the background ----
let looking = null;
function buildAhead() {
  $("ahead").innerHTML = `<h2>Look ahead</h2><p>Runs a copy of the world into the future. What it shows will come true, unless you change something.</p>
    <div class="pair"><select id="months" aria-label="How far ahead">${[1, 2, 3, 6].map(m => `<option value="${m}">${m} month${m > 1 ? "s" : ""}</option>`).join("")}</select><button id="look">Look ahead</button></div><div id="outlook"></div>`;
  $("look").onclick = async () => { await post("/api/forecast", { months: +$("months").value }); showAhead(); };
}
async function showAhead() {
  clearTimeout(looking);
  const o = await (await fetch("/api/forecast" + (place ? `?lat=${place.lat}&lon=${place.lon}` : ""))).json(), f = (v, d = 0) => v.toFixed(d);
  $("outlook").innerHTML = o.days === 0 ? "" : `${o.running ? `<progress max="${o.days}" value="${o.done}" aria-label="Days worked out"></progress>` : ""}<p>${o.text}</p>` + (!o.months.length ? (place ? "" : "<p>Click a place on the map to see its months.</p>")
    : `<table><tr><th>${degrees(place.lat, "N", "S")}, ${degrees(place.lon, "E", "W")}</th><th>Mean</th><th>Range, °C</th><th>Rain, mm</th></tr>${o.months.map(m => `<tr title="Strongest wind ${f(m.storm)} m/s"><td>${m.name}${m.days < 28 ? ` (${m.days} d)` : ""}</td><td>${f(m.air, 1)}</td><td>${f(m.coldest)} to ${f(m.warmest)}</td><td>${f(m.rain)}</td></tr>`).join("")}</table>`);
  if (o.running) looking = setTimeout(showAhead, 1000);
}

function buildSetOff() {
  const names = plates ? plates.volcanoes.map(v => v[0]).sort() : [];
  $("setoff").innerHTML = `<h2>Set off</h2><p id="spot"></p>
    <label>Strength of the quake <span id="qv"></span><input type="range" id="qs" min="5" max="9.5" step="0.1" value="9"></label>
    <label>Size of the eruption <span id="ev"></span><input type="range" id="es" min="2" max="8" step="1" value="6"></label>
    <div class="pair"><button id="doQuake">Quake here</button><button id="doErupt">Eruption here</button></div>
    <select id="byName" aria-label="Erupt a volcano by name"><option value="">Or pick a volcano</option>${names.map(n => `<option>${n}</option>`).join("")}</select><output id="said"></output>`;
  const show = () => { $("qv").textContent = (+$("qs").value).toFixed(1); $("ev").textContent = $("es").value; }; show(); $("qs").oninput = $("es").oninput = show;
  const send = async (text, go) => { $("said").textContent = (await (await post("/api/command", { text })).json()).reply; if (layer !== "quake" && layer !== "ash") pick(go); else refresh(); };
  $("doQuake").onclick = () => place && send(`quake ${place.lat.toFixed(2)} ${place.lon.toFixed(2)} ${$("qs").value}`, "quake");
  $("doErupt").onclick = () => place && send(`volcano ${place.lat.toFixed(2)} ${place.lon.toFixed(2)} ${$("es").value}`, "ash");
  $("byName").onchange = ev => { if (ev.target.value) send(`volcano ${ev.target.value} ${$("es").value}`, "ash"); ev.target.value = ""; };
  showSpot();
}
function showSpot() { if (!$("spot")) return; $("spot").textContent = place ? `At ${degrees(place.lat, "N", "S")}, ${degrees(place.lon, "E", "W")}. A quake at sea sends out a tsunami if it is strong enough.` : "Click a place on the map first."; for (const id of ["doQuake", "doErupt"]) $(id).disabled = !place; }

function resize() {
  const r = $("stage").getBoundingClientRect(), dpr = devicePixelRatio || 1;
  for (const c of [map, flow]) { c.width = Math.round(r.width * dpr); c.height = Math.round(r.height * dpr); }
  render(); if (calm) stillArrows();
}
new ResizeObserver(resize).observe($("stage"));

let ticks = 0;
async function refresh() { await fetchFrame(); if (calm) stillArrows(); if (place && ticks++ % 5 === 0) await showPlace(); if (LAYERS[layer].keys) drawLegend(); }
async function loop() {
  try { if ((playing || !frame) && !document.hidden) await refresh(); }
  catch { $("global").textContent = "Lost contact with the simulation. Check that it is still running."; }
  setTimeout(loop, 150);
}

world = start;
playing = world.playing; $("play").textContent = playing ? "Pause" : "Play"; $("speed").value = String(world.hoursPerSecond);
buildGround(new Uint8Array(await (await fetch("/api/ground")).arrayBuffer()));
buildLayers(); for (const id of ["showIso", "showNight"]) $(id).disabled = CLIMATE.has(layer); drawLegend(); buildWhatIf(); buildAhead(); showAhead(); buildSetOff(); showPlace(); resize(); loop(); if (!calm) animate();
