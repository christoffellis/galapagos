using System;
using UnityEngine;

namespace EvolutionReplay
{
    public enum HutRoof { Grass, Reed, Leaf, Hide, Bark, Turf, Clay }
    public enum HutWall { Daub, Wattle, Stone, Hide, Reed, Bark }
    /// <summary>The styles you can have your village built in: as the land and its people have it, or any of these.</summary>
    public enum CampStyle { Local, Grass, Reed, Leaf, Hide, Bark, Stone, Mud }
    public enum HutCrown { Topknot, Poles, SmokeHole, Spire }

    /// <summary>A hut's sliders: every hut is made from these (CampHut), so a village's huts are kin but no two alike.</summary>
    [Serializable]
    public struct HutShape
    {
        [Range(0.75f, 1.35f)] public float size;
        [Tooltip("The floor plan: 0 round .. 1 squared off")] [Range(0, 1)] public float square;
        [Tooltip("Longer than it's wide (1 = as wide as long)")] [Range(1, 1.7f)] public float oval;
        [Tooltip("The wall's height, metres (0: the roof comes down to the ground)")] [Range(0, 1.1f)] public float wall;
        [Tooltip("-1 the wall leans in .. 1 it bellies out")] [Range(-1, 1)] public float bulge;
        [Tooltip("The roof's curve: -1 a swooping spire .. 0 a straight cone .. 1 a dome")] [Range(-1, 1)] public float roofCurve;
        [Tooltip("The roof's height over its half-width")] [Range(0.4f, 1.8f)] public float pitch;
        [Tooltip("How far the eaves hang out, metres")] [Range(0, 0.45f)] public float eave;
        [Tooltip("How far the top leans, metres")] [Range(-0.4f, 0.4f)] public float lean;
        [Tooltip("0 trim .. 1 shaggy")] [Range(0, 1)] public float shag;
        [Tooltip("How far the entrance reaches out, metres")] [Range(0, 0.7f)] public float porch;
        [Range(0.55f, 1f)] public float door;
        public HutCrown crown;
        [Tooltip("0 whole, 1 one side stripped to its ribs for new roofing, 2 a lean-to, open at the front")] [Range(0, 2)] public int kind;
        [Tooltip("The doorway's frame: 0 the people's own (bones, a bent pole), 1 two posts and a beam, 2 piled stones and a slab")] [Range(0, 2)] public int frame;

        public static HutShape Default => new HutShape { size = 1f, oval = 1f, wall = 0.7f, bulge = 0.2f, roofCurve = 0.4f, pitch = 0.85f, eave = 0.2f, shag = 0.5f, porch = 0.2f, door = 0.78f };

        /// <summary>One of a village's huts: this shape, a little off it every way.</summary>
        /// <summary>role: 0 a family's, 1 the long house many share, 2 a small store, 3 a tall old one, 4 one being roofed again, 5 a lean-to.</summary>
        /// <summary>At least how weathered it is, 0 new .. 1 old and browned.</summary>
        public float old;
        public HutShape Kin(int seed, int role = 0)
        {
            var r = new System.Random(seed * 7919 + 13); float J(float a) => ((float)r.NextDouble() * 2f - 1f) * a;
            var h = this;
            h.size = Mathf.Clamp(size * (1f + J(0.2f)), 0.75f, 1.35f); h.square = Mathf.Clamp01(square + J(0.15f)); h.oval = Mathf.Clamp(oval + J(0.2f), 1f, 1.7f);
            if (wall > 0.05f) h.wall = Mathf.Clamp(wall + J(0.18f), 0.2f, 1.1f);
            h.bulge = Mathf.Clamp(bulge + J(0.25f), -1f, 1f); h.roofCurve = Mathf.Clamp(roofCurve + J(0.32f), -1f, 1f); h.pitch = Mathf.Clamp(pitch * (1f + J(0.2f)), 0.4f, 1.8f);
            h.eave = Mathf.Clamp(eave + J(0.06f), 0f, 0.45f); h.lean = lean + J(0.16f); h.shag = Mathf.Clamp01(shag + J(0.2f)); h.porch = Mathf.Clamp(porch + J(0.1f), 0f, 0.7f);
            h.door = Mathf.Clamp(door + J(0.14f), 0.58f, 1f);
            if (r.NextDouble() < 0.25) h.crown = (HutCrown)r.Next(3);
            h.size = Mathf.Min(h.size, 1.08f);
            if (role == 1) { h.size = Mathf.Clamp(size * 1.24f, 1.15f, 1.3f); h.oval = 1.62f; h.square = Mathf.Max(h.square, 0.35f); h.pitch = Mathf.Max(0.42f, h.pitch * 0.82f); h.porch = Mathf.Max(h.porch, 0.25f); h.door = Mathf.Max(h.door, 0.88f); h.lean = 0f; h.old = 0.45f; h.crown = HutCrown.SmokeHole; }
            else if (role == 2) { h.size = 0.75f; h.oval = 1f; h.porch = 0f; h.door = 0.66f; h.pitch = Mathf.Min(1.8f, h.pitch * 1.15f); }
            else if (role == 3) { h.size = Mathf.Min(1.2f, size * 1.12f); h.oval = Mathf.Min(h.oval, 1.15f); h.pitch = Mathf.Min(1.8f, h.pitch * 1.42f); h.old = 1f; h.lean += h.lean < 0f ? -0.12f : 0.12f; h.shag = Mathf.Min(1f, h.shag + 0.3f); }
            double fr = r.NextDouble(); h.frame = role == 1 ? 0 : fr < 0.4 ? 0 : fr < 0.72 ? 1 : 2; h.kind = role == 4 ? 1 : role == 5 ? 2 : 0;
            if (wall > 0.05f && wall < 0.7f && role != 1) h.wall = Mathf.Clamp(h.wall + J(0.14f), 0.2f, 0.75f);       // (some on a low footing, some on a tall one)
            if (role == 4) { h.crown = HutCrown.Poles; h.lean = 0f; }
            return h;
        }
    }

    /// <summary>What a home's surroundings and its people's way of life give them to build with (0 none .. 1 plenty).</summary>
    public struct CampPlace
    {
        public float wood, conifer, broadleaf, water, dry, warmth, stone;    // water: how near; warmth: 0 frozen .. 1 hot
        public Vector3 diet;                                                 // plant eater, hunter, scavenger shares
        public Color leaf, body;                                             // the local leaves' colour, the people's own
        public float bodySize; public int seed;
    }

    /// <summary>How a people builds: what they build with (what grows or lies round their home, and what they bring home), the shape
    /// their huts take, and their own colours. The rules follow what people have built in such places:
    /// treeless cold and hunting: bone frames under hides (Mezhyrich, Ukraine, ~18,000 years ago; the hides are inferred);
    /// cold with trees: bark under turf, low and round (the Sami goahti); warm forest: big leaves lapped over bent
    /// saplings (the Baka mongulu); waterside: branches with reed and grass (Ohalo II, ~23,000 years ago); hot and dry:
    /// thick mud, tall, a vent at the top (Musgum houses); open grassland: grass thatch over a wattle and daub wall.
    /// Beds: sedge with a layer of leaves on top (Sibudu, ~77,000 years ago).</summary>
    public sealed class CampCulture
    {
        public HutRoof roof; public HutWall wall; public bool boneFrame; public HutShape shape = HutShape.Default;
        public Color straw, reed, leaf, bark, mud, earth, hide, stone, pole, cord, bone, paint, paint2, turf;
        /// <summary>The tribe's chosen colour: a dyed band round every roof (null: none chosen).</summary>
        public Color? dyed;
        public int motif, toes = 4, seed; public Vector3 diet;
        public string why;
        /// <summary>One number for everything a mesh depends on: camps with the same key share meshes.</summary>
        public int Key;

        static Color H(string h) { ColorUtility.TryParseHtmlString(h, out var c); return c; }
        static float Ramp(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        /// <summary>The same materials after some seasons' weather: each hut its own age (straw greys, bark silvers, hides darken).</summary>
        public CampCulture Aged(int s)
        {
            var r = new System.Random(s * 977 + 3); float J(float a) => ((float)r.NextDouble() * 2f - 1f) * a; var c = (CampCulture)MemberwiseClone(); float old = (float)r.NextDouble();
            Color A(Color x, Color grey, float k) { var y = Color.Lerp(x, grey, k * old) * (1f + J(0.09f)); y.a = 1f; return y; }
            c.straw = A(straw, H("#8a7f6c"), 0.6f); c.reed = A(reed, H("#7f7c68"), 0.55f); c.leaf = A(leaf, H("#8a6f3e"), 0.5f); c.bark = A(bark, H("#8f877c"), 0.5f); c.hide = A(hide, H("#6b4c38"), 0.5f);
            c.turf = A(turf, H("#857d48"), 0.45f); c.mud = A(mud, H("#c2a07a"), 0.35f); c.pole = A(pole, H("#8d8579"), 0.4f);
            return c;
        }

        public const int Styles = 8;
        /// <summary>A people's way of building (`own`), in another style and with other paint (`body`; null: their own colours).
        /// A style is what a people in that kind of country would build; the trimmings stay this people's.</summary>
        public static CampCulture Styled(CampCulture own, CampStyle style, Color? body)
        {
            if (own == null || (style == CampStyle.Local && body == null)) return own;
            CampCulture c;
            if (style == CampStyle.Local) c = (CampCulture)own.MemberwiseClone();
            else
            {
                CampPlace P(int seed, float wood, float con, float bro, float water, float dry, float warm, float hunt, string leaf, float stone = 0.3f) =>
                    new CampPlace { seed = seed, wood = wood, conifer = con, broadleaf = bro, water = water, dry = dry, warmth = warm, stone = stone, diet = new Vector3(1f - hunt, hunt, 0f), leaf = H(leaf), body = Color.gray, bodySize = 1f };
                c = style switch
                {
                    CampStyle.Grass => Of(P(3, 0.3f, 0f, 0.3f, 0.1f, 0.35f, 0.55f, 0.05f, "#547838"), HutRoof.Grass),
                    CampStyle.Reed => Of(P(4, 0.3f, 0f, 0.2f, 1f, 0.1f, 0.55f, 0.1f, "#547838"), HutRoof.Reed),
                    CampStyle.Leaf => Of(P(5, 1f, 0f, 1f, 0.2f, 0f, 0.75f, 0.1f, "#547838"), HutRoof.Leaf),
                    CampStyle.Hide => Of(P(6, 0.05f, 0.05f, 0f, 0f, 0.3f, 0.25f, 0.9f, "#1f5c42"), HutRoof.Hide),
                    CampStyle.Bark => Of(P(9, 1f, 1f, 0f, 0.1f, 0.1f, 0.45f, 0.2f, "#1f5c42"), HutRoof.Bark),
                    CampStyle.Stone => Of(P(2, 0.45f, 0.5f, 0f, 0.1f, 0.1f, 0.2f, 0.1f, "#1f5c42", 0.6f), HutRoof.Turf),
                    _ => Of(P(8, 0.05f, 0f, 0f, 0f, 0.95f, 0.85f, 0.1f, "#8c8547"), HutRoof.Clay),
                };
                if (style == CampStyle.Mud) c.mud = H("#96705a");
                c.diet = own.diet; c.motif = own.motif; c.toes = own.toes; c.earth = own.earth; c.paint = own.paint; c.paint2 = own.paint2; c.shape.size = Mathf.Lerp(c.shape.size, own.shape.size, 0.5f);
            }
            if (body is Color b) { c.Paint(b); c.dyed = b; }
            unchecked { c.Key = ((own.Key * 31 + (int)style) * 31 + (body == null ? 0 : ((Color32)body.Value).r * 65536 + ((Color32)body.Value).g * 256 + ((Color32)body.Value).b)) * 31 + 7; }
            return c;
        }

        void Paint(Color body)
        {
            Color.RGBToHSV(body, out float bh, out float bs, out float bv);
            paint = Color.HSVToRGB(bh, Mathf.Clamp(bs * 0.85f, 0.25f, 0.72f), Mathf.Clamp(bv * 0.85f, 0.35f, 0.72f));
            paint2 = bv > 0.55f && bs < 0.3f ? H("#3b302b") : H("#e2d6bd");
        }

        public static CampCulture Of(in CampPlace p, HutRoof? force = null)
        {
            var r = new System.Random(p.seed * 31 + 5); float J(float a) => ((float)r.NextDouble() * 2f - 1f) * a;
            float cold = 1f - Ramp(0.3f, 0.5f, p.warmth), hot = Ramp(0.62f, 0.85f, p.warmth), hunter = p.diet.y + 0.5f * p.diet.z;
            var c = new CampCulture { seed = p.seed, diet = p.diet };
            // what there is to roof with
            float[] roof = { (0.55f + 0.25f * p.dry) * (1f - 0.55f * cold) * (1f - 0.45f * p.broadleaf), 0.95f * p.water * (1f - 0.6f * cold), 0.95f * p.broadleaf * (1f - cold) * (1f - 0.6f * p.dry),
                             0.95f * hunter * (0.55f + 0.45f * cold + 0.2f * (1f - p.wood)), 0.72f * p.wood * p.conifer * (1f - hot), 0.85f * cold * (1f - 0.7f * p.dry) };
            c.roof = HutRoof.Grass; float best = -1f;
            for (int i = 0; i < roof.Length; i++) { float s = roof[i] + J(0.14f); if (s > best) { best = s; c.roof = (HutRoof)i; } }
            if (force is HutRoof fr) c.roof = fr;
            c.boneFrame = hunter > 0.45f && (p.wood < 0.35f || cold > 0.5f || r.NextDouble() < 0.35);
            // and to wall with
            c.wall = c.roof == HutRoof.Hide ? HutWall.Hide : c.roof == HutRoof.Turf ? HutWall.Stone : c.roof == HutRoof.Bark ? (r.NextDouble() < 0.5 ? HutWall.Bark : HutWall.Wattle)
                   : c.roof == HutRoof.Reed ? (r.NextDouble() < 0.6 ? HutWall.Reed : HutWall.Wattle) : p.dry > 0.55f || c.roof == HutRoof.Clay ? HutWall.Daub
                   : p.stone > 0.65f ? HutWall.Stone : c.roof == HutRoof.Leaf ? HutWall.Wattle : r.NextDouble() < 0.65 ? HutWall.Daub : HutWall.Wattle;
            var h = HutShape.Default;
            h.square = Mathf.Clamp01(0.1f + J(0.25f)); h.oval = 1.08f + Mathf.Abs(J(0.22f)); h.lean = J(0.12f); h.bulge = 0.2f + J(0.5f); h.shag = 0.5f + J(0.35f);
            h.crown = (HutCrown)r.Next(4);
            switch (c.roof)
            {
                case HutRoof.Grass: h.roofCurve = Mathf.Lerp(-0.35f, 0.75f, p.dry) + J(0.4f); h.pitch = Mathf.Lerp(1.15f, 0.85f, p.dry) + J(0.15f); h.wall = 0.68f + J(0.15f); h.eave = 0.26f + J(0.1f); break;   // wet: steeper, sheds rain
                case HutRoof.Reed: h.roofCurve = 0.75f + J(0.25f); h.pitch = 1f + J(0.15f); h.wall = 0.5f + J(0.2f); h.oval = 1.38f + J(0.15f); h.square = 0.35f; h.eave = 0.14f; h.porch = 0.4f; break;      // long arched reed house
                case HutRoof.Leaf: h.roofCurve = 0.8f + J(0.2f); h.pitch = 0.95f + J(0.12f); h.wall = r.NextDouble() < 0.6 ? 0f : 0.45f; h.eave = 0.12f; h.shag = 0.7f; h.crown = HutCrown.Topknot; h.porch = 0.3f; break;
                case HutRoof.Hide: h.roofCurve = Mathf.Lerp(-0.1f, 0.6f, cold) + J(0.3f); h.pitch = 1.15f + J(0.2f); h.wall = cold > 0.5f ? 0.35f : 0f; h.eave = 0.03f; h.square = 0f; h.crown = HutCrown.Poles; break;
                case HutRoof.Bark: h.roofCurve = -0.1f + J(0.2f); h.pitch = 1.25f + J(0.15f); h.wall = r.NextDouble() < 0.5 ? 0f : 0.45f; h.eave = 0.1f; h.crown = HutCrown.Poles; break;
                case HutRoof.Turf: h.roofCurve = 0.45f + J(0.4f); h.pitch = 0.9f + J(0.16f); h.wall = 0.42f + J(0.12f); h.eave = 0.08f; h.crown = HutCrown.SmokeHole; h.porch = 0.2f; break;
                case HutRoof.Clay: h.square = 0f; break;
            }
            if (c.wall == HutWall.Daub && hot > 0.4f && p.dry > 0.55f) { h.wall = 1.08f; h.bulge = 0.45f + J(0.2f); h.eave = 0.1f; h.pitch = 0.58f + J(0.1f); h.roofCurve = 0.55f + J(0.3f); h.crown = HutCrown.SmokeHole; }      // mostly wall, a cap of thatch
            if (c.roof == HutRoof.Turf && !c.boneFrame) { h.wall = 0.82f + J(0.1f); h.pitch = 0.52f + J(0.08f); h.roofCurve = 0.4f + J(0.2f); h.porch = 0.25f; }      // a house of stone under a low mossy roof
            if (c.roof == HutRoof.Clay) { h.wall = 0.85f; h.bulge = 0.35f; h.eave = 0f; h.pitch = 0.82f; h.roofCurve = 0.85f; h.lean = 0f; h.crown = HutCrown.SmokeHole; }      // one smooth shell of mud, foot to top
            h.size = Mathf.Clamp(0.95f + 0.12f * (p.bodySize - 1f) + J(0.06f), 0.85f, 1.2f);
            c.shape = h;
            // colours: the materials', aged by the weather; paint in the people's own two colours
            c.straw = Color.Lerp(H("#a3987a"), H("#b89f76"), p.dry) * (1f + J(0.08f)); c.reed = Color.Lerp(H("#a39f74"), H("#8b9168"), p.water);
            c.leaf = Color.Lerp(p.leaf, H("#7d7a45"), 0.3f); c.turf = Color.Lerp(p.leaf, c.boneFrame ? H("#5f8a50") : H("#4f6b45"), 0.85f); c.bark = p.conifer > 0.5f ? H("#7b6250") : H("#8c8071");
            c.mud = Color.Lerp(H("#7f6d5b"), H("#c9a27a"), Mathf.Clamp01(p.dry + J(0.2f))); c.earth = H("#6d5946"); c.stone = H("#8d8c88");
            c.hide = new[] { H("#a88562"), H("#8d6f57"), H("#b99f7e") }[r.Next(3)]; c.pole = p.conifer > 0.5f ? H("#7a614d") : H("#87735c"); c.cord = H("#6b5138"); c.bone = H("#dccfb1");
            c.Paint(p.body); Color.RGBToHSV(p.body, out float bh, out _, out _);
            c.motif = r.Next(4); c.toes = 3 + r.Next(3);
            c.straw.a = c.leaf.a = c.turf.a = 1f;
            c.why = $"{c.roof} roof, {c.wall} walls{(c.boneFrame ? ", bone frame" : "")} (wood {p.wood:F2} conifer {p.conifer:F2} broadleaf {p.broadleaf:F2} water {p.water:F2} dry {p.dry:F2} warmth {p.warmth:F2} hunter {hunter:F2})";
            unchecked { int k = 17; foreach (float f in new[] { (float)p.seed, (int)c.roof, (int)c.wall, c.boneFrame ? 1 : 0, Mathf.Round(c.leaf.r * 24), Mathf.Round(c.leaf.g * 24), Mathf.Round(c.leaf.b * 24), Mathf.Round(bh * 24) }) k = k * 31 + f.GetHashCode(); c.Key = k; }
            return c;
        }
    }
}
