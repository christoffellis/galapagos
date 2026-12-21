using Unity.Mathematics;

namespace EvolutionReplay.Sim
{
    /// <summary>What the air does besides colouring the light (LeafLight): warmth, oxygen for animals and fire, CO2 for
    /// plants. Every function gives exactly the old behaviour (0 or 1) for Earth's air (Atmosphere.Earth), so Earth runs
    /// are unchanged to the bit. Pure maths, Burst-safe.</summary>
    public static class AirEffects
    {
        // ------------------------------------------------------------ warmth
        /// <summary>The sim's temperature scale: ~56 K per unit (equator ~1.0 ≈ 27 °C, poles ~0.02 ≈ -28 °C).</summary>
        public const double KELVIN_PER_UNIT = 56.0;
        const double LAMBDA = 0.8;                 // K per W/m2: climate sensitivity, ~3 K per CO2 doubling (IPCC AR6 likely range 2.5-4)

        /// <summary>How much warmer (K) than Earth this air keeps the ground:
        /// - CO2: forcing 5.35 ln(C/C0) W/m2 (Myhre et al. 1998), C its partial pressure in microbar (ppm at 1 bar), floor 10;
        /// - CH4: 0.036 (sqrt M - sqrt M0) W/m2 (M in ppb; Myhre et al. 1998), saturating past 100 ppm (logarithmic after it,
        ///   as the strong bands fill: Byrne &amp; Goldblatt 2014);
        /// - pressure: thicker air broadens the absorption lines, +4.4 K per doubling of the surface pressure (Goldblatt et
        ///   al. 2009); thin air holds less;
        /// - the methane haze (LeafLight.Haze) shades the ground: about -5 K per unit of its optical depth (anti-greenhouse,
        ///   Arney et al. 2016).
        /// Clamped to +-40 K.</summary>
        public static double GreenhouseK(in Atmosphere a)
        {
            var e = Atmosphere.Earth;
            double c = math.max(10.0, a.co2 * 1e6), c0 = e.co2 * 1e6;
            double fCO2 = 5.35 * math.log(c / c0);
            double fCH4 = Ch4Forcing(a.ch4 * 1e9) - Ch4Forcing(e.ch4 * 1e9);
            double p = math.max(0.05, a.Total);
            double dP = 4.4 * math.log2(p / e.Total);
            double haze = -5.0 * LeafLight.Haze(a);
            return math.clamp(LAMBDA * (fCO2 + fCH4) + dP + haze, -40.0, 40.0);
        }

        static double Ch4Forcing(double ppb)
        {
            const double KNEE = 1e5;
            return ppb <= KNEE ? 0.036 * math.sqrt(ppb) : 0.036 * math.sqrt(KNEE) + 3.0 * math.log(ppb / KNEE);
        }

        /// <summary>The same, in the sim's temperature units (SimPlanet.Temperature adds it: Climate.warm).</summary>
        public static double Warmth(in Atmosphere a) => GreenhouseK(a) / KELVIN_PER_UNIT;

        // ------------------------------------------------------------ oxygen: animals
        /// <summary>Upkeep multiplier for an animal of this size gene at oxygen o2Rel (its partial pressure / Earth's).
        /// Less oxygen: aerobic metabolism must work harder to get it, and the burden grows with body size (oxygen has
        /// further to go): x (1/r)^0.7 - 1 extra, from 40% for the smallest to all of it and more for the biggest. So at
        /// 10% of today's oxygen (roughly the Cambrian threshold) big animals pay ~5x and starve, small ones scrape by;
        /// near none, nothing does. More oxygen: big bodies get cheaper, up to 20% at twice today's (the Carboniferous
        /// giants: Harrison et al. 2010; body size tracking oxygen: Payne et al. 2009). Exactly 1 at Earth's.</summary>
        public static double OxygenUpkeep(double o2Rel, double size)
        {
            if (o2Rel < 1.0)
            {
                double r = math.max(o2Rel, 0.004);
                return math.min(25.0, 1.0 + (math.pow(1.0 / r, 0.7) - 1.0) * (0.4 + 0.6 * size));
            }
            return 1.0 - 0.2 * math.min(1.0, o2Rel - 1.0) * math.min(1.0, size / 1.5);
        }

        /// <summary>o2Rel of this air: oxygen's partial pressure / Earth's (what lungs and gills feel).</summary>
        public static double O2Rel(in Atmosphere a) => a.o2 / Atmosphere.Earth.o2;

        // ------------------------------------------------------------ oxygen: fire
        /// <summary>How much more readily things burn: by oxygen's share of the air. Below ~15% nothing keeps burning
        /// (Belcher &amp; McElwain 2008), it ramps up to 1 at Earth's share, then rises ~8% per point above it (Watson &amp;
        /// Lovelock: by ~25% even damp fuel burns), at most x2. Scales lightning strikes and spread (SimRun.Fire).</summary>
        public static double FireFactor(in Atmosphere a)
        {
            var e = Atmosphere.Earth;
            double f = a.o2 / math.max(1e-9, a.Total), fe = e.o2 / e.Total;
            if (f >= fe) return math.min(2.0, 1.0 + 8.0 * (f - fe));
            double t = math.saturate((f - 0.15) / (fe - 0.15));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>How much more rain a fire shrugs off (added to the rain limits): damp fuel burns in oxygen-rich air.</summary>
        public static double FireDamp(in Atmosphere a)
        {
            var e = Atmosphere.Earth;
            double f = a.o2 / math.max(1e-9, a.Total), fe = e.o2 / e.Total;
            return f > fe ? math.min(0.4, 3.0 * (f - fe)) : 0.0;
        }

        // ------------------------------------------------------------ water: the rain map (SimRun.Rain)
        /// <summary>Rainfall multiplier from warmth: warmer air holds more water (Clausius-Clapeyron, ~7%/K), but rainfall
        /// is held back by the energy to lift it: ~2.5% more per K globally (Held &amp; Soden 2006; IPCC AR6 1-3%/K). A cold
        /// world is drier. Clamped 0.4..1.8; exactly 1 at Earth's.</summary>
        public static double RainScale(in Atmosphere a) => math.clamp(1.0 + 0.025 * GreenhouseK(a), 0.4, 1.8);

        /// <summary>How far (degrees of latitude) the dry subtropical belts and the wet mid-latitudes move poleward as the
        /// Hadley cells widen in a warmer climate: ~0.3 degrees per K (Lu et al. 2007; observed widening faster), and back
        /// toward the equator when colder. Clamped -8..10; exactly 0 at Earth's.</summary>
        public static double BeltShift(in Atmosphere a) => math.clamp(0.3 * GreenhouseK(a), -8.0, 10.0);

        /// <summary>Plants' water-use efficiency from CO2: with more CO2 their pores open less for the carbon they fix, so they
        /// lose less water and dry country greens (FACE experiments; Keenan et al. 2013; Donohue et al. 2013): ~+35% per
        /// doubling, less below today's. Scales how wet the ground is to a plant (SimRun.Rain PlantWet). Clamped 0.6..1.8;
        /// exactly 1 at Earth's.</summary>
        public static double WaterUse(in Atmosphere a)
        {
            double c = math.max(10.0, a.co2 * 1e6), c0 = Atmosphere.Earth.co2 * 1e6;
            return math.clamp(1.0 + 0.35 * math.log2(c / c0), 0.6, 1.8);
        }

        // ------------------------------------------------------------ CO2: plants
        /// <summary>Plant growth multiplier from CO2 (C3 photosynthesis): a saturating response above the compensation
        /// point (~50 ppm, below which plants lose more than they fix), half-saturation 300 ppm above it, relative to
        /// today's 420. 180 ppm (ice-age lows) ~0.55x; 600 ppm ~1.17x (FACE experiments: +10-30%); 1000 ppm ~1.38x;
        /// at most ~1.8x. Exactly 1 at Earth's.</summary>
        public static double CO2Growth(in Atmosphere a)
        {
            const double GAMMA = 50.0, K = 300.0;
            double c = a.co2 * 1e6, c0 = Atmosphere.Earth.co2 * 1e6;
            double x = math.max(0.0, c - GAMMA), x0 = c0 - GAMMA;
            return (x / (x + K)) / (x0 / (x0 + K));
        }
    }
}
