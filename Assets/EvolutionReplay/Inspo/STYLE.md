# EvolutionReplay: the "stylized CG" look

This doc turns the reference images in this folder into specific changes for our renderer. We take *qualities* from them: how light, colour and surface behave. We never copy characters, assets, logos or level art.

Where we are now: smooth flat-green ground, sparse low-poly tufts sitting on top of it, faceted litter, flat fills. Where we're going: soft, rounded, lit-from-within shapes that sit *in* the world.

---

## 1. What the references have in common

The "CGI feeling" isn't one effect. It comes from these seven habits together:

1. **Gradients, not fills.** Every surface changes along its length. A grass blade is dark at the root, saturated in the middle and pale or yellow at the tip. A creature is darker underneath and lighter on top. Nothing is one flat colour.
2. **Contact darkening.** Wherever two things meet (grass and soil, a stone and the ground, a leg and the body) there is a soft dark band. Without it, objects look pasted on.
3. **Light passes through thin things.** Grass tips, ears, petals and fins glow warm when the sun is behind them. This is the strongest single cue in the Savage Planet shot.
4. **Rim and sheen.** Silhouettes catch a thin bright edge, and long shapes (blades, tails, stems) carry a broad soft highlight along their length.
5. **Smooth big shapes, fine small detail.** Forms are rounded, with no visible facets. The surface carries fine detail at a much smaller scale: skin mottling, bark fibres, soil grain. Detail is in the *texture*, not the *silhouette*.
6. **Saturated colour with controlled value.** Colours are rich, but the brightness is planned. Foregrounds are darker and richer, and the eye goes to the brightest, warmest spot.
7. **Layered depth.** Dark, detailed foreground; a mid-ground in full colour; a hazy, bright, lower-contrast background.

---

## 2. The references, one by one

| Image | Take | Don't take |
|---|---|---|
| **Journey to the Savage Planet** (astronaut, pink eye-creatures) | **Main target for grass and ground.** Long, wide, curved blades in clumps; strong sun through the tips; dark roots; warm sandy dirt with clear gaps between grass patches; grass bunching around rocks and paths. | The astronaut, the creature designs, the canyon set. |
| **Alien forest** (orange creatures, avocado pods) | Creature skin with fine mottling and soft subsurface; bark with deep fibre detail; glowing pods on trunks; coloured rim light; dense ground grass that takes its tone from the scene. | The pod trees, the specific creatures. |
| **Starship Home plants** | Glossy, rounded plant forms; tips that glow (emissive gradient); soft pastel palette on a dark ground; chunky, readable silhouettes. | The specific plant designs. |
| **Skylanders Imaginators** (key art) | Distant grass that turns into a soft, painterly field; strong night rim light; magical glow against a dark sky. | Characters, logo, the poster layout. |
| **Spore** (cover) | Chunky, friendly creature proportions; big readable eyes; bright saturated daylight palette. | Characters, logo. |

---

## 3. Translation table

| Quality | Our system | Change |
|---|---|---|
| Soft, wide, curved grass in clumps | `EvoGroundCover` protos (GrassLush/Meadow/Dry/Tussock) | New procedural ribbon-blade clumps (`EvoGrassMesh`), 7–12 blades, rounded normals. **Phase 1.** |
| Root-to-tip gradient, backlit tips | `EvoVertexLit` + `EvoStyle.hlsl` | `_EVO_GRASS` path: root = ground × 0.55, tip lighter/yellower, view-toward-sun translucency, blade sheen. **Phase 1.** |
| Grass ripples in wind | `_EVO_SWAY` block | Travelling world-space gust wave; bend about the root so blades keep their length. **Phase 1.** |
| Grass colour ties into the scene | `EvoCanopy` | Canopy map becomes RGBA: RGB = average leaf colour of nearby trees. Grass leans toward it but **stays green** (hue clamped to a green band). **Phase 1.** |
| Patches and dirt gaps, density by biome | `EvoGroundCover.Build` | Up to 3 clumps per cell, a patch-noise mask, density chosen by biome. **Phase 1.** |
| Ground that belongs to the grass | `_EVO_GROUND` | Ground under grass = grass root colour; warm detailed dirt in the gaps; a darker ring at patch edges. **Phase 1.** |
| Rounded litter that sits in the ground | `EvoGroundCover` litter protos | A/B test: smooth subdivided stones, round twigs, curled leaves, glossy mushrooms vs today's faceted set. **Phase 1, user picks.** |
| Fine skin mottling, subsurface | `EvoSkin.hlsl`, VertexLit creature path | Later. |
| Bark fibre, glowing pods, emissive tips | `EvoPlants` / Trees | Later. |
| Layered depth, rim light, filmic grade | `EvoLighting` volume, `EvoStyle` rim | Later. Tonemapping is Neutral on purpose (ACES greyed the palette). Revisit with the new materials in place. |

---

## 4. Grass spec (Phase 1)

**Clump mesh** (`Runtime/EvoGrassMesh.cs`)
- 7–12 ribbon blades. Each is 5 segments × 2 verts, 0.05–0.09 m wide at the base and tapering to a point.
- Quadratic arc and a slight twist. Clump height 0.35–0.9 m. About 150–200 tris.
- 3 close variants, plus a far LOD of 4 blades × 2 segments, used beyond about 25 m.
- Normals blended 60% toward the clump's outward/up direction, so a clump shades like a soft volume.
- UV0.y = height along the blade (0 to 1), UV0.x = side (−1 to 1), vertex alpha = per-blade random.

**Shading**
- Gradient: root = ground × 0.55, then grass colour, then tip (hue +0.04 toward yellow, value × 1.25).
- Translucency: warm glow at the tips when looking toward the sun, weighted by height.
- Sheen: a broad, low highlight along the blade.
- Per-instance hue/value jitter from a hash of the root position.
- Far blend: past 60% of reach, blades fade toward the ground's grass colour.

**Colour**
- `grass = lerp(biomeGreen, treeAvg, 0.35 × saturate(canopy × 3))`
- Then clamp hue into roughly 0.18–0.42 (HSV), with saturation capped.
- Result: teal woods give blue-green grass; orange/red woods give olive/yellow-green grass; open ground keeps the biome green.

**Density**

| Ground | Clumps/cell | Patch coverage |
|---|---|---|
| Lush / wet / riverbank | 2–3 | ~90 % |
| Meadow | 1–2 | ~60 % |
| Dry / hot belt | 0–1 | ~30 % |
| Under canopy | 1 | ~40 % |
| Sand / rock / trail / grazed / nest | 0 | — |

**Budget:** at most about 25k clumps drawn, and at most about +2 ms GPU at 1080p.

---

## 5. Later phases (parked)

- **Creatures:** fine mottled skin detail (alien forest), subsurface glow on thin parts, stronger rim.
- **Trees and plants:** bark fibre normal detail, emissive tips and pods (Starship Home), glossier rounded leaf masses.
- **Lighting/post:** layered depth (darker foreground, hazier background), coloured rim at dusk and night, revisit tonemapping and grade.
- **Distance:** painterly far-field grass (Skylanders): the ground shader paints grass-blade texture where the meshes end.

---

## 6. Reference: `contain_1200x630.jpg` (stylized dense-lawn shader)

The grass target is now this image. It shows a stylized grass shader with object interaction (three panels: a sphere pushing the grass, its path, the trail it leaves). The look comes from these things:

| Technique | What it does | Ours |
|---|---|---|
| **Carpet of thin single-triangle blades** | No soil shows. Gaps between blades read as deeper grass, not holes. | `EvoGrassMesh.Sheet`: one instance a ground cell holding 9–16 tufts of 11–24 one-triangle blades (see section 7). Coverage is close to full on temperate ground. |
| **Ground normals** | Every blade is lit like the ground under it, so the field is evenly lit with no per-blade flicker. This is most of the "soft" feel. | `upNormal = 1` in the mesh; the shader lights with the terrain up. |
| **Colour from height, not light** | A dark olive root, a yellow-green middle and a pale lime tip. The ramp does the AO and the depth. | Root/tip ramp in `EvoGrass.shader`; low wrap contrast, little rim and translucency. |
| **One narrow hue** | Yellow-green (hue about 0.2–0.25). Variety comes from big soft light and dark blotches, not per-blade randomness. | Base colours moved to yellow-green; the large-scale drift noise is strengthened, per-clump jitter is reduced. |
| **Tufty silhouettes** | Blades grow in spiky tufts, so the horizon edge is jagged. | Blades in tufts, varied heights. |
| **Interaction** | Blades bend away from a moving sphere and stay flattened along its path. | Live push: grass leans away from creatures near the camera (`_EvoGrassPushers`). A persistent trail (a render-texture history) is parked for later. |
| **Soil = root colour** | Where you'd glimpse the ground, it matches the roots. | The ground under grass patches uses the grass root colour. |

### Sheets of tufts

The reference lays its lawn as **sheets**: one mesh holds many tufts and is placed as a single object. Ours does the same:

- One sheet a ground cell (about 0.9 m). Lush has 16 tufts of 20–24 blades, meadow 14 of 18–22, dry 9 of 11–13.
- The tufts are laid by best-candidate sampling, so the far mesh (the first 6–9 tufts, 4–5 broad blades each) covers the same disk.
- The shader thins the sheet to the grass patches. Each vertex carries its tuft's centre (uv1). The patch noise is read there, and tufts outside a patch shrink to nothing.
- The patch threshold rides in the sheet's Y scale. The trees' share comes from the canopy map, as on the ground.
- Result: patch edges are soft at the tuft scale, and draw calls drop. About 3.8k grass instances in view against about 14k for separate clumps, with roughly twice the blades.

## 7. Reference: `69fb2e392370c.jpeg` (forest-edge lawn, visual reference)

Taken for its look only; the "disabled/enabled" label is not the point. What makes it read:

| What you see | Ours |
|---|---|
| **Sun-dappled grass.** Bright lime pools in the sun right beside deep, cool blue-green grass in tree shadow. The shadow colour is saturated, not grey. | The grass receives shadows. Next: shade the grass toward a cool deep green in shadow (not just darker), and check that tree shadows reach the lawn. |
| **Grass melts into the dirt.** Where it thins onto soil the blades turn tan and sparse, so grass and ground read as one painted surface (the right panel). | `_TerrainBlend`: toward a patch's edge the tufts take the ground's dirt colour (`dirtC`). The patch mask is shared, so no colour map is needed. |
| **Wildflowers in drifts.** Dense clusters of tiny white daisies, with red dots and purple spikes, scattered through the grass. | Our flowers are sparse and chunky. Parked: small flower clusters (white-dominant) in the CG style, placed in drifts by noise. |
| **Soft blue-grey rocks.** Low-poly, half sunk, with grass growing up round their feet. | Part of the litter A/B (smooth vs faceted). |
| **Haze between the trunks.** A blue-green depth haze. | Lighting/post phase (parked). |

---

## 8. Tree leaves: painterly leaf cards (2026-12-08)

References: `1rdxrglzqdn61.gif` (a painted stylized tree) and `alex-akins-shaderdemo-trees.jpg`. In both, each crown is a few big soft balls that shade like spheres: bright on top, deep and cool underneath. Each ball has a leafy, feathery outline made of many overlapping leaves, and you never see the ball's geometry.

How we draw it:
- **`MeshBuilder.AddLeafCards`:** every leafy crown piece (`Crown_Round`/`Lobe`/`Flat`, the L-tree crown blobs, the `Bush_*` bodies) is filled with 64–110 small cards. They crowd toward the surface of the piece's ellipsoid, and each takes the ellipsoid's normal, so the piece lights as one ball. Cards are 1.4× the leaf colour, lighter toward the top. The piece itself stays inside at 0.78 scale and 0.7 colour, filling gaps with shade.
- **`EvoVertexLit` `_EVO_FOLIAGE`:**
  - Each card turns to face the camera (the sun in the shadow pass), rotated by its random and rustling slightly.
  - The fragment cuts it into a fan of almond leaves, each with its own shade. The leaf edges are soft under MSAA (`AlphaToMask`).
  - Leaves glow yellow-green when the sun is behind them (`_LeafTrans`), strongest at the card edges. The side away from the sun turns cool blue-green (`_LeafCool`).
  - Depth, DepthNormals and the shadow pass cut the same shapes, so shadows are leafy too.
- **Data:** uv0 = corner xy, size z (0: not a card), random w. The crown core is marked with x 0.3.

Conifer tiers get cards spread over their cone (`AddLeafCards(..., cone: true)`). Needle-shaped cards are still to come. Cactus and pad plants keep their smooth shapes.

## 9. Bark, wood, rock, moss and litter: surface detail (2026-12-08)

The leaf cards made the crowns rich, which left the trunks, logs and ground litter looking like plain clay. Plants and ground cover now carry a surface kind and a grain direction per vertex, in uv1 (`MeshBuilder.SurfaceData`).
- **Parts:** the kind comes from the part's material role (Bark/Twig → bark, Wood, Rock, Litter, Moss, Straw, Earth). The grain is each connected piece's longest direction.
- **Other wood:** L-tree tubes give their own tube direction. Bark pieces in `EvoPlants` default to bark, with the grain along the piece.

The `_EVO_FOLIAGE` path in `EvoVertexLit` draws, in metres and in the plant's own frame:
- **Bark:** long grooves along the grain (a contour of noise stretched about 20× along it) between slightly raised plates, with relief. Patchy moss (`_MossCol`, the moss caps' yellow-green) grows on top of branches and logs and round the foot of upright trunks.
- **Straw:** the same fibres, finer.
- **Cut wood:** fine grain.
- **Rock and earth:** soft mottling, a fine grain with relief, and the odd dark fleck.
- **Fallen leaves:** browning blotches.
- **Moss:** a velvet fuzz with a soft sheen.

The fine detail fades as a pixel grows past it, so it doesn't shimmer in the distance.

## 10. Water: seen-into toon water (2026-12-08)

The sea, lakes and rivers (`EvoWater.shader` and `EvoRiver.shader`) now look *into* the water instead of laying a flat tint over it. The shared code lives in `EvoWaterStyle.hlsl`. It uses URP's depth texture and opaque texture, which are both on in `PC_RPAsset`.

**`EvoWaterUnder`** reads the scene depth under each water pixel and gets two things from it:
- **thickness:** how far the view travels through the water;
- **the bed:** the scene colour, refracted by the ripple normal (`_Bend`). The bend is skipped where it would pull something in front of the water into it.

If the depth texture shows something *in front of* a visible water pixel, the depth and colour buffers disagree. That pixel is treated as deep water ("blind"). Without this, pale rectangles appeared on the sea.

**`EvoWaterSeen`** builds the colour:
- The bed is tinted toward `_Shallow` as it sinks. Caustics play over it where the sun reaches it.
- The bed then fades into the lit water body by `1 - exp(-depth × _Absorb)`.
- That opacity is capped at 0.82, so the bed always shows a little. This is the toon "clear shallow water" read. Fresnel adds up to 0.55 at grazing angles.
- At full opacity the low camera angles turned into flat teal slabs.

**Other surface terms:**
- **Ripples:** `EvoWaterRipple` gives a soft procedural normal (`_Ripple`). It replaces the faceted normals.
- **Contact foam:** `EvoContactFoam` draws a crisp, wobbling rim (`_Rim`) wherever the water touches anything: banks, stones, legs.

**Defaults:**

| Property | Sea/lake | River |
|---|---|---|
| `_Absorb` | 0.45 | 0.55 |
| `_Bend` | 0.04 | 0.04 |
| `_Ripple` | 0.2 | 0.16 |
| `_Rim` | 0.12 | 0.1 |

The existing toon streaks, shore lines and glints are kept on top.

## 11. Creatures: CG skin (2026-12-08)

References: the alien-forest creatures (mottled orange skin with purple and teal patches, a dark body with white spots), the Savage Planet eye-creatures and Spore. The surfaces become rich and "CG". (The shapes were chunky and cartoon-like until §12 replaced them.) The one shape change here was the eyes: bigger (then `ToonEye` 1.4), bulging out of the socket (sunk 0.22 of their radius, not 0.42), with a lighter lid and a clear ring of white round a smaller iris.

**Data per vertex** (`CreatureMesher.ShadeJob`, uploaded in `CreatureForge.Poll`):
- **UV2:** x is cavity, a soft crease darkening from the body's own SDF. It steps out along the normal (`CreatureForge.cavitySteps`, 5 by default, 0 to turn it off), and counts the neighbour group too. y is the part's spec. z is its pattern.
- **UV3:** the body's spot colour (sRGB) and spot amount. The spots are painted per pixel now, not baked into the vertex colour.
- Bodies without this data (prepared meshes) keep the old look.

**Surface kinds**, from the pattern and the spec:

| Kind | How it's chosen | Lighting |
|---|---|---|
| Skin | spotted, striped and plain soft parts | Warm subsurface glow (the skin's own hue at the terminator). Wet skin is glossier. Light passes through the silhouette when the sun is behind. |
| Eye | eye pattern | Wet glass: tight highlight, no wrap, a sky window reflected high in it (always a sparkle). |
| Hard | shell, or a plain part with spec ≥ about 0.55 (teeth, horn, claws, hooves) | Shiny and crisp, no subsurface. |
| Thin | membranes, leaves (fins, frills) | Glows warm when lit from behind. |

**Skin detail** (`EvoSkin.hlsl`):
- **`EvoMottle`:** big soft washes of a third tone (lighter, hue-turned), plus a motif in the spot colour chosen by the lineage variant: blotches with darker rims and freckles, rosettes, or pale speckle on a deeper body.
- **`EvoPoreH`:** fine pits and bumps on bare skin; less under fur and feathers.
- Creases are darker and warmer. Pastel skins get a saturation lift; vivid ones don't.
- All detail fades with the pixel's footprint.

**Knobs** (creature material, `EvoReplayDirector`): `_ChromaCap` 0.7, `_SkinDetail` 1, `_SkinScale` 0.9, `_Rim` 0.35, `_MottleK`, `_PoreK`, `_CavityK`, `_EyeGloss`, `_Transmit`, `_SkinSss`.
**Debug:** `EvoIdleShots -evoCgDebug 1|2|3` shows cavity, surface kind, or spot colour.

## 12. Creatures: anatomy after the alien concepts (2026-12-13)

References: `Inspo/creatures` (an alien beaked strider, a sheet of 25 armoured beasts, a sheet of alien fauna). The cartoon proportions (big head and eyes, short chunky limbs, sprawl) are dropped. Drawing only: the sim's sizes and strengths are unchanged.

- **Proportions** (`CreatureBuilder`): `HeadK` 0.78 (hunters up to +12%), `EyeK` 0.85, `BodyLenK` 0.85 with `GirthK` 0.9 (a shorter, slimmer trunk), `LimbK` 1.05, `LegThK` 1.4 on legs (with stouter shins in Hoof, Talon and Strider; Column takes 0.72 back), `TailK` 1.3, `LegK` 1.45 (legs drawn 1.45x their gene length; the den studio corrects by ratio, so it still works), `TailLenK` 1.4 (`CreatureChains`).
- **Stance:** `CreatureBuilder.Sprawl` sets sprawl from leg length against trunk girth. The old `1.45 - 0.6 leg_len` could never reach upright. Founders now stand; only short-legged bodies crawl.
- **Legs:** a new `Strider` design: digitigrade, with a muscled thigh, a slim shin, a raised heel and dark claws. Front pairs bend back at the elbow. It is favoured by long legs and by leg chains of 3-4 segments, and the last segment sets the heel height.
- **Slope:** `CreaturePose` tilts the trunk so each end's hips sit where its own legs hold them (a giraffe's slope from longer front legs, max 0.35 rad). `Leg` lets a long leg take up a raised hip before it crouches.
- **Trunk:** a hump term (girth_bias, front/hind leg ratio, lineage taste) gives a shoulder hump over a deep chest with slim hips, or heavy haunches. Hunters get a tucked waist.
- **Neck:** an arched quadratic curve from the upper chest, 4 cones. Its length comes from neck_len (up to about 1.2 trunk half-lengths beyond the chest). Carriage: upright grazers carry the head low, hunters level, long necks high; lineage taste tips it. The chin is kept off the ground.
- **Heads** (`HeadDesign`, lineage taste 0.7): Muzzle (snout 0.6-1.7 head radii by mouth), Beak (horn, upper and lower halves, drooping, no teeth), Shovel (flat, wide), Tusked (curved tusks out of the lower jaw), Blunt (a big deep skull, short face).
- **Coat** (`CreatureCoat.cs`, paint rows): every body has a pale belly, throat and chin (countershading `c.cs` 0.35-0.9 by lineage, stronger on swimmers). `CoatDesign` adds markings: a dark Saddle or a Dorsal stripe; Bands across the back only on well-camouflaged hunters (stripes read as a warning, so they stay rare). The CG skin's mottle still draws on top.
- **Back parts follow the spine:** spikes, plates, studs and quills stand on `BackTop` (the real back line, hump included), or on the shell when there is one. A new `Sail` spike design: neural spines tallest mid-back, with striped skin scalloped between them. Plates are taller, with points. Banded shells hug the trunk band by band, and every shell is raised to cover a hump.

**Tools:** `_claude_scratch/chainshots/zoo.sh <out.png>` compiles and renders the anatomy zoo (founders, stretched plans, each head and coat design, evolved genomes) with `sdfrender` (paint rows now shown). `side.py rows_zoo.json out.png 5 title` renders side silhouettes. `_claude_scratch/anatomy/` holds the pre-change source backup and the studio/idle A/B scripts (`studio.ps1 -k N -out name [-old 1]`, `idleab.ps1`).
- **Leg-to-body ratios**, measured against the references with `_claude_scratch/chainshots/measure.py` (belly clearance / trunk depth, trunk length / hip height, shin and thigh / trunk depth). The references run 0.5-1.0 clearance for typical beasts, ~1.7 for the beaked strider and 0.2-0.4 for heavies, with shins 0.2-0.3 and thighs ~0.5. Now: founder grazer 0.76, typical 1.0, long-legged 1.6, heavy 0.17; shins ~0.2, thighs 0.4-0.6. (Before: 0.5 / 1.1 / 0.12, shins ~0.1.)
- **Regions:** colour and texture change over the body.
  - *Texture* (`CreatureCoat.RegionSkin` / `RegionSurface`, applied per group and per vertex in `CreatureForge.Poll`): lower legs get lizard scutes (a furry or feathered body on scaly shanks) and are coarser. The belly's grain is finer.
  - *Pattern:* the spots and mottling (UV3.w) sit on the back and fade to a plain belly (10%) and down the legs. Poison warning stripes (`CreatureMesher.Surface`, PatWarn) fade to 25% on the belly and get the belly lightening. They show only on the truly poisonous: skin toxin, i.e. poison_skin above the gut tolerance of 0.6 (`SimTables.SkinToxin` > 0.1), which costs dear upkeep in the sim.
  - *Colour* (`RegionTones`, lineage taste 20-22): lower-leg stockings (dark for most, pale or faint for some), a tail darkening to its tip, and sometimes a darker face (snout and jaw). Hooves, claws and nails keep their own colours.

### 12b. Critic pass (2026-12-13)
A critic agent reviewed six rounds of the zoo against the references (`_claude_scratch/critic/round0..6.png`; `round.sh N` renders a round). Its score went from 3/10 to about 6/10, and it judged proportions to be at diminishing returns. What changed:
- **Trunk:** chest about 1.3-1.4x the hip depth, waist about 0.6 of the chest, and the front falls away ahead of the shoulders so the neck leaves the upper chest with a throat under it. Fat widens the trunk more than it deepens it (a heavy is broad, not a ball). The belly clearance stays at 0.22·by; raising it lifted every deep chest into the same ramp.
- **Legs:** a muscle mass sunk into the flank above each hip (`Leg`): the haunch tilted along a forward thigh, the shoulder blade tilted back. Generated bodies get front elbows bent back and wrist under the shoulder, and hind knees forward (Hoof, Talon, Padded), with a knee knob. Generated Hoof legs have a low fetlock, a forward pastern and a short flared hoof (not a boot); the front upper arm is 0.85x the thigh. Padded feet are long and narrow, with longer toes. Column legs are 0.6 th, tapering into a pillar.
- **Leg floor:** on generated bodies `lh` is never much under 1.6·br (sprawlers 1.1·br): below it, a leg grows at a quarter rate.
- **Player's line (bp):** keeps the round-0 knee and hoof points and has no leg floor. The den studio fits by drawn/wanted ratio along the chain's forward-bending joints; with both, the studio check stays at mean 2.0% / max 10.2%.
- **Neck:** the chord sits about 0.3 rad up, and the bow (0.55 + 0.25 neck_len) makes it leave the chest steeply and come into the head flatter. It is longer (0.55 bl base) and slimmer (root 0.72 of the chest node, quick taper). Hunters carry it lower and shorter with less bow, and fat bodies lower still.
- **Head:** `HeadK` 0.9; the skull is pitched 0.22 rad nose-down (`OnHead` follows the rotation) and the snout dropped 0.4.
- **Tail:** leaves 17° below the back line and curves up 5° per segment. Radius is 0.48·br·0.8^s, there are no joint knuckles on tails, and `TailLenK` is 1.6.
- **Sail/plates:** span the back from withers to tail root, tallest about a third back from the shoulders, bases sunk 0.15-0.18·br. Plates lean out alternately.
- **Still open (features, not proportions):** a wider range of ratios between creatures (leg/trunk 0.35-1.8, trunk length/depth 1.4-3.5, fore/hind 0.8-1.4), unusual joint layouts (all knees forward, long front limbs), feelers with bulb tips, necks rooted low or none, and head shapes beyond a snout on a ball.

### 12c. Form genes: continuous generators instead of design menus (2026-12-13)
The head, the row on the back, horns, ears and the frill are no longer picked from `CreatureDesigns` menus, which flipped
from one design to the next as genes drifted. 21 **form genes** (`SimTables.FORM`, indices 185..205, -1..1, start 0)
drive continuous generators (`Runtime/CreatureForm.cs`). The part genes (spikes, horns, ears, frill) still say *how much*
there is; the form genes say *what shape* it takes.
- **Neutral in the sim**: excluded from species detection, crossed and mutated off their own hash stream (`prSeed`), so
  runs stay bit-identical to before (checked: census identical). Genes that could later matter are marked
  "Could be functional" in SimTables.
- **Body grammar**: neck_root (an S-neck from low on the chest .. straight off the withers), neck_len down to no neck,
  knees (either pair can reverse: `CreatureForm.KneeSign`), hump, pinch (a segmented waist).
- **Skull**: skull_len, snout, hook, jaw (tusks on heavy plant-eater jaws), crest, cheek, keratin (lips and teeth ..
  toothless horn beak).
- **Back row**: count, span, peak, flat (spine .. staggered plate), web (skin between them: a sail), curl; a full count
  of thin spines spreads down the flanks as quills. Never drawn smaller than about a third of the trunk depth.
- **Head growths**: pierce-dominant head chains are horns (curl, flat palm, branching tines, keratin colour); ears are
  one blade (flat: narrow .. broad fan; curl: upright .. sideways; branch: tuft; frill_web: thin membrane); the frill is a
  ring of spokes (count from row_count) webbed from bare spines to a solid eye-spotted shield.
- Runs from before the form genes read 0 for all of them; a lineage taste (`CreatureLayout.Taste`, keys from 40) is
  mixed in so they still differ by lineage. The HUD's design text is `CreatureForm.Describe` + the remaining menus.
- Not on the player's line (`bp != null`): knees and horn bends keep the studio's measured joints.
- Round 2 (critic): founders spread ±0.9 per form gene, mutation 10% of range. Pitch: bodies on 2+ leg pairs stay within
  `CreaturePose.MaxQuad` (0.44 rad), slope included. Loose arms fold against the chest. Head chains (trunks, horns)
  stop short of the ground (no bridges); a grasping trunk hangs from the snout. Size floors: plates from the drawn trunk
  depth; ears at least 0.4 wide; frill at least 0.8 of the skull and tilted back 35°; horn tines at least a third of
  the horn. Long snouts end in a nose pad.
- Rounds 16-21 (critic: "diminishing returns for shape and pose", 2026-12-13):
  - Legs stand under the weight (`CreatureChains.SpreadUnderWeight`): a lone pair goes under the middle; a set bunched
    at one end spans haunch to chest.
  - One stubby pair lies belly-down like a seal.
  - Short evolved pairs stand: the body slopes to them and the leg stretches.
  - Capped trunks slim in proportion.
  - Legless bodies are wide crawlers with splayed paddles.
  - Plates are a spaced row of pointed blades about half the trunk's depth; a bare frill has 5 solid spines.
  - The next lever for alien-ness is surface (pattern, colour zoning, glowing tips), not geometry.

### 12d. In-game surface pass (2026-12-13)
Critic rounds on in-game renders (EvoCoverShots, `genomes=` file), scored against the concepts: anatomy / variety / alien-ness 6/6/4 → 6/6/6.
- **Colour:**
  - body hue squeezed off green and teal (`MakePalette`: h' = frac(0.55 + 0.63h));
  - a deep back (value 0.4-0.7) over a pale belly slab up to mid-flank (`Countershade`). The old narrow ellipsoid never reached the flanks, and the sun shades the underside, so the split must be wide.
- **Markings:**
  - no plain coats;
  - bands are crisp: a paint row's r[21] is its soft-edge share (default 0.45);
  - dark lower legs and tail tips on most lineages;
  - a fine mottle only (`spotAmount` 0.2-0.5).
- **Hide and eyes:** fur weight is ×0.3, so smooth hide or scales read alien while plush reads as a stuffed toy. Eyes are small (EyeK 0.46), set high and forward, with a thin lid.
- **Face:**
  - a long, low skull (1.3 × 0.74 hr);
  - a hard keratin rim along the mouth and a dark keratin snout tip;
  - a narrower snout and shallower jaw;
  - a dark mask through the eyes (a crown cap on short heads); paint never covers an eye.
- **Glow:**
  - `tipGlow` (Taste 23) gives about 2 in 3 lineages glowing beads on feeler, frill and spine tips, plus a row of 6-12 flank freckles (`FlankSpots`);
  - beads are at least 0.2 hr at emission 3 (the vertex cap), on a thin dark cup.
- **Legs (critic legs-only rounds: set 5.4 → 6.0, "solved"):**
  - Feet sit under the chest and haunch: `SpreadUnderWeight` makes a leg set span at least ±0.75 bl.
  - Hoof legs taper from the thigh (root capped at 0.7 of the local trunk half-depth) to the shin (0.5 → 0.32) to the cannon (0.3).
  - Joint knobs are about 1.3x the bone. The hock or wrist bends at least 25°: a forward knee rakes back to a hock at 0.3 of leg height; a backward knee runs forward to a wrist at 0.24. A forward-kneed fore leg bends less and keeps its hoof under the shoulder.
  - Hooves are low wedges with a flat sole.
  - Column legs taper to a wrist bulge, then flare to the pad. Padded legs get an ankle and a foot at least 0.17 of the leg.
  - Jointed legs have the upper segment twice the lower, with the feet in at 0.28 L.
  - Stockings are one soft paint row per shin (edge 1.0, fading past the knee). Paint only colours skin, so hooves and claws keep theirs.
- **Still open (optional):** the strider/biped knee knob (≥1.3x) and thigh:shin (≥1.8); the hulk's framing.

## 13. The floor: close-up materials (2026-12-27)

The planet's ground read as flat clay up close. It now has six tiling materials (soil, sand, thatch, leaf litter, rock, gravel) that carry **no colour**: only tone, height and slope. Colour stays the palette's and the biome's.
- **Files:** `Resources/EvoGroundTex/*.bytes`, made by object-gen `models/evo/ground_textures.py <out folder>` (rename .png to .bytes); loaded by `EvoGroundTex`; drawn by `EvoGroundMat.hlsl`. `_EvoGroundTexOn` 0 gives the old look.
- **Drawn, not photographed:** broad soft planes, a few clean shapes (cracks, whole stones), no fine grain. Grass ground and woodland floor are soft cushions only: **no strokes, stripes or drawn leaves** (both tried, both hated). Far grass keeps to broad patches, since fine noise turns to streaks on a slope seen flat. The rock is the reference; a first photo-like set was rejected as too realistic.
- **Transitions** go by height: grass thatch fills the hollows first, stones stand out of the soil. No soft cross-fades.
- **Far off** the country breaks into 2-5 m clumps, with the greens greyed, so hills don't look airbrushed.
- **Moss** is olive, not lime, darker at the foot. Stones are neutral grey. Planet only: the tide pool keeps its own.
- **Test:** `EvoTerraShots -evoGround <tag>` (8 places, near/mid/far at fixed cameras).

### Sun rays (trial)

`EvoSunRays` walks each line of sight through the sun's shadow map. Director fields `sunRays` and `sunRaysStrength`.
- A beam shows only where dark air lies beside it: even haze over open land just bleaches the picture.
- Keep it very slight: a hint of gold beside shade, no haze (`haze` 0). The first, thicker version was too much.
