using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim
{
    /// <summary>Twelve months of averages per cell, and where the model has found monsoons.</summary>
    public sealed class Climate
    {
        public const int Months = 12;
        public readonly float[][] Rain = Monthly(), WindE = Monthly(), WindN = Monthly(), AirT = Monthly(), Pressure = Monthly(), SeaT = Monthly();
        public readonly float[] TileRain = [];
        /// <summary>0 = none, 1 = wet summer / dry winter, 2 = that and the wind turns around too (the classic monsoon).</summary>
        public readonly byte[] Monsoon = new byte[Cells];
        public int DaysRecorded { get; internal set; }

        static float[][] Monthly() { var a = new float[Months][]; for (int m = 0; m < Months; m++) a[m] = new float[Cells]; return a; }
        internal IEnumerable<float[]> SavedArrays() => new[] { Rain, WindE, WindN, AirT, Pressure, SeaT }.SelectMany(x => x);

        /// <summary>Mean over the given months (0 = January). Rain in mm/day.</summary>
        public static float Season(float[][] field, int cell, params int[] months)
        {
            float s = 0; foreach (int m in months) s += field[m][cell]; return s / months.Length;
        }
        public float AnnualRain(int cell) => Season(Rain, cell, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11) * 365;
    }
}

namespace WeatherSim.Layers
{
    /// <summary>Keeps running monthly averages and looks for monsoons in them. Only watches; never changes the weather.</summary>
    public sealed class ClimateLayer : ILayer
    {
        public string Name => "Climate record and monsoon finder";
        public Cadence Every => Cadence.Hourly;

        readonly float[] _rain = new float[Cells], _e = new float[Cells], _n = new float[Cells], _t = new float[Cells], _p = new float[Cells];
        int _hours;

        public void Update(World w)
        {
            int k = World.Levels - 1;
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                {
                    int c = C(i, j), f = F(i, j);
                    _rain[c] += w.Precip(c); _e[c] += w.WindEast(k, f); _n[c] += w.WindNorth(k, f); _t[c] += w.AirT[c]; _p[c] += SeaLevelPressure(w, c, f);
                }
            _hours++;
            if (!w.Clock.Due(Cadence.Daily) || _hours < 24) return;

            int m = w.Clock.Now.AddHours(-12).Month - 1, day = w.Clock.Now.AddHours(-12).Day;
            float a = 1f / day;                     // running mean of the current month; replaces last year's value
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                {
                    int c = C(i, j);
                    void Mix(float[] month, float value) => month[c] += (value - month[c]) * a;
                    Mix(w.Climate.Rain[m], _rain[c] * 24 / _hours); Mix(w.Climate.WindE[m], _e[c] / _hours); Mix(w.Climate.WindN[m], _n[c] / _hours);
                    Mix(w.Climate.AirT[m], _t[c] / _hours); Mix(w.Climate.Pressure[m], _p[c] / _hours); Mix(w.Climate.SeaT[m], w.SeaT[F(i, j)]);
                }
            foreach (var x in new[] { _rain, _e, _n, _t, _p }) Array.Clear(x);
            _hours = 0;
            w.Climate.DaysRecorded++;
            if (day == 1 && w.Climate.DaysRecorded >= 330) FindMonsoons(w.Climate);
        }

        public static float SeaLevelPressure(World w, int c, int f)
        {
            float z = w.Terrain.Height[c], t = w.ThetaToT(World.Levels - 1, f) + 3f;
            return w.Ps[f] * MathF.Exp(Physics.Gravity * z / (Physics.Rd * (t + 0.00325f * z)));
        }

        /// <summary>
        /// Rain test (Wang and Ding 2008): summer beats winter by over 2 mm/day and brings over 55% of the year's rain.
        /// Wind test (Ramage 1971, simplified): mean January and July winds differ by at least 120 degrees.
        /// </summary>
        public static void FindMonsoons(Climate k)
        {
            int[] mjjas = [4, 5, 6, 7, 8], ndjfm = [10, 11, 0, 1, 2];
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                {
                    int c = C(i, j);
                    k.Monsoon[c] = 0;
                    if (MathF.Abs(LatDeg(j)) > 45) continue;
                    var (summer, winter) = Lat[j] > 0 ? (mjjas, ndjfm) : (ndjfm, mjjas);
                    float s = Climate.Season(k.Rain, c, summer), d = Climate.Season(k.Rain, c, winter), year = k.AnnualRain(c);
                    if (s - d < 2 || s * 152 < 0.55f * year) continue;
                    k.Monsoon[c] = (byte)(WindTurn(k, c) >= 120 ? 2 : 1);
                }
        }

        /// <summary>Angle in degrees between the January and July mean winds.</summary>
        public static float WindTurn(Climate k, int c)
        {
            float a = k.WindE[0][c], b = k.WindN[0][c], x = k.WindE[6][c], y = k.WindN[6][c];
            float len = MathF.Sqrt((a * a + b * b) * (x * x + y * y));
            return len < 0.5f ? 0 : MathF.Acos(Math.Clamp((a * x + b * y) / len, -1, 1)) * 180 / MathF.PI;
        }
    }
}
