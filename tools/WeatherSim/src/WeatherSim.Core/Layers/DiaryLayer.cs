using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>Keeps a day's weather per cell for <see cref="Forecast"/>, in the order of <see cref="Outlook"/>. Only watches. Add it on top of the other layers.</summary>
public sealed class DiaryLayer : ICellLayer
{
    /// <summary>One page per kind of <see cref="Outlook"/>.</summary>
    public const int Pages = 9;
    public string Name => "Diary";
    public Cadence Every => Cadence.Hourly;

    public void Update(World w) => Run(new OnCpu(w));
    public void Run(IRunner run)
    {
        int hour = run.World.Clock.Now.Hour;
        run.Cells<Note>(new Now { I = hour });
        if (hour == 23) run.Reading(run.World.Diary);
    }

    /// <summary>Now: I = hour of the day. The first hour starts a fresh page.</summary>
    struct Note : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            const int k = World.LevelCount - 1;
            int f = F(c % NX, c / NX);
            float air = w.AirT[c] - Physics.Freezing, e = 0.5f * (w.U[k, f] + w.U[k, w.West(f)]), n = 0.5f * (w.V[k, f] + w.V[k, f - Stride]), wind = MathF.Sqrt(e * e + n * n);
            bool first = now.I == 0;
            Add<W, A>(w, (int)Outlook.Rain, c, first, w.Rain[c] + w.Snow[c]); Add<W, A>(w, (int)Outlook.Snow, c, first, w.Snow[c]);
            Add<W, A>(w, (int)Outlook.Air, c, first, air / 24);
            Add<W, A>(w, (int)Outlook.WindEast, c, first, e / 24); Add<W, A>(w, (int)Outlook.WindNorth, c, first, n / 24);
            Add<W, A>(w, (int)Outlook.Pressure, c, first, ClimateLayer.SeaLevelPressure<W, A>(w, c, f) / 100 / 24);
            w.Diary[(int)Outlook.Coldest, c] = first ? air : MathF.Min(w.Diary[(int)Outlook.Coldest, c], air);
            w.Diary[(int)Outlook.Warmest, c] = first ? air : MathF.Max(w.Diary[(int)Outlook.Warmest, c], air);
            w.Diary[(int)Outlook.Storm, c] = first ? wind : MathF.Max(w.Diary[(int)Outlook.Storm, c], wind);
        }
        static void Add<W, A>(W w, int page, int c, bool first, float x) where W : struct, IWorld<A> where A : struct, IField => w.Diary[page, c] = first ? x : w.Diary[page, c] + x;
    }
}
