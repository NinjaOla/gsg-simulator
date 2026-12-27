using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim
{
    /// <summary>Averages per cell for the twelve parts of the year, see <see cref="YearPart"/>, and where the model has found monsoons.</summary>
    public sealed class Climate
    {
        public const int Months = 12;
        public readonly float[][] Rain = Monthly(), WindE = Monthly(), WindN = Monthly(), AirT = Monthly(), Pressure = Monthly(), SeaT = Monthly();
        public readonly float[] TileRain = [];
        /// <summary>0 = none, 1 = wet summer / dry winter, 2 = that and the wind turns around too (the classic monsoon).</summary>
        public readonly byte[] Monsoon = new byte[Cells];
        public int DaysRecorded { get; internal set; }

        static float[][] Monthly() { var a = new float[Months][]; for (int m = 0; m < Months; m++) a[m] = new float[Cells]; return a; }
        /// <summary>All of the above in one row, 12 months each, in that order.</summary>
        internal readonly float[][] All;
        public Climate() => All = [.. Rain, .. WindE, .. WindN, .. AirT, .. Pressure, .. SeaT];
        internal IEnumerable<float[]> SavedArrays() => All;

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
    public sealed class ClimateLayer : ICellLayer
    {
        public string Name => "Climate record and monsoon finder";
        public Cadence Every => Cadence.Hourly;

        public void Update(World w) => Run(new OnCpu(w));
        public void Run(IRunner run)
        {
            var w = run.World;
            run.Cells<AddHour>();
            w.SumHours++;
            if (!w.Clock.Due(Cadence.Daily) || w.SumHours < 24) return;

            var part = YearPart.Of(DateOnly.FromDateTime(w.Clock.Now.AddHours(-12)), w.Options.YearDays);
            // Running mean of this part of the year; replaces last year's value. Parts of a few days are too short for that, so they keep some of the years before.
            int day = part.Day, older = w.Climate.DaysRecorded < FullYear(w.Options) ? 0 : Math.Max(0, 28 - part.Days);
            run.Cells<AddDay>(new Now { I = part.Index, J = w.SumHours, A = 1f / (day + older) });
            run.Clear(w.DaySums);
            w.SumHours = 0;
            w.Climate.DaysRecorded++;
            if (day == 1 && w.Climate.DaysRecorded >= FullYear(w.Options)) { run.Reading(w.Climate.All); FindMonsoons(w.Climate); }
        }

        /// <summary>Days after which the record says something about the whole year.</summary>
        internal static int FullYear(SimOptions planet) => planet.YearDays * 330 / 365;

        struct AddHour : ICell
        {
            public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
            {
                int f = F(c % NX, c / NX), k = World.LevelCount - 1;
                w.DaySums[0, c] += w.Rain[c] + w.Snow[c];
                w.DaySums[1, c] += 0.5f * (w.U[k, f] + w.U[k, w.West(f)]); w.DaySums[2, c] += 0.5f * (w.V[k, f] + w.V[k, f - Stride]);
                w.DaySums[3, c] += w.AirT[c]; w.DaySums[4, c] += SeaLevelPressure<W, A>(w, c, f);
            }
        }

        struct AddDay : ICell
        {
            public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
            {
                for (int set = 0; set < 6; set++)
                {
                    float value = set == 5 ? w.SeaT[F(c % NX, c / NX)] : set == 0 ? w.DaySums[0, c] * 24 / now.J : w.DaySums[set, c] / now.J;
                    int month = set * Climate.Months + now.I;
                    w.Months[month, c] += (value - w.Months[month, c]) * now.A;
                }
            }
        }

        public static float SeaLevelPressure(World w, int c, int f) => SeaLevelPressure<HostWorld, HostField>(new(w), c, f);
        public static float SeaLevelPressure<W, A>(W w, int c, int f) where W : struct, IWorld<A> where A : struct, IField
        {
            int k = World.LevelCount - 1;
            float z = w.Height[c], t = w.Theta[k, f] * w.ExnerK(k) * w.ExnerS[f] + 3f;
            return w.Ps[f] * MathF.Exp(w.Gravity * z / (Physics.Rd * (t + 0.00325f * z)));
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
