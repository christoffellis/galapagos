// The climate's lasting rainfall (SimConfig.rainMap). Without it the weather's rain is a few travelling waves that average
// the same everywhere, so nothing on the planet is a rainforest or a savannah: only being far from fresh water made a place
// dry. With it each water cell has its own mean rain, 0..1 (rainMean), from:
// - latitude, as Earth's circulation lays it out: a wet band at the equator, dry belts round 25 degrees, wetter again
//   round 50, dry at the poles;
// - how far inland it is (the sea is where the rain comes from);
// - the land upwind (trade winds blow west below 30 degrees and beyond 60, westerlies between): rain falls on a slope
//   facing the wind and a range takes it, leaving a rain shadow behind it;
// - a little slow noise, this planet's own;
// - the air (AirEffects): a warmer air rains more (RainScale) and pushes the dry belts poleward (BeltShift); more CO2
//   lets plants make do with less water (WaterUse: PlantWet), so dry country greens. All exactly neutral for Earth's air.
// The weather's swing goes on round it (SimKernel.bwet, RainAt). The ground's wetness (cellWet) is the rain or, if that is
// wetter, being right by a river or lake (a strip of gallery forest along a river in dry country). From it: Dry (growth, grass, fuel),
// and Room: where a seed may take root and how far from the next plant (dense in the wet tropics, sparse savannah,
// next to nothing in desert). Off, Dry is the old distance-from-fresh-water rule, bit for bit, and Room is never asked.
using System;
using System.IO;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        double[] rainMean;                 // per water cell: the climate's mean rain, 0..1 (rainMap)
        double[] cellWet;                  // per water cell: the ground's wetness, 0..1 (rain, or a river or lake near)
        double waterUse = 1.0;             // plants' water-use efficiency from CO2 (AirEffects.WaterUse)
        bool RainOn => cfg.rainMap;

        const double RAIN_INLAND = 140.0;  // metres inland over which the sea's rain falls off (to half)
        const double RAIN_STEP = 8.0;      // metres between the samples upwind
        const int RAIN_REACH = 12;         // samples upwind (96 m): the ranges that can shade a place

        /// <summary>The rain map, once a planet (with rainMap): after cellTemp, before any plant. Written as rain.bin.</summary>
        void BuildRain()
        {
            if (!RainOn) return;
            rainMean = new double[nwc]; cellWet = new double[nwc];
            water.Relax(water.ocean, out _, out double[] dSea);
            var C = water.C; var E = water.E; var ocean = water.ocean;
            double R = SimPlanet.R;
            uint seed = (uint)cfg.seed * 2654435761u + 17u;
            // the air: more or less rain, the belts further from or nearer the equator (Earth's: x1, 0 degrees)
            double wetMul = AirEffects.RainScale(cfg.Air), shift = AirEffects.BeltShift(cfg.Air);
            double eqW = 13.0 + 0.2 * shift, midLat = 52.0 + shift, trades = 30.0 + shift, polar = 60.0 + 0.5 * shift;
            waterUse = AirEffects.WaterUse(cfg.Air);
            System.Threading.Tasks.Parallel.For(0, nwc, c =>
            {
                double x = C[c * 3], y = C[c * 3 + 1], z = C[c * 3 + 2];
                double lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, z / R))) * 180.0 / Math.PI, al = Math.Abs(lat);
                double band = 0.12 + 0.95 * Math.Exp(-(lat / eqW) * (lat / eqW)) + 0.55 * Math.Exp(-((al - midLat) / 13.0) * ((al - midLat) / 13.0));
                double inland = ocean[c] ? 0.0 : dSea[c];
                double sea = 0.5 + 0.5 * Math.Exp(-inland / RAIN_INLAND);
                // the wind: east-west along the surface (none to speak of right at the poles)
                double nx = x / R, ny = y / R, el = Math.Sqrt(nx * nx + ny * ny);
                double oro = 1.0;
                if (el > 1e-3)
                {
                    double blow = al < trades || al > polar ? -1.0 : 1.0;       // +1: toward the east
                    double ex = -ny / el, ey = nx / el;                          // east here
                    double here = Math.Max(E[c], 0.0), barrier = 0.0, lift = 0.0;
                    for (int q = 1; q <= RAIN_REACH; q++)
                    {
                        double d = RAIN_STEP * q;
                        double px = x - blow * ex * d, py = y - blow * ey * d, pz = z;
                        double l = Math.Sqrt(px * px + py * py + pz * pz);
                        int u = SimPlanet.CellOf(px * R / l, py * R / l, pz * R / l, PlanetWater.NW);
                        double eu = Math.Max(E[u], 0.0);
                        barrier = Math.Max(barrier, eu - here);
                        if (q == 1) lift = (here - eu) / RAIN_STEP;             // rising into the wind here
                    }
                    oro = (1.0 + Math.Min(0.6, 4.0 * Math.Max(0.0, lift))) / (1.0 + Math.Max(0.0, barrier - 3.0) / 10.0);
                }
                double n = (Noise(x / 60.0, y / 60.0, z / 60.0, seed) - 0.5) * 0.24;
                rainMean[c] = Math.Min(1.0, Math.Max(0.0, band * sea * oro * wetMul + n));
            });
            RefreshWet();
            WriteFloats(Path.Combine(cfg.outDir, "rain.bin"), rainMean);
        }

        /// <summary>The ground's wetness again (with rainMap): at the start and after each water epoch (rivers move).</summary>
        void RefreshWet()
        {
            if (!RainOn) return;
            for (int c = 0; c < nwc; c++)
            {
                // a strip along a river or lake: full within 3 m, gone by 15 m (wider, the planet's many rivers and
                // lakes turned most of the dry belt into gallery forest)
                double near = 1.0 - Math.Min(1.0, Math.Max(0.0, (-fresh[c] - 3.0) / 12.0));
                cellWet[c] = Math.Max(rainMean[c], 0.75 * near);
            }
        }

        /// <summary>How wet a cell's ground is to a plant, 0..1: its wetness, stretched by the plants' water-use efficiency
        /// (CO2: AirEffects.WaterUse; 1 for Earth's air).</summary>
        double PlantWet(int c) => Math.Min(1.0, cellWet[c] * waterUse);

        /// <summary>How dry a cell's ground is, 0..1 (plants' growth: SimKernel.bdry; grass; fuel).</summary>
        double Dry(int c) => RainOn ? 1.0 - PlantWet(c) : Math.Min(1.0, Math.Max(0.0, (-fresh[c] - 20.0) / 40.0));

        /// <summary>How much room the climate gives plants in a cell, 0..1: wet and warm 1; savannah ~0.15-0.3; desert,
        /// tundra next to nothing. The plant cover scales it (cover^0.75): the slots alone did little, since the forest
        /// fills to what its shade allows and the dry country to what its room allows, however many slots there are.
        /// (Only with rainMap.)</summary>
        double Room(int c)
        {
            double t = Math.Min(1.0, Math.Max(0.0, (cellTemp[c] - 0.15) / 0.35)); t = t * t * (3 - 2 * t);
            return Math.Min(1.0, PlantWet(c) * t * roomScale);
        }
        double roomScale => Math.Pow(Math.Max(0.1, cfg.plantCover), 0.75);

        /// <summary>The grass a cell holds grown, as a share of GRASS_FULL by its wetness (rainMap): full from moderate
        /// rain up (savannah is grassland), thin only in real desert.</summary>
        double GrassWet(int c) { double w = Math.Min(1.0, Math.Max(0.0, (PlantWet(c) - 0.05) / 0.3)); return w * w * (3 - 2 * w); }

        /// <summary>The chance a seed that has room takes root, by the climate's room (dry country: few do).</summary>
        static double RootChance(double room) => Math.Max(0.03, Math.Pow(room, 0.8));
        /// <summary>The space a new plant needs, as a multiple of PLANT_SPACE (1.8 m): ~1 in rainforest (2 m), 5-8 in
        /// savannah (9-15 m), 14 in desert (25 m). NearPlants searches as far as it needs.</summary>
        static double SpaceMul(double room) => Math.Min(14.0, Math.Pow(Math.Max(room, 0.05), -1.3));

        /// <summary>A land point for a founding grove or plant, likelier where the climate gives room (rainMap): tries
        /// cells until one passes its room (at least 5%), up to 40.</summary>
        double[] CellPointWet(int[] cs)
        {
            for (int q = 0; ; q++)
            {
                var p = CellPoint(cs);
                if (q >= 40 || rng.Random() < Math.Max(0.05, Room(WCell(p)))) return p;
            }
        }

        // smooth 3D value noise (the rain map's own variety), from a hash: no dice drawn
        static double Noise(double x, double y, double z, uint seed)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            double fx = x - ix, fy = y - iy, fz = z - iz;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
            double L(int a, int b, int c) => Hash(ix + a, iy + b, iz + c, seed);
            double x00 = L(0, 0, 0) + (L(1, 0, 0) - L(0, 0, 0)) * fx, x10 = L(0, 1, 0) + (L(1, 1, 0) - L(0, 1, 0)) * fx;
            double x01 = L(0, 0, 1) + (L(1, 0, 1) - L(0, 0, 1)) * fx, x11 = L(0, 1, 1) + (L(1, 1, 1) - L(0, 1, 1)) * fx;
            double y0 = x00 + (x10 - x00) * fy, y1 = x01 + (x11 - x01) * fy;
            return y0 + (y1 - y0) * fz;
        }

        static double Hash(int x, int y, int z, uint seed)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)z * 1274126177u + seed;
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xffffff) / 16777215.0;
            }
        }
    }
}
