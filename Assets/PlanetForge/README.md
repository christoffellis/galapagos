# Planet Forge

Bodies defined by formulas, built from particles and simulated on the GPU: gravity, bonds that break and fuse,
friction, cohesion, heat, melting, boiling. Rendered with ray-traced sphere impostors, heat glow, a procedural sky
and URP post-processing.

Open `Assets/PlanetForge/PlanetForge.unity` (or **Tools ▸ Planet Forge ▸ Open Scene**) and press Play.
The scene holds one `PlanetForgeApp`, which sets up its own camera rig, sky and post volume.

## Controls

| | |
|---|---|
| Drag (left/right) | orbit |
| Shift-drag / middle-drag | pan (C re-centres on the largest body) |
| Wheel | zoom |
| Space / `.` | pause / single step |
| R | rebuild from the formulas |
| F | fire an iron slug at the cursor |
| Tab | view mode: Lit, Heat, Bonds, Stress, Speed, Material |
| H | hide the panel |
| 1-6 | scenarios: Giant Impact, Accretion Disk, Molten Twins, Ice Ring, Iron Bullet, Formula Zoo |

## Defining a body

Each body has four formulas (see the Help section in the panel for the full language):

- **shape**: a *height* h(p) on the unit sphere, so the surface radius is R·(1+h). Alternatively, tick SDF to make
  it a *signed distance*, evaluated in the body with p = position/R; matter goes wherever it is below 0.
- **material**: composition 0..1. 0 is water/ice, 0.3-0.7 is silicate rock, 1 is iron. Composition sets density
  (1 to 7.8), melting point (273 K to 1800 K), boiling point (373 K to 4500 K), heat capacity and palette colour.
- **heat**: the starting temperature in kelvin.
- **tint**: brightness multiplier on the palette colour.

Material, heat and tint can read `h` (the surface height above the point) and `depth` (how far below the surface
it is). An optional ocean fills the low ground up to the sea level with water. Swarms (`copies > 1`) scatter
varied copies over a disc and set them orbiting.

```
c = fbm(warp(p*1.6, 0.4), 6)                     # locals, ';' or newline between statements
0.07*c + 0.03*ridged(p*4, 5)*smoothstep(0, 0.3, c) - 0.012
```

## The physics (`Shaders/ForgeSim.compute`)

- **Matter**: equal-radius spheres on an fcc lattice. The particle radius is chosen so the scene fits the particle budget.
- **Bonds**: up to 12 per particle, each a spring with a damper and shear damping. A bond breaks past its strain
  limit, which is weaker when hot and stronger for iron, or when either end melts. Slow-touching solid particles
  **fuse**: each proposes its nearest slow, unbonded contact, and a bond forms only when the proposal is mutual.
  This is how rubble re-accretes into solid bodies.
- **Contacts**: Hookean repulsion with a damper, Coulomb friction, and short-range cohesion. Cohesion is much
  stronger for melt (surface tension), and melt has almost no friction. Vapour pushes on a wider, softer shell, so
  plumes expand.
- **Heat**: all energy removed by dampers and friction, and the strain energy released when bonds snap, becomes
  heat (ΔT = gain·E / (m·c)). Heat conducts between touching particles and radiates as T⁴, scaled by how exposed
  each particle is. A planet therefore cools from the outside and forms a crust over its melt.
- **Gravity**: masses are binned into a 48³ grid of monopoles. Occupied cells are compacted, and every particle
  sums the softened pull of all of them, once per frame.
- **Stepping**: symplectic Euler. Substeps are sized for contact stability (dt ≤ 0.5/(ω√12), about 5 a frame).
  If the substep cap is reached, the sim runs slower than real time and the panel says so. The neighbour search
  reads a compact position buffer and skips duplicate hash buckets. Stats analysis runs on a worker thread.

## Rendering

- `ForgeSurface.shader` (default) merges the particles into one surface by screen-space surface reconstruction,
  at half resolution. It splats every particle as a flattened sphere into offscreen depth, colour, emission and
  material-coordinate targets. A separable depth-aware Gaussian with a radius fixed in world units (Look ▸ Surface
  smoothing, in particle radii) follows, and a coverage blur rounds the silhouettes. A full-resolution composite in
  URP's opaque queue does an edge-aware upsample and rebuilds position from the smoothed depth. The normal blends the
  occupancy-volume gradient with central-difference depth normals. Shading: sun, volume shadow, AO, gloss and
  emission; real depth is written. Material coordinates are where each particle sat in its body when built. Colour
  mottling, lava cells and crust cracks live in that space, so they travel with the matter. All of it is
  band-limited to the pixel, so it never speckles. Look ▸ Rock detail adds optional procedural relief; it is off by
  default because surface relief should come from the shape formula. Toggle **Look ▸ Merged surface** to see the
  raw particles.
- `ForgeParticle.shader` (merged surface off) draws each particle as an exact ray-sphere impostor that writes depth. The shading normal
  blends toward the neighbour-derived surface normal, so intact bodies look smooth and fracture faces look grainy.
  It adds sun shadows ray-marched through a 192³ occupancy volume (eclipses, crater shadows), volume ambient
  occlusion, gloss on water and melt, and blackbody emission with crust cracks near the melting point.
- `ForgeGlow.shader` adds glow: halos around hot matter, incandescent streaks along fast ejecta, and steam or
  plasma puffs for vapour.
- `ForgeSky.shader` is the skybox: warped-fBm nebula, galactic band with dust lanes, temperature-coloured
  twinkling stars, and a granulated sun with corona rays.
- Post-processing is created in code: bloom (threshold 1.6, so only hot or emissive matter glows), ACES, grading, split toning, vignette, chromatic aberration and grain.

## Batch stills

```
Unity.exe -batchmode -projectPath <project> -executeMethod PlanetForge.EditorTools.ForgeShots.Run \
  -pfOut D:\shots -pfScenario 0 -pfFrames 1,120,600 [-pfView 1] [-pfBudget 60000] [-pfFire 100]
```
