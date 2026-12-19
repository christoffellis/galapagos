using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlanetForge
{
    /// <summary>
    /// One body (or a swarm of `copies` bodies) defined by formulas.
    /// Height mode: `shape` is the surface height h(p) on the unit sphere (p = direction); radius = R(1+h).
    /// SDF mode: `shape` is evaluated in the volume (p = position / R, |p| up to 1.6) and the body is where it is below 0.
    /// `material` gives composition 0..1 (0 volatiles/water-ice, 0.3-0.7 silicate rock, 1 iron), which sets density,
    /// melting and boiling points, heat capacity and colour (through the palette).
    /// `heat` gives the starting temperature in kelvin, `tint` multiplies the colour's brightness.
    /// </summary>
    [Serializable]
    public class PlanetSpec
    {
        public string name = "Body";
        public bool sdf;
        public string shape = "0.05*fbm(p*2, 5)";
        public string material = "r < 0.45 ? 1 : 0.5 + 0.1*fbm(p*4, 3)";
        public string heat = "300";
        public string tint = "1";
        public bool ocean;
        public float seaLevel;          // ocean fills up to R(1+seaLevel) where the land is lower (height mode only)
        public float radius = 16f;
        public Vector3 position;
        public Vector3 velocity;
        public Vector3 spin;            // angular velocity, rad/s
        public int copies = 1;          // >1: a swarm spread over a disc of radius `scatter`, orbiting `position`
        public float scatter;
        public float sizeJitter = 0.5f; // swarm members are radius * (1 - jitter .. 1)
        public int palette;
        public int seed;

        public PlanetSpec Clone() => (PlanetSpec)MemberwiseClone();
    }

    [Serializable]
    public class ForgeSettings
    {
        [Header("Resolution")]
        public int particleBudget = 60000;
        [Header("Physics")]
        public float gravity = 0.03f;
        public float stiffness = 40f;        // contact natural frequency (rad/s): sets spring constants k = w^2 * m
        public float damping = 0.25f;        // damping ratio of contacts
        public float friction = 0.7f;        // Coulomb coefficient
        public float cohesion = 0.015f;      // solid adhesion (fraction of a radius of spring pull)
        public float liquidCohesion = 0.06f; // molten / liquid surface tension
        public float stickSpeed = 2.5f;      // slower than this, touching solid pieces fuse (bond)
        public float bondStrength = 0.03f;   // breaking strain of a bond
        public float heatGain = 15f;         // kelvin per unit dissipated energy per unit mass, times 1/heat capacity
        public float conduction = 0.25f;
        public float radiation = 1f;
        public float ambientTemp = 60f;
        [Header("Time")]
        public float timeScale = 1f;
        public int maxSubsteps = 24;
        [Header("Look")]
        public int viewMode;                 // 0 lit, 1 heat, 2 bonds, 3 stress, 4 speed, 5 material
        public bool mergedSurface = true;    // smooth the particles into one surface (off: show every particle)
        public float surfaceSmoothing = 3f;   // smoothing radius in particle radii
        public float surfaceDetail = 0f;     // strength of the rock relief drawn on the merged surface
        public float exposure = 0.15f;
        public float bloom = 1.3f;
        public float glow = 1f;
        public float emission = 1f;
        public float smoothNormals = 0.92f;
        public float shadows = 1f;
        public float renderScale = 1.32f;    // impostor radius over physical radius (closes lattice gaps)
        public bool followCenter = true;
        public float projectileSpeed = 60f;
        public float projectileRadius = 2.5f;
    }

    public static class Palettes
    {
        public struct Palette
        {
            public string name;
            public Color c0, c1, c2, c3;   // composition 0, 1/3, 2/3, 1 (sRGB)
            public Palette(string n, Color a, Color b, Color c, Color d) { name = n; c0 = a; c1 = b; c2 = c; c3 = d; }
        }

        static Color H(string hex) { ColorUtility.TryParseHtmlString(hex, out var c); return c; }

        public static readonly Palette[] All =
        {
            new Palette("Terra",    H("#1d4f8f"), H("#3f7a35"), H("#8a6a48"), H("#5a4d4a")),
            new Palette("Rust",     H("#e6edf2"), H("#c8693a"), H("#7d3520"), H("#4a3a3a")),
            new Palette("Glacier",  H("#d8f0ff"), H("#8fb7d9"), H("#566a85"), H("#3b3d4a")),
            new Palette("Basalt",   H("#3a3d44"), H("#26221f"), H("#5a3324"), H("#776d64")),
            new Palette("Regolith", H("#9d9a94"), H("#7c7872"), H("#5c5853"), H("#47433f")),
            new Palette("Exotic",   H("#38e0c8"), H("#7a3bd1"), H("#e8b23a"), H("#e8e2f0")),
            new Palette("Sulfur",   H("#f3e66b"), H("#d99a2b"), H("#8a4a1c"), H("#2e2a26")),
        };

        public static Color Sample(int palette, float comp)
        {
            var p = All[Mathf.Clamp(palette, 0, All.Length - 1)];
            comp = Mathf.Clamp01(comp) * 3f;
            if (comp < 1f) return Color.Lerp(p.c0, p.c1, comp);
            if (comp < 2f) return Color.Lerp(p.c1, p.c2, comp - 1f);
            return Color.Lerp(p.c2, p.c3, comp - 2f);
        }
    }

    public static class Presets
    {
        public struct Scenario
        {
            public string name, blurb;
            public Func<List<PlanetSpec>> bodies;
            public Action<ForgeSettings> tune;
            public Vector3 cameraAngles; public float cameraDistance;
        }

        public static readonly Scenario[] All =
        {
            new Scenario
            {
                name = "Giant Impact",
                blurb = "An ocean world with a molten iron core takes a grazing hit from a Mars-sized body. Watch for the debris disk and moonlets.",
                cameraAngles = new Vector3(20, -55, 0), cameraDistance = 135,
                bodies = () => new List<PlanetSpec>
                {
                    new PlanetSpec
                    {
                        name = "Gaia", radius = 22, palette = 0, seed = 3, ocean = true, seaLevel = 0.0f,
                        shape = "c = fbm(warp(p*1.6, 0.4), 6)\n0.07*c + 0.03*ridged(p*4, 5)*smoothstep(0.0, 0.3, c) - 0.012",
                        material = "r < 0.48 ? 1 : 0.34 + 0.32*smoothstep(0.0, 0.06, h) + 0.14*fbm(p*5, 4) + 0.12*smoothstep(0.5, 0.0, abs(y)-0.15) + 0.25*smoothstep(0.85, 0.7, r)",
                        heat = "290 + 2700*smoothstep(0.8, 0.0, r)",
                        tint = "0.9 + 0.2*fbm(p*12, 3)",
                        position = new Vector3(-18, 0, 0), spin = new Vector3(0, 0.12f, 0),
                    },
                    new PlanetSpec
                    {
                        name = "Theia", radius = 11, palette = 1, seed = 11,
                        shape = "0.06*fbm(p*2.5, 5) + 0.04*craters(p, 3)",
                        material = "r < 0.4 ? 1 : 0.55 + 0.12*fbm(p*5, 3)",
                        heat = "350 + 1600*smoothstep(0.6, 0.0, r)",
                        position = new Vector3(62, 19, 4), velocity = new Vector3(-21, 0, 0), spin = new Vector3(0.1f, 0, 0.2f),
                    },
                },
            },
            new Scenario
            {
                name = "Accretion Disk",
                blurb = "Two hundred lumpy planetesimals orbit an embryo. Slow touches fuse; fast ones shatter and heat.",
                cameraAngles = new Vector3(55, 0, 0), cameraDistance = 260,
                tune = s => { s.stickSpeed = 3.5f; },
                bodies = () => new List<PlanetSpec>
                {
                    new PlanetSpec
                    {
                        name = "Embryo", radius = 13, palette = 4, seed = 5,
                        shape = "0.08*fbm(p*2, 5) + 0.05*craters(p, 3)",
                        material = "r < 0.4 ? 1 : 0.5 + 0.15*fbm(p*4, 3)",
                        heat = "300 + 900*smoothstep(0.7, 0, r)",
                    },
                    new PlanetSpec
                    {
                        name = "Planetesimals", radius = 4.2f, palette = 1, copies = 200, scatter = 115, sizeJitter = 0.55f, seed = 40,
                        shape = "0.3*fbm(p*1.3, 4) - 0.15*cells(p*2)",
                        material = "saturate(0.5 + 0.7*fbm(p*1.5, 2))",
                        heat = "200",
                        tint = "0.7 + 0.6*fbm(p*2.2, 3)",
                    },
                },
            },
            new Scenario
            {
                name = "Molten Twins",
                blurb = "Two lava worlds well above their melting points collide off-centre and merge, then cool a crust.",
                cameraAngles = new Vector3(15, 30, 0), cameraDistance = 120,
                tune = s => { s.radiation = 2.5f; },
                bodies = () => new List<PlanetSpec>
                {
                    new PlanetSpec
                    {
                        name = "Ember", radius = 15, palette = 3, seed = 21,
                        shape = "0.04*turb(p*3, 4)",
                        material = "r < 0.4 ? 1 : 0.45 + 0.1*fbm(p*3, 3)",
                        heat = "2000 + 500*fbm(p*3, 3) + 900*smoothstep(0.6, 0, r)",
                        position = new Vector3(-26, -5, 0), velocity = new Vector3(7, 0, 0), spin = new Vector3(0, 0.3f, 0),
                    },
                    new PlanetSpec
                    {
                        name = "Cinder", radius = 13, palette = 6, seed = 22,
                        shape = "0.05*turb(p*3, 4)",
                        material = "r < 0.4 ? 1 : 0.4 + 0.1*fbm(p*3, 3)",
                        heat = "1900 + 600*fbm(p*4, 3) + 900*smoothstep(0.6, 0, r)",
                        position = new Vector3(26, 5, 0), velocity = new Vector3(-7, 0, 0), spin = new Vector3(0, -0.2f, 0.1f),
                    },
                },
            },
            new Scenario
            {
                name = "Ice Ring",
                blurb = "A spinning ice torus round an iron core, made from a signed-distance formula. Fire slugs (F) into it to shatter it.",
                cameraAngles = new Vector3(45, -40, 0), cameraDistance = 190,
                tune = s => { s.bondStrength = 0.012f; s.stickSpeed = 1.5f; },
                bodies = () => new List<PlanetSpec>
                {
                    new PlanetSpec
                    {
                        name = "Torus", sdf = true, radius = 34, palette = 2, seed = 9,
                        shape = "q = vec(length(vec(x, z)) - 0.85, y)\nlength(q) - 0.17 - 0.04*fbm(p*5, 3)",
                        material = "0.12 + 0.35*saturate(fbm(p*3, 3) + 0.2)",
                        heat = "150",
                        spin = new Vector3(0, 0.16f, 0),
                    },
                    new PlanetSpec
                    {
                        name = "Core", radius = 9, palette = 4, seed = 2,
                        shape = "0.05*craters(p, 2.5)",
                        material = "1",
                        spin = new Vector3(0, 0.16f, 0),
                        heat = "200",
                    },
                },
            },
            new Scenario
            {
                name = "Iron Bullet",
                blurb = "A dense iron slug at 75 u/s into a cratered moon: shock heating, vapour plume, spallation.",
                cameraAngles = new Vector3(10, -28, 0), cameraDistance = 95,
                bodies = () => new List<PlanetSpec>
                {
                    new PlanetSpec
                    {
                        name = "Moon", radius = 22, palette = 4, seed = 7,
                        shape = "0.11*craters(p, 1.5) + 0.05*craters(p, 3.4) + 0.012*fbm(p*3, 4)",
                        material = "r < 0.3 ? 1 : 0.55 + 0.1*fbm(p*6, 2) + 0.1*step(0.6, cellid(p*3))",
                        heat = "250 + 600*smoothstep(0.5, 0, r)",
                        tint = "0.84 + 0.12*fbm(p*2, 3) + 0.3*smoothstep(0.05, 0.3, craters(p, 1.5)) - 0.12*smoothstep(-0.1, -0.6, craters(p, 1.5))",
                    },
                    new PlanetSpec
                    {
                        name = "Slug", radius = 3.2f, palette = 3, seed = 1,
                        shape = "0", material = "1", heat = "300",
                        position = new Vector3(70, 6, 0), velocity = new Vector3(-75, 0, 0),
                    },
                },
            },
            new Scenario
            {
                name = "Formula Zoo",
                blurb = "Odd shapes from formulas (a cube, a starfish, a gyroid ball, a cratered peanut) fall together.",
                cameraAngles = new Vector3(20, -70, 0), cameraDistance = 170,
                bodies = () => new List<PlanetSpec>
                {
                    new PlanetSpec
                    {
                        name = "Cube", sdf = true, radius = 12, palette = 5, seed = 1,
                        shape = "q = abs(p) - 0.75\nlength(max(q, 0)) + min(max(q.x, max(q.y, q.z)), 0) - 0.1",
                        material = "bands(fbm(p*2, 3)*0.5 + 0.5, 4)", heat = "300",
                        position = new Vector3(-45, 0, 0), spin = new Vector3(0.2f, 0.3f, 0),
                    },
                    new PlanetSpec
                    {
                        name = "Starfish", radius = 13, palette = 1, seed = 2,
                        shape = "0.35*pow(abs(cos(2.5*lon)), 3)*cos(lat)^4 - 0.15*abs(sin(lat)) + 0.02*fbm(p*5, 3)",
                        material = "0.3 + 0.4*abs(sin(lon*5))", heat = "300",
                        position = new Vector3(40, 5, -20), spin = new Vector3(0, 0, 0.25f),
                    },
                    new PlanetSpec
                    {
                        name = "Gyroid", sdf = true, radius = 14, palette = 2, seed = 3,
                        shape = "g = sin(x*7)*cos(y*7) + sin(y*7)*cos(z*7) + sin(z*7)*cos(x*7)\nmax(length(p) - 1, abs(g) - 0.55)",
                        material = "0.15 + 0.6*smoothstep(0.3, 1, r)", heat = "220",
                        position = new Vector3(0, 0, 45),
                    },
                    new PlanetSpec
                    {
                        name = "Peanut", sdf = true, radius = 12, palette = 4, seed = 4,
                        shape = "min(length(p - vec(0.55, 0, 0)) - 0.6, length(p + vec(0.55, 0, 0)) - 0.5) - 0.06*craters(n, 3)",
                        material = "0.6 + 0.2*fbm(p*4, 2)", heat = "300",
                        position = new Vector3(5, -10, -45), spin = new Vector3(0, 0.15f, 0.05f),
                    },
                },
            },
        };
    }
}
