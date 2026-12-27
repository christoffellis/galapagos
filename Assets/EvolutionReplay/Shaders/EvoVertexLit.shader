// Soft, clay-like lit shader for the evolution replay: creatures, terrain and plants.
// Albedo comes from vertex colours (stored sRGB); vertex alpha is glow (emissive).
// Wrap lighting + sky/ground ambient + rim + a soft highlight, soft main-light shadows, SSAO, fog.
// Works with GPU instancing (Graphics.RenderMeshInstanced) and with plain MeshRenderers.
Shader "Evolution/VertexLit"
{
    Properties
    {
        _Smoothness ("Highlight", Range(0, 1)) = 0.45
        _Wrap ("Wrap lighting", Range(0, 1)) = 0.35
        _LeafCool ("Foliage: cool shade away from the sun", Range(0, 1)) = 0.8
        _LeafTrans ("Foliage: sun through the leaves", Range(0, 3)) = 0.9
        _MossCol ("Moss on bark", Color) = (0.45, 0.62, 0.22, 1)
        _Rim ("Rim light", Range(0, 1)) = 0.25
        _GlowBoost ("Glow strength", Range(0, 10)) = 3
        _NoBurn ("Doesn't burn (smoke, embers, craters)", Float) = 0
        [Header(Creatures (_EVO_SKIN))]
        _ChromaCap ("Colour intensity cap (1 = off)", Range(0.2, 1)) = 1
        _SkinDetail ("Skin pattern strength", Range(0, 1)) = 1
        _SkinScale ("Skin pattern scale", Range(0.3, 2)) = 1
        _MottleK ("CG skin: mottling", Range(0, 1.5)) = 1
        _PoreK ("CG skin: pores", Range(0, 2)) = 1
        _CavityK ("CG skin: crease darkening", Range(0, 1)) = 0.85
        _EyeGloss ("CG skin: eye gloss", Range(0, 1.5)) = 1
        _Transmit ("CG skin: light through thin parts", Range(0, 2)) = 1
        _SkinSss ("CG skin: subsurface", Range(0, 1)) = 0.45
        [Header(Imported models (_EVO_TEXTURED))]
        _BaseMap ("Texture", 2D) = "white" {}
        _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        _Tint ("Gene tint (a = amount)", Color) = (1, 1, 1, 0)
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        [Header(Pond veil fins)]
        _EvoVeil ("Veil: 0 off, 1 body without membranes, 2 membranes only (see-through)", Float) = 0
        _VeilAlpha ("Veil: opacity face-on / edge-on", Vector) = (0.3, 0.55, 0, 0)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst blend", Float) = 0
        _ZWrite ("ZWrite", Float) = 1
        _A2C ("Alpha to coverage", Float) = 1
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "EvoInstProps.hlsl"
    #include "EvoCoverFade.hlsl"
    #include "EvoCurve.hlsl"
    #include "EvoFlex.hlsl"

    CBUFFER_START(UnityPerMaterial)
        half _Smoothness;
        half _Wrap;
        half _LeafCool, _LeafTrans;
        half4 _MossCol;
        half _Rim;
        half _GlowBoost;
        half _NoBurn;
        half _ChromaCap, _SkinDetail, _SkinScale;
        half _MottleK, _PoreK, _CavityK, _EyeGloss, _Transmit, _SkinSss;
        float4 _BaseMap_ST;
        half4 _BaseColor;
        half4 _Tint;
        half _Cutoff;
        half _EvoVeil;
        half4 _VeilAlpha;
    CBUFFER_END
    // the pond's betta veils: a creature mesh's membranes (pattern 5, per vertex) are cut out of the opaque body
    // (_EvoVeil 1, in every pass that writes depth) and drawn see-through by a second, blended material (_EvoVeil 2)
    half EvoMemW(float pat) { return smoothstep(0.75, 0.25, abs(pat - 5)); }
    void EvoVeilClip(float pat)
    {
        if (_EvoVeil < 0.5) return;
        half m = EvoMemW(pat);
        // they overlap: the veil fades in over the body before the body ends, so the cut (which follows the mesh's
        // triangles, the pattern being per vertex) is hidden under it
        clip(_EvoVeil < 1.5 ? 0.85 - m : m - 0.3);
    }
    float _EvoRiverDebug;
    // the tide pool's current (Pond: PondScenery.Sway mirrors this for the leaves): stems lean and wave in the water,
    // more toward their tips, a slow wave climbing them. Off (0) everywhere else.
    float _EvoPondSway;
    float4 _EvoPondCurrent;     // xyz a steady drift (world units at the tip), w the pond's clock (seconds)
    float4 _EvoPondFocus;       // the pond game: xyz the player (world), w a radius: stems and leaves between the camera
                                // and it thin out (dithered) so the player stays in view; w 0 = off
    float4 _EvoPondCaus;        // the pond: x caustic strength (0 = off: everywhere else), y the surface (world y), z the clock
    float _EvoPondWater;        // the pool's surface (world y) for the tide's fold (PondLSystems.Tide); huge = no tide
    // the pond game: what stands between the camera and the player thins out (dithered), so a stem never blanks the view
    void EvoPondFade(float3 wp, float2 sp)
    {
        if (_EvoPondSway <= 0 || _EvoPondFocus.w <= 0) return;
        float3 cp = _WorldSpaceCameraPos, seg = _EvoPondFocus.xyz - cp;
        float t = saturate(dot(wp - cp, seg) / max(dot(seg, seg), 1e-4));
        float r = length(wp - (cp + seg * t));
        float k = (1 - smoothstep(_EvoPondFocus.w * 0.5, _EvoPondFocus.w, r)) * (1 - smoothstep(0.8, 0.97, t));
        float dither = frac(52.9829189 * frac(dot(sp, float2(0.06711056, 0.00583715))));
        clip(dither - k * 0.88);
    }
    // W packs the plant's height and its root's height (PondScenery's stems): floor(rootY x 256) x 16 + H (H < 16)
    float3 EvoPondSway(float h, float ph, float W)
    {
        float q = floor(W / 16.0);
        float H = W - q * 16.0, rootY = q / 256.0;
        float k = saturate(h / max(H, 1e-3));
        float t = _EvoPondCurrent.w;
        float a = k * k * 0.12 * H;
        float s1 = sin(t * 0.8 + ph - k * 1.6), s2 = sin(t * 0.53 + ph * 1.7 - k * 1.1 + 2.0);
        // the surge (the garden rocking together) and the tips' flutter (PondLSystems.SurgeW/A, FlutterW/A)
        float s3 = sin(t * 1.1 + ph * 0.35 - k * 1.5), s4 = sin(t * 2.7 + ph * 2.3 - k * 4.2);
        float a3 = k * k * 0.13 * H, a4 = k * k * k * 0.045 * H;
        float3 o = (float3(s1, 0, s2 * 0.7) * a + _EvoPondCurrent.xyz * k * k * H
                    + float3(0.8, 0, 0.6) * (s3 * a3) + float3(-0.6, 0, 0.8) * (s4 * a4)) * _EvoPondSway;
        // the tide folds it over (PondLSystems.Tide)
        float s = (_EvoPondWater - rootY) * 0.9 / max(H, 1e-4);
        if (H > 1e-4 && s < 1.0)
        {
            s = clamp(s, 0.12, 1.0);
            float outK = h * sqrt(1.0 - s * s) * 0.75 * k;
            o += float3(cos(ph) * outK, -h * (1.0 - s), sin(ph) * outK);
        }
        return o;
    }
    float _EvoCgDebug;         // > 0: creatures show their CG skin data (EvoIdleShots -evoCgDebug)      // > 0: the ground shows its sand by source (r beach, g river bank, b low ground: RiverShots)
    TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

    // imported models: their own texture (and colour), cut out where transparent (leaf cards); leaves can be re-tinted
    // by the plant's genes from the texture's brightness, so evolving lineages keep their colours
    half3 EvoTextured(float2 uv, out half alpha)
    {
        half4 t = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv) * _BaseColor;
        alpha = t.a;
        half lum = dot(t.rgb, half3(0.299, 0.587, 0.114));
        return lerp(t.rgb, lum * 1.9 * _Tint.rgb, _Tint.a);
    }

    // a colour (sRGB) eased into the world's range of colour intensity: chroma (max - min channel) up to 70% of cap
    // stays, beyond that it bends softly toward cap, so a neon pink or lime turns to the palette's richer mid tones the
    // land and plants wear while keeping its hue; greys and whites (teeth, horn, eyes) are untouched. Off at cap >= 1.
    half3 EvoTameColour(half3 srgb, half cap)
    {
        if (cap >= 0.999) return srgb;
        half mx = max(srgb.r, max(srgb.g, srgb.b)), mn = min(srgb.r, min(srgb.g, srgb.b));
        half c = mx - mn, k = cap * 0.7;
        if (c <= k) return srgb;
        half c2 = k + (cap - k) * (1 - exp(-(c - k) / (cap - k)));
        half l = dot(srgb, half3(0.2126, 0.7152, 0.0722));
        return l + (srgb - l) * (c2 / c);
    }

    // ---- painterly foliage cards (MeshBuilder.AddLeafCards, _EVO_FOLIAGE): every vertex of a card sits at its centre;
    // uv0 xy is its corner (-1..1), z its size in object units (0: not a card), w a random. The vertex shader spreads the
    // corners out facing the viewer (the camera, or the sun in the shadow pass), turned by the random and rustling a
    // little; the fragment cuts the square into a scalloped, brush-stroked clump of leaves.
    float3 EvoCardOffset(float4 leaf, float3 right, float3 up)
    {
        float ang = leaf.w * 6.283 + 0.12 * sin(_Time.y * (1.4 + leaf.w) + leaf.w * 23.0);
        float cs = cos(ang), sn = sin(ang);
        float2 c = float2(leaf.x * cs - leaf.y * sn, leaf.x * sn + leaf.y * cs);
        float sc = length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20));
        return (right * c.x + up * c.y) * leaf.z * sc;
    }
    // laid cards (w = random + 2: a leaf-thatched roof, EvoNests.LeafHut): not facing the viewer but lying on the surface
    // they're on (n), their +y pointing down its slope and lifted a little off it at the tip, like shingled leaves; only a
    // small random turn. The surface still shows through the cut-out between the leaves.
    float3 EvoCardOffsetN(float4 leaf, float3 right, float3 up, float3 n, float3 upW)
    {
        if (leaf.w < 1.5) return EvoCardOffset(leaf, right, up);
        if (leaf.w >= 5.5)
        {   // conifer sprigs droop and acacia sprays lie level (turned a little); heather any way
            float r6 = frac(leaf.w);
            return EvoCardOffset(float4(leaf.xyz, leaf.w < 9.5 ? (r6 - 0.5) * 0.14 : r6), right, up);
        }
        if (leaf.w >= 3.5)
        {   // a willow strand (w = 4 + random, MeshBuilder.AddStrands): hangs from its point, turned to the viewer about the
            // upright, swinging more toward its end. y 0..1 down it, in 14 half-widths
            float3 side = normalize(right - upW * dot(right, upW));
            float r4 = leaf.w - 4.0, s4 = length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20));
            float swing = (sin(_Time.y * (1.1 + r4) + r4 * 23.0) + 0.5 * sin(_Time.y * 2.3 + r4 * 61.0)) * 1.4 * leaf.y * leaf.y;
            return (side * (leaf.x + swing) - upW * leaf.y * 14.0) * leaf.z * s4;
        }
        float rnd = leaf.w - 2.0;
        float3 dn = upW - n * dot(upW, n);
        dn = dot(dn, dn) > 1e-5 ? -normalize(dn) : normalize(cross(n, float3(0.31, 0.9, 0.29)));
        float ang = (rnd - 0.5) * 0.7 + 0.05 * sin(_Time.y * (1.1 + rnd) + rnd * 23.0);
        float cs = cos(ang), sn = sin(ang);
        float3 sd = normalize(cross(n, dn));
        float3 ay = normalize(dn * cs + sd * sn), ax = normalize(cross(ay, n));
        float2 c = leaf.xy;
        ay = normalize(ay + n * 0.3 * (c.y * 0.5 + 0.5));                      // the tip half lifts off the roof
        float sc = length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20));
        return (ax * c.x + ay * c.y + n * 0.02) * leaf.z * sc;
    }
    // one leaf of the local looks: from o along d, len long, w half-wide, widest at `at` of its length; the best so far
    // wins, with its own shade and one half a little lighter (the crease)
    void EvoLeaf(float2 p, float2 o, float2 d, float len, float w, float round, float id, inout float best, inout float leafId)
    {
        float al = dot(p - o, d), cr = dot(p - o, float2(-d.y, d.x)), u = al / len;
        if (u <= 0 || u >= 1) return;
        float m = (w * pow(sin(3.14159 * u), round) - abs(cr)) * 2.0;
        if (m > best) { best = m; leafId = saturate(frac(id) * 0.75 + (cr > 0 ? 0.25 : 0.0)); }
    }
    // > 0 inside the clump (in units of the card's half-width): a fan of almond leaves out from the card's middle and one
    // lying across it; leafId says which leaf the pixel is on (0..1), for its own shade. A laid card (rnd > 1.5): three
    // big leaves hanging from its top edge, fanned a little, pointing down the slope (+y)
    float EvoCardMask(float2 p, float rnd, out float leafId)
    {
        float best = -1; leafId = 0;
        // the local leaves (w = 6, 8, 10 or 12 + random; EvoPlants Habit): a few fat overlapping shapes to a card, as on the
        // broadleaf fan below
        if (rnd > 11.5)
        {   // heather in flower: two upright spikes of pointed buds
            rnd -= 12.0;
            [unroll] for (int j = 0; j < 10; j++)
            {
                int q = j % 5;
                float side = j < 5 ? -1.0 : 1.0, lean = q == 4 ? 0.0 : (q % 2 == 0 ? -0.5 : 0.5);
                float2 o = float2(side * 0.36, -0.75 + side * 0.12 + 0.24 * q);
                EvoLeaf(p, o, float2(sin(lean), cos(lean)), 0.56 - 0.03 * q, 0.14, 0.65, rnd * 7.13 + j * 0.383, best, leafId);
            }
            return best;
        }
        if (rnd > 9.5)
        {   // heather: seven small rounded leaves packed into a tuft
            rnd -= 10.0;
            [unroll] for (int j = 0; j < 7; j++)
            {
                float a = rnd * 6.283 + j * 0.8976, r = j == 6 ? 0.0 : 0.2 + 0.06 * sin(j * 2.7 + rnd * 9.0);
                float2 d = float2(cos(a), sin(a)), o = d * r - d * (j == 6 ? 0.34 : 0.0);
                EvoLeaf(p, o, d, 0.7, 0.21, 0.55, rnd * 7.13 + j * 0.383, best, leafId);
            }
            return best;
        }
        if (rnd > 7.5)
        {   // acacia: eight plump ovals in a flat spray, no stems showing
            rnd -= 8.0;
            [unroll] for (int j = 0; j < 8; j++)
            {
                float a = j * 0.7854 + (rnd - 0.5) * 0.8 + sin(j * 3.1 + rnd * 11.0) * 0.25;
                float2 d = float2(cos(a), sin(a));
                float2 o = d * float2(0.3, 0.12);
                EvoLeaf(p, o, normalize(d * float2(1.0, 0.7)), 0.66, 0.2, 0.55, rnd * 7.13 + j * 0.383, best, leafId);
            }
            return best;
        }
        if (rnd > 5.5)
        {   // conifer: six drooping sprigs, pointed, with shallow scalloped edges
            rnd -= 6.0;
            [unroll] for (int j = 0; j < 6; j++)
            {
                float a = j == 5 ? 3.1416 : (j - 2) * 0.55 + sin(j * 2.3 + rnd * 13.0) * 0.12;
                float2 d = float2(sin(a), -cos(a));
                float2 o = j == 5 ? float2(0, 0.05) : float2(d.x * 0.12, 0.5 - abs(j - 2) * 0.04);
                float len = j == 5 ? 0.85 : 1.42 - abs(j - 2) * 0.12;
                float al = dot(p - o, d), scallop = 1.0 - 0.22 * frac(al * 4.0);
                EvoLeaf(p, o, d, len, 0.25 * scallop, 0.6, rnd * 7.13 + j * 0.383, best, leafId);
            }
            return best;
        }
        if (rnd > 3.5)
        {   // a willow strand: a thin stem with narrow leaves to either side, down 14 half-widths
            rnd -= 4.0;
            float y = p.y * 14.0, taper = 0.5 + 0.5 * saturate((14.0 - y) / 4.0);
            best = (0.1 - abs(p.x)) * 2.0;
            float k0 = floor(y / 1.15);
            [unroll] for (int j = 0; j < 2; j++)
            {
                float k = k0 - j;
                if (k < 0) continue;
                float sd = fmod(k, 2.0) < 0.5 ? -1.0 : 1.0;
                float2 o = float2(0, k * 1.15 + 0.2), d = normalize(float2(sd * 0.6, 1));
                float al = dot(float2(p.x, y) - o, d), ac = abs(dot(float2(p.x, y) - o, float2(-d.y, d.x)));
                float u = saturate(al / 1.8);
                float m = (al > 0 && al < 1.8) ? (0.34 * taper * pow(sin(3.14159 * u), 0.75) - ac) * 2.0 : -1;
                if (m > best) { best = m; leafId = frac(rnd * 7.13 + k * 0.383); }
            }
            return best;
        }
        if (rnd > 1.5)
        {
            rnd -= 2.0;
            [unroll] for (int j = 0; j < 3; j++)
            {
                float th = 1.5708 + (j - 1) * 0.5 + sin(rnd * 31.0 + j * 2.7) * 0.15;
                float2 d = float2(cos(th), sin(th)), o = float2((j - 1) * 0.18, -0.92);
                float len = (j == 1 ? 1.85 : 1.45) + 0.12 * sin(rnd * 17.0 + j * 1.9);
                float al = dot(p - o, d), ac = abs(dot(p - o, float2(-d.y, d.x)));
                float u = saturate(al / len);
                float wdt = (j == 1 ? 0.42 : 0.34) * pow(sin(3.14159 * u), 0.7);
                float m = (al > 0 && al < len) ? (wdt - ac) * 2.0 : -1;
                if (m > best) { best = m; leafId = frac(rnd * 7.13 + j * 0.383); }
            }
            return best;
        }
        [unroll] for (int k = 0; k < 6; k++)
        {
            float th = rnd * 6.283 + k * 1.047 + sin(rnd * 37.0 + k * 3.1) * 0.35;
            float2 d = float2(cos(th), sin(th));
            float2 o = k == 5 ? float2(0, 0) : d * 0.0;
            float len = k == 5 ? 0.75 : 0.8 + 0.15 * sin(rnd * 19.0 + k * 2.3);
            float al = dot(p - o, d) + (k == 5 ? len * 0.5 : 0.0), ac = abs(dot(p - o, float2(-d.y, d.x)));
            float u = saturate(al / len);
            float wdt = 0.3 * pow(sin(3.14159 * u), 0.75) * (k == 5 ? 1.1 : 1.0);
            float m = (al > 0 && al < len) ? (wdt - ac) * 2.0 : -1;
            if (m > best) { best = m; leafId = frac(rnd * 7.13 + k * 0.383); }
        }
        return best;
    }
    float EvoCardMask(float2 p, float rnd) { float id; return EvoCardMask(p, rnd, id); }

    // ---- features that grow in with their plant (MeshBuilder.uv2, TEXCOORD2): an L-tree's thorns sprout and its aerial
    // roots reach down as it grows. xyz is the point (object space) a vertex grows out of, w the share of the plant's
    // growth at which it starts to, plus 16 (EvoWorld.MeshBuilder.EmergeTag: other meshes drawn with this material carry
    // their own TEXCOORD2, which must never be read as this); _EvoGrow (per instance, EvoPlants) is how grown the plant is.
    #if defined(_EVO_FOLIAGE)
    float3 EvoEmerge(float3 posOS, float4 em)
    {
        if (em.w < 15.5 || em.w > 17.5) return posOS;
        float t = saturate((EVO_GROW - (em.w - 16.0)) / 0.22);
        return lerp(em.xyz, posOS, t * t * (3 - 2 * t));
    }
    #endif
    ENDHLSL

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            AlphaToMask [_A2C]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON     // EvoBRG draws (BatchRendererGroup)
            #pragma target 4.5 DOTS_INSTANCING_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #pragma multi_compile_local _ _EVO_SKIN
            #pragma multi_compile_local _ _EVO_SNOW
            #pragma multi_compile_local _ _EVO_GROUND
            #pragma multi_compile_local _ _EVO_SWAY
            #pragma multi_compile_local _ _EVO_BREATHE
            #pragma multi_compile_local _ _EVO_NIGHTGLOW
            #pragma multi_compile_local _ _EVO_TEXTURED
            #pragma multi_compile_local _ _EVO_RECOLOR
            #pragma multi_compile_local _ _EVO_FLEX
            #pragma multi_compile_local _ _EVO_FOLIAGE

            // skin, texture and ground share the vertex streams (TEXCOORD0/1), so a mesh is only ever one of them:
            // the same priority as the Attributes/Varyings below. The player build compiles every keyword combination,
            // and without this the unused ones (skin + textured, textured + ground...) read fields that don't exist.
            #if defined(_EVO_SKIN)
                #undef _EVO_TEXTURED
                #undef _EVO_GROUND
            #elif defined(_EVO_TEXTURED)
                #undef _EVO_GROUND
            #endif

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "EvoGlowLights.hlsl"
            #include "EvoSkin.hlsl"
            #include "EvoClimate.hlsl"
            #include "EvoStyle.hlsl"
            #include "EvoBurn.hlsl"
            float _EvoGroundTexOn;                  // 1 once the floor's materials are loaded (EvoGroundTex.cs)
            // moss as the ground wears it: olive, not lime (it was the brightest, most saturated thing in view)
            half3 EvoMossOlive(half3 c) { return lerp(c, dot(c, half3(0.3, 0.55, 0.15)).xxx * half3(0.88, 1.03, 0.62), 0.38) * 0.8; }

            #if defined(_EVO_SKIN)
            // the den studio (EvoReplayDirector.Creator), globals, zero outside it: your hand on the animal's skin.
            //   _EvoTouch: where (world) and how wide (w); _EvoTouchK: x a warm pool of light there (the pointer on the
            //   body), y pressed (the skin dimples in), z a thin lit ring at the radius (a limb's socket), w a cool rim
            //   round the whole animal so it stands off the white paper
            float4 _EvoTouch, _EvoTouchK;
            #endif

            #if defined(_EVO_GROUND)
            #include "EvoGrass.hlsl"
            #include "EvoGroundSmooth.hlsl"
            #include "EvoTerritory.hlsl"
            #include "EvoGroundMat.hlsl"
            // the planet's tree cover (EvoCanopy): a latitude-longitude map, 0 open ground .. 1 under woods, kept up to date
            TEXTURE2D(_EvoCanopy); SAMPLER(sampler_EvoCanopy);
            float _EvoCanopyOn;
            float _EvoGrassGround;     // 1: the soft CG grass is drawn (EvoGroundCover), and the soil under it follows its patches

            // the ground's climate: EvoTemperature without the day/night swing (the ground shouldn't change colour every
            // evening), so it follows the seasons and the drifting fronts
            float EvoGroundTemperature(float3 p)
            {
                float3 un = normalize(p);
                float lat = asin(clamp(un.y, -1, 1));
                float base = max(0, cos(lat - 0.8 * _EvoSunDir.w));
                float wt = (EvoWave(un, 0) + EvoWave(un, 1) + EvoWave(un, 2)) / 3.0;
                float elev = length(p) - _EvoPlanetR;
                return clamp(0.02 + 0.98 * pow(base, 1.6) + 0.12 * wt - 0.035 - 0.02 * max(0, elev - 3) + _EvoWarm, 0, 1.1);
            }

            // the ground's bumps at a point, by what it's made of (weights as in the frag); grassH out for the mottling.
            // fine (0..1) fades out the patterns too small for the pixel to show: the underwater ripples (~0.9 apart) and
            // the finest sand grain. Seen from further off they aliased into big wavy moire bands across the riverbeds.
            // bare earth (Inspo/STYLE.md: smooth big shapes, fine small detail): small rounded pebbles bedded in it,
            // from a thresholded noise (round lumps ~10 cm), x their dome (0..1), y a ring round each (its contact shadow)
            float2 EvoPebble(float3 wp)
            {
                // they gather in gravelly drifts a few metres across and thin out to the odd stone between, so the
                // ground does not read as an even stipple (an even field of them looked like hoof prints)
                float drift = smoothstep(0.45, 0.8, EvoNoise(wp * 0.35 + 51));
                float t = lerp(0.86, 0.75, drift);
                float v = EvoNoise(wp * 24.0 + 17) * 0.85 + EvoNoise(wp * 55.0 + 3) * 0.15;
                float dome = smoothstep(t, t + 0.12, v);
                float ring = smoothstep(t - 0.05, t, v) * (1 - smoothstep(t, t + 0.05, v));
                return float2(dome, ring);
            }

            // Mountain rock (STYLE.md: smooth big forms, the detail painted in; soft blue-grey like the stones on it):
            // soft layers in the cliffs. s counts the layers up the height (warped, so they wander and tilt); each is a
            // flat tread then a short rise, so a slope reads as a stair of rounded ledges. Shared by the bump and the
            // colour (the rises a step darker, the treads catching moss).
            float EvoRockLayers(float3 wp, out float rise)
            {
                float hgt = _EvoPlanetR > 0 ? length(wp) - _EvoPlanetR : wp.y;
                float s = hgt * 0.45 + (EvoNoise(wp * 0.07 + 5) - 0.5) * 4.0 + (EvoNoise(wp * 0.23 + 9) - 0.5) * 0.9;
                float f = frac(s);
                rise = smoothstep(0.4, 1.0, f);
                return floor(s) + rise - s;                 // the stair less the slope: in [-0.4, 0], periodic
            }

            float EvoRockHeight(float3 wp)
            {
                float rise;
                float ledge = EvoRockLayers(wp, rise);
                float lumps = EvoNoise(wp * 0.55 + 13) * 0.65 + EvoNoise(wp * 1.6 + 17) * 0.35;   // big soft boulders
                float grain = EvoNoise(wp * 7.0 + 21);
                return ledge * 0.55 + lumps * 0.35 + grain * 0.035;   // (gentle: steep cones went striped)
            }

            float EvoGroundHeight(float3 wp, float grassK, float sandK, float soilK, float rockK, float landK, float dirtK,
                                  float wetK, float canopy, float fine, out float grassH, float earthK = 0, float mossK = 0)
            {
                float mossCav;
                float mossH = mossK > 0.001 ? EvoMossCushion(wp, 1.1, mossCav) : 0;   // moss cushions on the rock
                grassH = EvoNoise(wp * 1.5) * 0.65 + EvoNoise(wp * 3.8 + 11) * 0.28 + EvoNoise(wp * 9.0 + 23) * 0.07;
                float sandH = EvoNoise(wp * 9.0 + 3) * 0.6 + (EvoNoise(wp * 22.0 + 7) - 0.5) * 0.4 * fine + 0.2;
                float rockH = EvoRockHeight(wp);
                float dirtH = EvoNoise(wp * 4.5 + 17) * 0.7 + EvoNoise(wp * 11.0 + 19) * 0.3;
                float3 upv = normalize(wp);
                float3 along = normalize(cross(upv, float3(0, 1, 0)) + float3(1e-4, 0, 1e-4));
                float ripple = sin(dot(wp, along) * 7.0 + EvoNoise(wp * 0.6 + 41) * 5.0) * 0.5 + 0.5;
                float peb = EvoPebble(wp).x * fine;
                return grassK * grassH * 0.15 * (1 + 0.4 * canopy) * (1 - 0.6 * earthK)
                     + earthK * (peb * 0.02 + dirtH * 0.03)
                     + sandK * soilK * sandH * 0.03
                     + rockK * landK * rockH
                     + mossK * mossH * 0.3
                     + dirtK * soilK * dirtH * 0.07
                     + wetK * (ripple * ripple * 0.03 * fine + sandH * 0.008);
            }
            #endif

            #if defined(_EVO_RECOLOR)
            // each animal in its own colour (EvoCreatures.Recolour): x hue turn, y saturation scale, z brightness scale,
            // w amount. Coloured skin turns with it; greys and whites (teeth, horn, eye whites) barely change
            // (_EvoRecol: EvoInstProps.hlsl)

            half3 EvoRgbToHsv(half3 c)
            {
                half4 K = half4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
                half4 p = c.g < c.b ? half4(c.bg, K.wz) : half4(c.gb, K.xy);
                half4 q = c.r < p.x ? half4(p.xyw, c.r) : half4(c.r, p.yzx);
                half d = q.x - min(q.w, q.y);
                return half3(abs(q.z + (q.w - q.y) / (6.0 * d + 1e-4)), d / (q.x + 1e-4), q.x);
            }
            half3 EvoHsvToRgb(half3 c)
            {
                half3 p = abs(frac(c.xxx + half3(1.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0);
                return c.z * lerp(half3(1, 1, 1), saturate(p - 1.0), c.y);
            }
            half3 EvoRecolour(half3 srgb, float4 rc)
            {
                if (rc.w <= 0.0) return srgb;
                half3 hsv = EvoRgbToHsv(srgb);
                half w = saturate((hsv.y - 0.08) / 0.12) * rc.w;
                half3 o = EvoHsvToRgb(half3(frac(hsv.x + rc.x), saturate(hsv.y * rc.y), saturate(hsv.z * rc.z)));
                return lerp(srgb, o, w);
            }
            #endif

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                #if defined(_EVO_SKIN)
                float4 skin : TEXCOORD0;          // skin texture mix: fish scales, fur, feathers, lizard
                float4 skinStyle : TEXCOORD1;     // how it's worn: pattern scale, coarseness, wetness, lineage variant
                float4 surfS : TEXCOORD2;         // the CG skin (CreatureMesher.ShadeJob): x cavity, y the part's spec, z its pattern
                float4 spot : TEXCOORD3;          // the body's spot colour (sRGB) and amount, painted per pixel
                #elif defined(_EVO_TEXTURED)
                float2 uv : TEXCOORD0;
                #elif defined(_EVO_GROUND)
                float4 ground : TEXCOORD0;        // what the ground is (EvoWorld): x sand, y rock, z under water, w bare dirt
                float4 face : TEXCOORD1;          // its triangle's flat normal (rock is drawn chiselled by it); w distance to water
                #elif defined(_EVO_FOLIAGE)
                float4 leaf : TEXCOORD0;          // MeshBuilder.AddLeafCards: corner xy, size z (0: not a card), random w
                float4 surf : TEXCOORD1;          // MeshBuilder.SurfaceData: x the surface kind (0 plain), yzw its grain direction
                float4 emerge : TEXCOORD2;        // MeshBuilder.uv2: grows in with the plant (EvoEmerge)
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;
                float fogFactor : TEXCOORD3;
                #if defined(_EVO_SKIN)
                float3 positionOS : TEXCOORD4;
                float4 skin : TEXCOORD5;
                float4 skinStyle : TEXCOORD6;
                float4 surfS : TEXCOORD7;
                half4 spot : TEXCOORD8;           // linear, after the animal's own recolour and the colour cap
                half2 hi : TEXCOORD9;             // the den studio: glow, strain (EvoStudioHi)
                #elif defined(_EVO_TEXTURED)
                float2 uv : TEXCOORD4;
                #elif defined(_EVO_GROUND)
                float4 ground : TEXCOORD4;
                float4 faceWS : TEXCOORD5;        // xyz the face normal, w the signed distance to water (> 0 in it)
                #elif defined(_EVO_FOLIAGE)
                float4 leaf : TEXCOORD4;
                float4 surf : TEXCOORD5;          // kind, grain direction (world)
                float3 surfP : TEXCOORD6;         // the point relative to the plant's base (world units, before the globe bend)
                #endif
            };

            #if defined(_EVO_FOLIAGE)
            // ---- surface detail for plants and ground cover (MeshBuilder.SurfaceData): drawn in the plant's own frame (it
            // moves with the plant), in metres, with the grain running the way the branch, log or twig runs; the fine
            // detail fades out as a pixel grows past it, so it never shimmers in the distance
            float EvoBarkH(float3 p, float3 a, float fibre, out float crev, out float plate)
            {
                float sAl = dot(p, a); float3 q = p - a * sAl;
                float3 x = q * fibre + a * sAl * (fibre * 0.045);              // long fibres: barely changing along the grain
                float g = EvoNoise3(x) * 0.7 + EvoNoise3(x * 2.3 + 7.0) * 0.3;
                crev = 1 - smoothstep(0.02, 0.11, abs(g - 0.5));            // the grooves: a contour of the stretched noise
                plate = EvoNoise3(q * (fibre * 0.4) + a * sAl * (fibre * 0.06) + 3.0);
                return plate * 0.35 - crev;
            }
            float EvoHash21(float2 k) { return frac(sin(dot(k, float2(127.1, 311.7))) * 43758.547); }
            // the bark's height map, 0 in a crevice to 1 on top of a ridge, at `turn` round the branch (0..1) and height h:
            // narrow strips that taper to points and lap past each other, cut here and there by deeper wandering grooves.
            // pick: the strip's own shade; stroke: a long brush stroke
            float EvoBarkRidge(float turn, float h, out float pick, out float stroke)
            {
                const float N = 18.0;
                float2 ring = float2(cos(turn * 6.2831853), sin(turn * 6.2831853));       // (noise round the trunk: no seam)
                float wander = (EvoNoise3(float3(ring * 1.2, h * 1.5)) - 0.5) * 2.8 + (EvoNoise3(float3(ring * 4.0, h * 6.0)) - 0.5) * 0.6;
                float u = turn * N + wander;
                float col = fmod(floor(u) + N * 4.0, N), fu = frac(u) - 0.5, hc = EvoHash21(float2(col, 1.0));
                float v = h / (0.6 + 0.7 * hc) + hc * 9.0;
                pick = EvoHash21(float2(col, floor(v)));
                float halfW = 0.52 * pow(saturate(sin(3.14159 * frac(v))), 0.35);
                float height = sqrt(saturate(1 - abs(fu) / max(halfW, 1e-3))) * (0.7 + 0.3 * pick);
                float gu = turn * 5.0 + wander * 0.4, gd = min(frac(gu), 1 - frac(gu));
                float deep = EvoNoise3(float3(h * 1.9, fmod(floor(gu + 0.5), 5.0) * 3.7, 2.0));      // opens and closes as it climbs
                float gw = 0.03 + 0.22 * deep;
                height *= smoothstep(gw * 0.45, gw * 1.3, gd);
                stroke = EvoNoise3(float3(ring * 5.5, h * 1.7));
                return height;
            }
            // tree bark: many narrow fibrous strips, each a flat shade with a lit and a shaded side, wandering up the
            // trunk and tapering to points where they lap past each other (no line ever runs across). Far off, where a
            // strip is under a pixel or so, broad darker stripes take over. palm: rings with zigzag edges instead
            void EvoBark(inout half3 albedo, inout float3 n, float3 p, float3 a, float3 up, float fw, bool palm)
            {
                float3 e1 = normalize(cross(a, float3(0.36, 0.48, 0.8))), e2 = cross(a, e1);
                float turn = atan2(dot(n, e2), dot(n, e1)) * 0.1591549 + 0.5;          // once round the branch, 0..1
                float3 round = cross(a, n); round = dot(round, round) > 1e-5 ? normalize(round) : e1;
                float h = dot(p, up);
                float breaks = 1 - smoothstep(0.04, 0.075, fw), shades = 1 - smoothstep(0.075, 0.13, fw);
                if (palm)
                {
                    float zig = abs(frac(turn * 5.0) - 0.5);
                    float v = h / 0.3 + zig * 0.35, fv = frac(v), id = floor(v);
                    float soft = saturate(fw / 0.3);
                    float ring = lerp(1, 0.55, (1 - smoothstep(0.16, 0.24 + soft, fv)));          // the shadow under a ring
                    ring *= lerp(1, 1.3, smoothstep(0.74 - soft, 0.8, fv));                       // its lit lip
                    ring *= 0.88 + 0.24 * EvoHash21(float2(id, 3.0));
                    float wide = 1 - 0.4 * (1 - smoothstep(0.3, 0.45, frac(h / 0.6 + zig * 0.18)));   // far: every other ring
                    albedo *= lerp(wide, ring, shades);
                    n = normalize(n - a * (fv - 0.55) * 0.7 * breaks);
                    return;
                }
                float grey = dot(albedo, half3(0.3, 0.59, 0.11));
                albedo = lerp(albedo, grey * half3(1.08, 0.98, 0.86), 0.45);          // (bark's quieter, greyer brown)
                // past where a strip is a couple of pixels wide: broad darker stripes alone
                float near = 1 - smoothstep(0.03, 0.065, fw);
                albedo *= 1 - (1 - near) * (0.08 + 0.26 * smoothstep(0.35, 0.75, sin(turn * 18.8495559 + h * 0.7)));
                [branch] if (near > 0.001)
                {
                    float pick, stroke, pk, st;
                    float H = EvoBarkRidge(turn, h, pick, stroke);
                    float Hu = EvoBarkRidge(turn + 0.007, h, pk, st), Hv = EvoBarkRidge(turn, h + 0.022, pk, st);
                    // the sun's side: what stands between a point and the light throws it into shadow
                    float3 sun = _MainLightPosition.xyz;
                    float Hs = EvoBarkRidge(turn + dot(sun, round) * 0.011, h + dot(sun, a) * 0.035, pk, st);
                    float shade = pick < 0.33 ? 0.86 : pick < 0.66 ? 1.0 : 1.18;
                    half3 tone = albedo * shade * (stroke > 0.57 ? 1.17 : stroke < 0.41 ? 0.84 : 1.0);
                    tone *= lerp(half3(0.34, 0.28, 0.29), half3(1, 1, 1), smoothstep(0.0, 0.45, H));      // dark down in the crevices
                    tone *= 1 - 0.42 * saturate((Hs - H) * 2.2) + 0.2 * saturate((H - Hs) * 1.8);
                    albedo = lerp(albedo, tone, near);
                    n = normalize(n - (round * (Hu - H) * 2.6 + a * (Hv - H) * 0.9) * near);
                }
            }
            // moss's cushions in the light: the bump from their height a small step either way (amp: their height in
            // metres), shade down between them, and a soft lit top
            void EvoMossBump(inout half3 albedo, inout float3 n, float3 p, float f, float amp, float k, float3 t1, float3 t2, float e)
            {
                float cav, c1, c2;
                float h0 = EvoMossCushion(p, f, cav);
                float h1 = EvoMossCushion(p + t1 * e, f, c1), h2 = EvoMossCushion(p + t2 * e, f, c2);
                n = normalize(n - (t1 * (h1 - h0) + t2 * (h2 - h0)) / e * amp * k);
                albedo *= lerp(1, (0.72 + 0.28 * h0) * (1 + 0.08 * h0 * h0), k);
            }

            // the camp's painted textures (EvoCampTex; layers as CampKit): rgb the paint round mid grey, a the height
            TEXTURE2D_ARRAY(_EvoCampTex); SAMPLER(sampler_EvoCampTex);
            half EvoCampPaint(inout half3 albedo, inout float3 n, float layer, float2 uv, float3 T, float3 B, float relief)
            {
                half4 s = SAMPLE_TEXTURE2D_ARRAY(_EvoCampTex, sampler_EvoCampTex, uv, layer);
                half hu = SAMPLE_TEXTURE2D_ARRAY(_EvoCampTex, sampler_EvoCampTex, uv + float2(0.006, 0), layer).a;
                half hv = SAMPLE_TEXTURE2D_ARRAY(_EvoCampTex, sampler_EvoCampTex, uv + float2(0, 0.006), layer).a;
                half3 m = s.rgb * 2;
                albedo *= m * lerp(0.86, 1.08, s.a);                                               // (soft, as the world's own surfaces: broad tones, no hard lines)
                n = normalize(n - (T * (hu - s.a) + B * (hv - s.a)) * 0.8 * relief);
                return s.a;
            }

            // the camp's own surfaces: wicker (12), pole (13), hide (14)
            half EvoCampDetail(inout half3 albedo, inout float3 n, float kind, float3 p, float3 a, float3 up, float3 t1, float3 t2, float e, float fw, float fine, float coarse)
            {
                if (kind < 12.5)
                {   // wicker (12): withies (~3.4 cm) woven round an upright basket, over one stake and under the next, every
                    // other course the other way; each withy its own tone, dark where one dives under
                    float h = dot(p, up);
                    float3 e1 = normalize(cross(up, abs(up.z) < 0.9 ? float3(0, 0, 1) : float3(1, 0, 0))), e2 = cross(up, e1);
                    float az = atan2(dot(p, e2), dot(p, e1));
                    float3 acr = normalize(cross(up, p) + 1e-5);
                    float row = h / 0.034 + (EvoNoise3(p * 3.0) - 0.5) * 0.7, rid = floor(row), rf = frac(row) - 0.5;
                    float st = az * (28.0 / 6.2831853), over = cos(st * 6.2831853 * 0.5 + 3.14159265 * fmod(abs(rid), 2.0));   // 1 over a stake, -1 under
                    float k = saturate(1.9 - fwidth(h / 0.034) * 2.0);
                    float rnd = sqrt(saturate(1 - rf * rf * 3.6)), tone = EvoHash21(float2(rid, floor(st * 0.33)));
                    float lit = (0.42 + 0.66 * rnd) * (0.74 + 0.3 * smoothstep(-0.9, 0.5, over)) * (0.82 + 0.36 * tone);
                    albedo *= lerp(0.92, lit * 1.08, k) * (0.88 + 0.24 * EvoNoise3(p * 3.0 + 5.0));
                    n = normalize(n + (up * rf * 1.5 + acr * sin(st * 3.14159265 + 3.14159265 * fmod(abs(rid), 2.0)) * -0.35) * k);
                    return 0.04 * k;
                }
                if (kind < 13.5)
                {   // pole (13): young wood with its bark rubbed smooth: long soft streaks down it, a few knots, paler
                    // where hands and rain have worn it
                    float s = dot(p, a); float3 e1 = normalize(cross(a, float3(0.36, 0.48, 0.8))), e2 = cross(a, e1);
                    float2 ring = float2(dot(n, e1), dot(n, e2)); float3 off = p - a * s;
                    float seed = EvoNoise3(off * 0.9 + a * 3.0);
                    float g1 = EvoNoise3(float3(ring * 2.6, s * 1.5 + seed * 9.0)), g2 = EvoNoise3(float3(ring * 7.0 + 4.0, s * 3.2));
                    float worn = smoothstep(0.5, 0.75, EvoNoise3(p * 2.7 + 13.0));
                    float knot = smoothstep(0.78, 0.86, EvoNoise3(float3(ring * 1.6 + seed * 7.0, s * 7.0)));
                    albedo *= (0.8 + 0.4 * g1) * lerp(1, 0.82 + 0.36 * g2, coarse) * lerp(1, 0.62, knot * coarse);
                    albedo = lerp(albedo, albedo * half3(1.32, 1.24, 1.14), worn * 0.7);
                    float3 round = normalize(cross(a, n) + 1e-5);
                    n = normalize(n + round * (g2 - 0.5) * 0.5 * coarse);
                    return 0.05 * worn;
                }
                // hide (14): a scraped skin: cloudy mottling, paler thin places, fine scrape strokes and a leathery grain
                float m1 = EvoNoise3(p * 3.4 + 1.0), m2 = EvoNoise3(p * 11.0 + 6.0);
                float3 sd = normalize(t1 + t2 * 0.6);
                float st = EvoNoise3(p * 34.0 - sd * dot(p, sd) * 29.0);
                albedo *= (0.78 + 0.44 * m1) * lerp(1, 0.9 + 0.2 * m2, coarse) * lerp(1, 0.86 + 0.28 * st, fine);
                albedo = lerp(albedo, albedo * half3(0.72, 0.56, 0.48), smoothstep(0.6, 0.78, EvoNoise3(p * 5.0 + 20.0)) * 0.55);
                float h0 = m2, h1 = EvoNoise3((p + t1 * e) * 11.0 + 6.0), h2 = EvoNoise3((p + t2 * e) * 11.0 + 6.0);
                n = normalize(n - (t1 * (h1 - h0) + t2 * (h2 - h0)) / e * 0.01 * coarse);
                return 0.1;
            }

            half EvoSurfaceDetail(inout half3 albedo, inout float3 n, float4 surf, float3 p, float3 up, float3 faceN)
            {
                float kind = surf.x; float3 a = surf.yzw;
                float fw = length(fwidth(p));
                float fine = saturate(1.6 - fw * 70), coarse = saturate(1.6 - fw * 18);
                float3 t1 = normalize(cross(n, abs(dot(n, a)) < 0.95 ? a : float3(0, 1, 0)));
                float3 t2 = cross(n, t1);
                float e = clamp(fw * 0.75, 0.004, 0.03);
                half sheenOut = 0;
                bool palm = kind > 10.5 && kind < 11.5;
                if (kind > 19.5)
                {   // a camp mesh with its own texture coordinates (CampKit): layer = kind - 20, a.xy the place, a.z the relief
                    float3 dp1 = ddx(p), dp2 = ddy(p); float2 d1 = ddx(a.xy), d2 = ddy(a.xy);
                    float3 q1 = cross(n, dp1), q2 = cross(dp2, n);
                    float3 T = q2 * d1.x + q1 * d2.x, B = q2 * d1.y + q1 * d2.y;
                    float inv = rsqrt(max(max(dot(T, T), dot(B, B)), 1e-12));
                    float lay = round(kind - 20.0);
                    if (a.z > 1.5 && lay > 5.5 && lay < 6.5)
                    {   // heaped earth: crumbles away into the ground at its rim (a.z: 2 + metres in from it)
                        float crumb = EvoNoise3(p * 5.0 + 4.0) * 0.6 + EvoNoise3(p * 17.0) * 0.4, rim = a.z - 2.0;
                        clip(rim - 0.05 * crumb);                                                    // (its rim runs under the ground: CampKit.Surface)
                        albedo = lerp(albedo * half3(1.5, 1.42, 1.34), albedo, smoothstep(0.02, 0.42, rim + 0.12 * crumb - 0.06));       // (dry and trodden pale, as the ground round it)
                        a.z = 1.0;
                    }
                    else if (a.z > 1.5)
                    {   // a bundle of straw ends in soft rounded tongues, each its own length (a.z: 2 + metres to the end)
                        float sx = a.x * 9.0 + 0.5 * EvoNoise3(float3(a.x * 3.0, a.y * 2.0, 8.0)), st = floor(sx), sf = (frac(sx) - 0.5) * 2.0;
                        float hs = EvoHash21(float2(st, 7.0)), edge = (a.z - 2.0) - (0.01 + 0.075 * hs + 0.05 * sf * sf);
                        clip(edge);
                        albedo *= lerp(0.86, 1.0, saturate(edge * 9.0 + 0.4)) * (0.95 + 0.1 * hs);
                        a.z = 1.0;
                    }
                    half hgt = EvoCampPaint(albedo, n, lay, a.xy, T * inv, B * inv, a.z);
                    albedo *= 0.9 + 0.2 * EvoNoise3(p * 1.7 + 3.0);                                  // (broad drifts of tone, so big pieces aren't one shade)
                    sheenOut = lay < 1.5 ? 0.05 * hgt : lay > 3.5 && lay < 4.5 ? 0.08 : 0;
                }
                else if (kind > 11.5) sheenOut = EvoCampDetail(albedo, n, kind, p, a, up, t1, t2, e, fw, fine, coarse);
                else if (palm || kind < 1.5)
                {   // bark (1) and palm trunks (11)
                    float3 face = dot(faceN, n) < 0 ? -faceN : faceN;
                    float3 smoothN = n;
                    EvoBark(albedo, n, p, a, up, fw, palm);
                    n = normalize(n + (face - smoothN) * 0.2);                              // a hint of the trunk's facets (more cut triangles into the plates)
                    // moss: a few hard-edged cushions on top of branches and round the foot of upright trunks
                    float upF = smoothstep(0.62, 0.76, dot(n, up)), base = smoothstep(0.6, 0.25, dot(p, up)) * saturate(abs(dot(a, up)) * 2 - 0.6);
                    float mossN = EvoNoise3(p * 3.1 + 11.0) * 0.75 + EvoNoise3(p * 11.0 + 5.0) * 0.25;
                    float moss = smoothstep(0.585, 0.61, mossN) * saturate(max(upF, base) * 1.6);   // (only the foot and what faces the sky)
                    albedo = lerp(albedo, EvoLeafHue(_MossCol.rgb) * (mossN > 0.66 ? 0.74 : 0.56), moss);
                    float eM = clamp(fw * 0.75, 0.003, 0.02);
                    EvoMossBump(albedo, n, p, 22.0, 0.012, moss * coarse, t1, t2, eM);
                    sheenOut = 0.12 * moss;
                }
                else if (kind > 8.5)
                {   // thatch, laid round a roof down the slope (grain a, from ridge to eave). The across coordinate is the
                    // angle round the roof's upright axis, a whole number of strands/leaves round it so there's no seam.
                    // up the slope: the arc up a roof's meridian, from its angle above the base (an even spacing over a dome:
                    // dot(p, a) drifts because a turns from vertex to vertex). Rises toward the ridge, like a.
                    float hgt = dot(p, up), sAl = atan2(hgt, length(p - up * hgt) + 1e-4) * 1.6;
                    float3 e1 = normalize(cross(up, abs(up.z) < 0.9 ? float3(0, 0, 1) : float3(1, 0, 0))), e2 = cross(up, e1);
                    float az = atan2(dot(p, e2), dot(p, e1));
                    float3 acr = normalize(cross(up, p) + 1e-5);                          // across, round the roof
                    if (kind > 9.5)
                    {   // leaf thatch (10): the leaves themselves are modelled (camp.py leaf_roof); each blade has fine veins
                        // running down it, blotches where it dried from green to tan, and a darker, tucked-in top
                        float vr = length(p - up * hgt), nv = 150.0 * exp2(round(log2(max(vr, 0.05) / 1.2)));
                        float cu = az * (nv / 6.2831853) + EvoNoise3(p * 3.0) * 2.0;
                        float k = saturate(2.2 - fwidth(az * nv / 6.2831853) * 3.0);
                        float vein = abs(frac(cu) - 0.5) * 2.0;
                        float dry = EvoNoise3(p * 2.6 + 1.0) * 0.6 + EvoNoise3(p * 9.0 + 3.0) * 0.4;
                        albedo *= lerp(1, 0.86 + 0.2 * vein, k) * (0.86 + 0.28 * EvoNoise3(p * 1.7 + 8.0));
                        albedo = lerp(albedo, dot(albedo, half3(0.3, 0.59, 0.11)) * half3(1.62, 1.12, 0.6), smoothstep(0.56, 0.74, dry) * 0.6);
                        n = normalize(n + acr * (frac(cu) - 0.5) * 0.22 * k);
                        sheenOut = 0.06;
                    }
                    else
                    {   // straw thatch (9): fine stems (~1.6 cm at any radius: twice as many round for each doubling),
                        // each its own tone, wandering a little, with darker gaps here and there between them; the bundles
                        // they lie in are modelled (camp.py thatch_roof), so this is only the grass itself
                        float vr = length(p - up * hgt), ns = 420.0 * exp2(round(log2(max(vr, 0.05) / 1.2)));
                        float cr = az * (ns / 6.2831853) + (EvoNoise3(p * 2.1) - 0.5) * 9.0 + (EvoNoise3(p * 7.0 + 4.0) - 0.5) * 3.0;
                        float w = fwidth(az * ns / 6.2831853);                                  // (stems per pixel)
                        w = min(w, 4.0);
                        float k = saturate(1.7 - w * 1.7), k4 = saturate(1.7 - w * 0.42);
                        float id = floor(cr), f = frac(cr);
                        float len = sAl * 3.2 + EvoHash21(float2(fmod(id, 512.0), 3.0)) * 7.0;   // (a stem ends, another goes on)
                        float tone = EvoHash21(float2(fmod(id, 512.0), floor(len)));
                        float strand = smoothstep(0.0, 0.3, f) * smoothstep(1.0, 0.7, f);
                        float lock4 = EvoNoise3(float3(cr * 0.22, sAl * 1.6, 2.0));              // loose locks of a handful of stems
                        float m = 1;
                        m *= lerp(1, (0.72 + 0.36 * strand) * (0.8 + 0.4 * tone), k);
                        m *= lerp(1, 0.72 + 0.56 * lock4, k4);
                        m *= 0.86 + 0.28 * EvoNoise3(p * 1.9 + 2.0);
                        albedo *= m;
                        albedo = lerp(albedo, dot(albedo, half3(0.3, 0.59, 0.11)) * half3(1.03, 1.0, 0.92), smoothstep(0.55, 0.8, EvoNoise3(p * 1.3 + 9.0)) * 0.45);   // weathered grey in places
                        n = normalize(n + acr * ((f - 0.5) * 0.5 * k + (lock4 - 0.5) * 0.5 * k4));
                        sheenOut = 0.05 * strand;
                    }
                }
                else if (kind > 7.5)
                {   // daub (8): mud mixed with chopped grass, pressed on by hand: broad soft strokes, paler where it dried,
                    // straw flecks lying in it, a few hairline cracks in the driest patches
                    float dry = smoothstep(0.3, 0.72, EvoNoise3(p * 1.5 + 2.0)), damp = EvoNoise3(p * 0.9 + 11.0);
                    float h = dot(p, up);                                                   // (strokes run round the wall)
                    float3 q1 = p + t1 * e, q2 = p + t2 * e;
                    float s0 = EvoNoise3(p * 4.2 + up * h * 6.0 + 3.0), s1 = EvoNoise3(q1 * 4.2 + up * dot(q1, up) * 6.0 + 3.0), s2 = EvoNoise3(q2 * 4.2 + up * dot(q2, up) * 6.0 + 3.0);
                    float l0 = EvoNoise3(p * 1.9 + 7.0), l1 = EvoNoise3(q1 * 1.9 + 7.0), l2 = EvoNoise3(q2 * 1.9 + 7.0);
                    float g1 = (l1 - l0) * 0.07 + (s1 - s0) * 0.03 * coarse, g2 = (l2 - l0) * 0.07 + (s2 - s0) * 0.03 * coarse;
                    n = normalize(n - (t1 * g1 + t2 * g2) / e);
                    albedo *= lerp(half3(0.8, 0.77, 0.75), half3(1.2, 1.2, 1.18), dry) * lerp(1, 0.8, smoothstep(0.5, 0.7, damp));
                    albedo *= lerp(1, 0.82 + 0.36 * s0, coarse);
                    // chopped straw: short pale flecks at two slants
                    float3 r1 = normalize(up + cross(up, n) * 1.7), r2 = normalize(up - cross(up, n) * 1.1);
                    float f1 = EvoNoise3(p * 60.0 - r1 * dot(p, r1) * 50.0), f2 = EvoNoise3(p * 60.0 - r2 * dot(p, r2) * 50.0 + 17.0);
                    float straw = saturate(smoothstep(0.76, 0.84, f1) + smoothstep(0.78, 0.86, f2)) * fine;
                    albedo = lerp(albedo, albedo * half3(1.55, 1.45, 1.2), straw * 0.8);
                    // cracks: thin wandering lines, only where it dried hard
                    float cn = EvoNoise3(p * 5.0 + 21.0) * 0.75 + EvoNoise3(p * 14.0 + 2.0) * 0.25;
                    float crack = (1 - smoothstep(0.006, 0.022 + fw * 0.6, abs(cn - 0.5))) * smoothstep(0.45, 0.8, dry) * coarse;
                    albedo *= 1 - 0.42 * crack;
                }
                else if (kind > 5.5 && kind < 6.5)
                {   // straw (6): long cracks along the grain between slightly raised strands
                    float crev, plate, c1, p1, c2, p2;
                    float h0 = EvoBarkH(p, a, 30.0, crev, plate);
                    float h1 = EvoBarkH(p + t1 * e, a, 30.0, c1, p1), h2 = EvoBarkH(p + t2 * e, a, 30.0, c2, p2);
                    n = normalize(n - (t1 * (h1 - h0) + t2 * (h2 - h0)) / e * 0.002 * fine);
                    albedo *= lerp(1, 0.75, crev * fine) * lerp(1, 0.85 + 0.3 * plate, coarse) * (0.8 + 0.4 * EvoNoise3(p * 5.0 + 3.0));   // (locks of it lighter and darker)
                }
                else if (kind < 2.5)
                {   // cut wood: fine grain along the axis
                    float sAl = dot(p, a); float3 q = p - a * sAl;
                    albedo *= lerp(1, 0.9 + 0.2 * EvoNoise3(q * 45.0 + a * sAl * 5.0), fine);
                }
                else if (kind < 3.5 || kind > 6.5)
                {   // rock (3) and earth (7): soft mottling, a fine grain and the odd dark fleck
                    float m1 = EvoNoise3(p * 2.2), m2 = EvoNoise3(p * 9.0 + 4.0), fl = smoothstep(0.78, 0.86, EvoNoise3(p * 34.0 + 9.0));
                    albedo *= (0.86 + 0.2 * m1) * lerp(1, 0.9 + 0.2 * m2, coarse) * lerp(1, 1 - 0.2 * fl, fine);
                    if (kind < 3.5 && _EvoGroundTexOn > 0.5 && _EvoPlanetR > 0)
                    {   // as the gravel in the ground: a warmer grey, the foot stained by the earth it sits in
                        albedo = lerp(albedo, dot(albedo, half3(0.3, 0.55, 0.15)).xxx * half3(0.88, 1.0, 1.0), 0.74);
                        float foot = 1 - smoothstep(0.0, 0.075, dot(p, up) + (m2 - 0.5) * 0.05);
                        albedo = lerp(albedo, half3(0.092, 0.072, 0.040), foot * 0.42);
                    }
                    float h0 = m2, h1 = EvoNoise3((p + t1 * e) * 9.0 + 4.0), h2 = EvoNoise3((p + t2 * e) * 9.0 + 4.0);
                    n = normalize(n - (t1 * (h1 - h0) + t2 * (h2 - h0)) / e * 0.012 * coarse);
                }
                else if (kind < 4.5)
                {   // fallen leaves: blotches, browning
                    float b = smoothstep(0.5, 0.72, EvoNoise3(p * 16.0));
                    albedo = lerp(albedo, albedo * half3(0.72, 0.58, 0.45), b * 0.6 * coarse);
                }
                else
                {   // moss (5): the colour this world's plants favour; soft cushions (swollen in the vertex shader too),
                    // velvet over them, a fine fuzz of light and dark and a soft sheen at the edge
                    albedo = EvoLeafHue(albedo);
                    if (_EvoGroundTexOn > 0.5 && _EvoPlanetR > 0) albedo = EvoMossOlive(EvoMossOlive(albedo)) * lerp(0.75, 1.32, smoothstep(0.0, 0.09, dot(p, up)));   // the ground's olive, darker at the foot
                    float eM = clamp(fw * 0.75, 0.003, 0.02);
                    EvoMossBump(albedo, n, p, 9.0, 0.022, coarse, t1, t2, eM);          // (as the swelling: same cushions)
                    EvoMossBump(albedo, n, p, 30.0, 0.005, fine, t1, t2, eM);           // and small tufts on them
                    albedo *= lerp(1, 0.8 + 0.4 * EvoNoise3(p * 32.0), fine) * (0.9 + 0.2 * EvoNoise3(p * 5.0));
                    sheenOut = 0.45;
                }
                return sheenOut;
            }
            #endif

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 posOS = v.positionOS.xyz, nrmOS = v.normalOS;
                float evoK; bool evoKeep = EvoCoverFade(evoK); posOS *= evoK;     // ground cover's distance fade (EvoCoverFade.hlsl)
                half mouthIn = EvoFlex(posOS, nrmOS, v.color.rgb);   // creatures: the trunk bends, the jaw drops
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_SKIN) && !defined(_EVO_TEXTURED) && !defined(_EVO_GROUND)
                posOS = EvoEmerge(posOS, v.emerge);
                #endif
                float3 wp = TransformObjectToWorld(posOS);
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_SKIN) && !defined(_EVO_TEXTURED) && !defined(_EVO_GROUND)
                if (v.surf.x > 4.5 && v.surf.x < 5.5)
                {
                    // moss (5) swells in soft cushions, so its outline is lumpy too, not only its shading. Pushed out,
                    // never in: the depth and shadow passes draw the unswollen surface, which stays just behind it
                    float3 mp = wp - TransformObjectToWorld(float3(0, 0, 0));
                    float mcav;
                    wp += normalize(TransformObjectToWorldNormal(nrmOS)) * EvoMossCushion(mp, 9.0, mcav) * 0.022;
                }
                #endif
                #if defined(_EVO_SWAY) || defined(_EVO_BREATHE)
                // motion by height above the plant's base, in world units (any model scale works)
                float3 root = TransformObjectToWorld(float3(0, 0, 0));
                float3 upv = EvoUp(root);
                float3 t1 = normalize(cross(upv, abs(upv.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0))), t2 = cross(upv, t1);
                float h = dot(wp - root, upv);
                #endif
                #if defined(_EVO_SWAY)
                {
                    // grass and flowers in the wind: tips move, roots stay; each clump has its own phase, and gusts roll
                    float k = saturate(h * 2.8); k *= k;
                    float ph = _Time.y * 1.6 + dot(root, float3(0.31, 0.17, 0.23));
                    float gust = 0.6 + 0.4 * sin(_Time.y * 0.45 + dot(root, float3(0.05, 0.03, 0.04)));
                    wp += (t1 * sin(ph) + t2 * cos(ph * 0.83)) * 0.055 * k * gust * (1.0 + max(0.0, h - 0.5) * 0.6);   // tall weed (kelp) waves wider up its length
                }
                #endif
                #if defined(_EVO_BREATHE)
                {
                    // plants breathe: crowns swell and settle slowly and lean a little in the wind (the base stays put)
                    float ph = _Time.y * 0.9 + dot(root, float3(0.13, 0.07, 0.11));
                    float yk = saturate(h / 3.0);
                    float3 rel = wp - root, lat = rel - upv * dot(rel, upv);
                    wp += lat * 0.03 * sin(ph) * yk + (t1 * sin(ph * 0.7) + t2 * cos(ph * 0.6)) * 0.025 * h * yk;
                }
                #endif
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_SKIN) && !defined(_EVO_TEXTURED) && !defined(_EVO_GROUND)
                if (v.leaf.z > 0) wp += EvoCardOffsetN(v.leaf, UNITY_MATRIX_V[0].xyz, UNITY_MATRIX_V[1].xyz, normalize(TransformObjectToWorldNormal(nrmOS)), normalize(TransformObjectToWorldDir(float3(0, 1, 0))));
                else if (_EvoPondSway > 0) wp += EvoPondSway(v.leaf.x, v.leaf.y, v.leaf.w);   // (Pond stems: height, phase, plant height)
                #endif
                #if defined(_EVO_SKIN)
                float2 hi = EvoStudioHi();
                if (_EvoTouchK.y > 0 || hi.y > 0)
                {
                    float3 nW = TransformObjectToWorldNormal(nrmOS);
                    // pressed: the flesh gives under your hand (a smooth dimple, a quarter of the touch's radius deep)
                    float r = max(_EvoTouch.w, 1e-4);
                    float k = 1 - saturate(length(wp - _EvoTouch.xyz) / r); k = k * k * (3 - 2 * k);
                    wp -= nW * k * _EvoTouchK.y * r * 0.25;
                    // strained: a fine shiver through the taut skin
                    wp += nW * sin(_Time.y * 47 + dot(wp, float3(31, 17, 23))) * hi.y * 0.004;
                }
                #endif
                o.positionWS = EvoCurve(wp);     // the globe bend
                o.normalWS = TransformObjectToWorldNormal(nrmOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                if (!evoKeep) o.positionCS = 0;
                half3 c = v.color.rgb;
                #if defined(_EVO_RECOLOR)
                c = EvoRecolour(c, EVO_RECOL);
                #endif
                c = lerp(c, half3(0.30, 0.07, 0.09), mouthIn);   // an open mouth: its dark red inside (whatever its colour)
                c = EvoTameColour(c, _ChromaCap);    // (after the recolour: its saturation scale could push past the palette)
                #if !defined(UNITY_COLORSPACE_GAMMA)
                c = SRGBToLinear(c);
                #endif
                o.color = half4(c, v.color.a);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                #if defined(_EVO_SKIN)
                o.positionOS = v.positionOS.xyz;
                o.skin = v.skin;
                o.skinStyle = v.skinStyle;
                o.surfS = v.surfS;
                {
                    half3 sp = v.spot.rgb;
                    #if defined(_EVO_RECOLOR)
                    sp = EvoRecolour(sp, EVO_RECOL);
                    #endif
                    sp = EvoTameColour(sp, _ChromaCap);
                    #if !defined(UNITY_COLORSPACE_GAMMA)
                    sp = SRGBToLinear(sp);
                    #endif
                    o.spot = half4(sp, v.spot.w);
                }
                o.hi = half2(hi);
                #elif defined(_EVO_TEXTURED)
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                #elif defined(_EVO_GROUND)
                o.ground = v.ground;
                o.faceWS = float4(TransformObjectToWorldNormal(v.face.xyz), v.face.w);
                #elif defined(_EVO_FOLIAGE)
                o.leaf = v.leaf.z > 0 ? float4(v.leaf.xy, 1, v.leaf.w) : float4(v.leaf.x, 0, 0, 0);   // a card; else x 0.3 a crown's core
                o.surf = float4(v.surf.x, v.surf.x > 19.5 ? v.surf.yzw : v.surf.x > 0.5 ? normalize(TransformObjectToWorldDir(v.surf.yzw)) : float3(0, 1, 0));
                o.surfP = TransformObjectToWorld(v.positionOS.xyz) - TransformObjectToWorld(float3(0, 0, 0));
                #endif
                return o;
            }

            half4 frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                half glowA = i.color.a;
                #if defined(_EVO_TEXTURED)
                half texA;
                half3 texCol = EvoTextured(i.uv, texA);
                clip(texA - _Cutoff);
                if (!front) n = -n;                                  // two-sided leaf cards light from the side you see
                glowA = 0;
                #endif
                half cardA = 1;
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_SKIN) && !defined(_EVO_TEXTURED) && !defined(_EVO_GROUND)
                half cardR = 0, stroke = 0;
                if (i.leaf.z > 0.5)
                {
                    float leafId;
                    float m = EvoCardMask(i.leaf.xy, i.leaf.w, leafId), fw = max(fwidth(m), 1e-4);
                    clip(m + fw * 0.5);
                    cardA = saturate(m / fw + 0.5);                                   // alpha to coverage: soft cut edges
                    cardR = length(i.leaf.xy);
                    // each clump is a little rounded of its own (the crown stays the big ball), and brushed in strokes
                    if (i.leaf.w < 1.5 || i.leaf.w > 5.5) n = normalize(n + (UNITY_MATRIX_V[0].xyz * i.leaf.x + UNITY_MATRIX_V[1].xyz * i.leaf.y) * 0.35);   // (a laid card keeps the roof's)
                    stroke = leafId;                                                    // each leaf its own shade
                }
                else EvoPondFade(i.positionWS, i.positionCS.xy);
                #endif
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.positionWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                // the sun goes out as it sets: once it is under this spot's horizon the planet is between them (the
                // shadow map can't see that), so nothing is lit from below at night: leaf cards, which light from the
                // side you see, and the light through them glowed all night
                light.color *= saturate((dot(EvoUp(i.positionWS), light.direction) + 0.08) * 7.0);
                half shadow = light.shadowAttenuation * light.distanceAttenuation;

                half directAO = 1, indirectAO = 1;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                directAO = ao.directAmbientOcclusion;
                indirectAO = ao.indirectAmbientOcclusion;
                #endif

                half3 albedo = i.color.rgb;
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_SKIN) && !defined(_EVO_TEXTURED) && !defined(_EVO_GROUND)
                albedo *= lerp(1, 0.8 + 0.4 * stroke, i.leaf.z);
                half surfSheen = 0;
                if (i.surf.x > 0.5) surfSheen = EvoSurfaceDetail(albedo, n, i.surf, i.surfP, EvoUp(i.positionWS), normalize(cross(ddy(i.positionWS), ddx(i.positionWS))));
                #endif
                float3 dbgSand = 0; float dbgOn = 0;
                #if defined(_EVO_TEXTURED)
                albedo = texCol;
                #endif
                half specK = 1, sheen = 0;
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_SKIN) && !defined(_EVO_TEXTURED) && !defined(_EVO_GROUND)
                sheen += surfSheen;
                #endif
                #if defined(_EVO_SKIN)
                {
                    // fade the detail out where a pixel covers several scales (no shimmer at a distance), sooner for a finer
                    // pattern (skinStyle.x)
                    // _SkinScale / _SkinDetail: the creatures wear their skins chunky and soft, a pattern painted on clay
                    // rather than fine realistic relief (it set them apart from the smooth, big-shaped plants and land)
                    float4 style = i.skinStyle;
                    if (style.x > 0) style.x *= _SkinScale;
                    float fw = length(fwidth(i.positionOS));
                    float fade = saturate(1.8 - fw * 34 * max(1, style.x)) * saturate(dot(i.skin, 1) * 4) * _SkinDetail;
                    EvoSkinOut sk = EvoSkin(i.positionOS, i.skin, style);
                    if (fade > 0.001)
                    {
                        // the bump from the pattern's height a small step either way along the surface (object space), not
                        // from screen-space derivatives: those are shared by each 2x2 block of pixels and turned the
                        // pattern blocky. The step grows with the pixel's footprint, which also smooths the pattern
                        // as it shrinks into the distance instead of letting it alias.
                        float3 nO = TransformWorldToObjectNormal(n);
                        float3 t1 = normalize(cross(nO, abs(nO.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
                        float3 t2 = cross(nO, t1);
                        float e = clamp(fw * 0.75, 0.0015, 0.02);
                        float h1 = EvoSkin(i.positionOS + t1 * e, i.skin, style).height;
                        float h2 = EvoSkin(i.positionOS + t2 * e, i.skin, style).height;
                        float3 grad = (t1 * (h1 - sk.height) + t2 * (h2 - sk.height)) / e;
                        n = TransformObjectToWorldNormal(normalize(nO - grad * fade));
                    }
                    albedo *= lerp(1, saturate(sk.tone), fade);
                    specK = max(0.1, 1 + sk.spec * fade);
                    sheen = sk.sheen * fade;
                }
                #endif
                // the CG skin (Inspo/STYLE.md 11): which kind of surface this is, from the part's pattern and spec
                half cgOn = 0, cgEye = 0, cgHard = 0, cgMem = 0, cgSkin = 0, cgCav = 1;
                #if defined(_EVO_SKIN)
                if (i.surfS.x + i.surfS.y > 0.001)              // (bodies from before it carry no data: the old look)
                {
                    cgOn = 1;
                    EvoVeilClip(i.surfS.z);
                    if (_EvoVeil > 0.5 && _EvoVeil < 1.5)
                    {   // the body's cut edge, antialiased (alpha to coverage) instead of stair-stepped
                        float mc = EvoMemW(i.surfS.z);
                        cardA = saturate((0.85 - mc) / max(fwidth(mc), 1e-3));
                    }
                    int pat = (int)round(i.surfS.z);
                    half spec = i.surfS.y;
                    cgEye = pat == 3;
                    cgMem = pat == 4 || pat == 5;
                    cgHard = pat == 2 ? 1 : pat == 0 ? smoothstep(0.52, 0.62, spec) : 0;   // teeth, horn, claws, hooves; shell
                    cgSkin = (1 - cgEye) * (1 - cgMem) * (1 - cgHard);
                    cgCav = lerp(1, saturate(i.surfS.x), _CavityK);
                    float4 st = i.skinStyle; if (st.x <= 0) st = float4(1, 0, 0, 0.25);
                    float fw = length(fwidth(i.positionOS));
                    // mottling: spotted skin (pattern 1) fully, warning-striped skin a little, plain limbs lightly
                    half mk = (pat == 1 ? 1 : pat == 6 ? 0.7 : pat == 0 ? 0.6 * cgSkin : 0) * _MottleK;
                    if (mk > 0.001)
                    {
                        float mfade = saturate(1.6 - fw * 40 * st.x);
                        albedo = EvoMottle(i.positionOS, albedo, i.spot.rgb, saturate(i.spot.w * 1.15) * mk, st.x, st.w, mfade);
                    }
                    // pastel skins a touch richer than their palette entry (the reference's saturated colour); skins already
                    // vivid stay as they are (no neon), and never the eyes or teeth
                    half mxC = max(albedo.r, max(albedo.g, albedo.b)), mnC = min(albedo.r, min(albedo.g, albedo.b));
                    half satC = (mxC - mnC) / max(mxC, 1e-3);
                    albedo = EvoSaturate(albedo, 1 + 0.35 * (cgSkin + cgMem) * saturate(1 - satC * 1.4));
                    // pores and small bumps on bare skin (less under fur and feathers; none on eyes, teeth, horn)
                    half pk = cgSkin * saturate(1 - 0.85 * (i.skin.y + i.skin.z)) * _PoreK * saturate(1.5 - fw * 70 * st.x);
                    if (pk > 0.001)
                    {
                        float3 nO = TransformWorldToObjectNormal(n);
                        float3 t1 = normalize(cross(nO, abs(nO.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
                        float3 t2 = cross(nO, t1);
                        float e = clamp(fw * 0.6, 0.0008, 0.008);
                        float h0 = EvoPoreH(i.positionOS, st.x);
                        float h1 = EvoPoreH(i.positionOS + t1 * e, st.x), h2 = EvoPoreH(i.positionOS + t2 * e, st.x);
                        float3 grad = (t1 * (h1 - h0) + t2 * (h2 - h0)) / e;
                        n = TransformObjectToWorldNormal(normalize(nO - grad * 0.0035 * pk));
                        albedo *= 1 + 0.12 * h0 * pk;                // pits a shade darker
                    }
                    // creases: darker and warmer, richer (blood in the folds), not grey
                    half cv = 1 - cgCav;
                    albedo = lerp(albedo, albedo * albedo * 1.5, cv * 0.5 * (1 - cgEye));
                    albedo *= 1 - 0.45 * cv;
                    indirectAO *= 1 - 0.5 * cv;
                }
                #endif
                half groundRock = 0;
                half groundWet = 0;
                half3 volcEmit = 0;
                #if defined(_EVO_GROUND)
                {
                    // The ground. Colour: the baked base (EvoWorld: grass greening by water, bare patches, beaches, rock)
                    // tinted live by the climate (khaki in the hot belt, pale sage toward the cold, icy at the poles; snow
                    // is _EVO_SNOW's) and darkened to forest floor under the woods (EvoCanopy), so it follows the seasons,
                    // the fronts and the woods as they spread or die. Texture by what it is, fading with distance (no
                    // shimmer far off): grass soft and lumpy, sand finely grained, rock hard and cracked, bare earth
                    // crumbly, the bed under water in still ripples. No branches around the bump: it needs derivatives.
                    float3 wp = i.positionWS;
                    dbgOn = 1;
                    // the corners' normal, colour, kind and water distance: a smooth spline through them on the planet
                    // (EvoGroundSmooth.hlsl), not straight across each triangle (every facet showed)
                    float4 gKind = i.ground; float gWd = i.faceWS.w;
                    if (_EvoGroundSm.x > 0.5)
                    {
                        EvoGroundSmS sm = EvoGroundSmooth(wp);
                        n = sm.n; gKind = sm.kind; gWd = sm.wd;
                        half3 sc = EvoTameColour(sm.col, _ChromaCap);
                        #if !defined(UNITY_COLORSPACE_GAMMA)
                        sc = SRGBToLinear(sc);
                        #endif
                        albedo = sc;
                    }
                    float gfade = saturate(1.6 - distance(_WorldSpaceCameraPos, wp) / 45);
                    float sandK = saturate(gKind.x), rockK = saturate(gKind.y), wetK = saturate(gKind.z), dirtK = saturate(gKind.w);
                    // break the rock's edge up with a little noise, so it wanders instead of following the triangles
                    float edgeN = EvoNoise(wp * 0.45 + 51) * 0.7 + EvoNoise(wp * 1.3 + 53) * 0.3;
                    float rockE = saturate(rockK + (edgeN - 0.5) * 0.9 * saturate(rockK * (1 - rockK) * 4));
                    // (the rock's own colour, below, follows the wandering edge)
                    rockK = rockE;
                    groundRock = rockK;
                    if (_EvoPlanetR > 0)
                    {
                        // the shore, per pixel from the distance to the water (EvoWorld bakes only that per corner: the
                        // beach and the wet bed baked per corner zigzagged along the triangles). A little noise lets it
                        // wander instead of running in straight segments.
                        float wd = gWd + (EvoNoise(wp * 0.35 + 61) - 0.5) * 1.2 + (EvoNoise(wp * 1.1 + 67) - 0.5) * 0.4;
                        float wetS = smoothstep(-0.2, 0.2, wd);
                        float beach = saturate((wd + 2.6) / 1.8) * (1 - wetS) * (1 - rockK);
                        half3 sandC = SRGBToLinear(half3(0.992, 0.796, 0.69) * 0.86);  // palette 63, a step down in value
                        half3 bedC = SRGBToLinear(half3(0.565, 0.527, 0.470));         // sand and palette 35 mud, as EvoWorld's
                        // low ground is sand too (EvoWorld bakes it only where it's cold enough for ice instead)
                        float hh = length(wp) - _EvoPlanetR + (EvoNoise(wp * 0.5 + 81) - 0.5) * 0.25;
                        float warm = smoothstep(0.15, 0.19, EvoGroundTemperature(wp));
                        // (ground.z on the planet: distance from the nearest river's edge, EvoWorld.RiverEdge)
                        float riverD = gKind.z + (EvoNoise(wp * 0.4 + 91) - 0.5) * 1.2;
                        // low ground is sand only toward a lake or the sea (inland hollows stay as they are: a spring in
                        // one sat in a sandy disc), and not by rivers (their banks are by distance, below)
                        float low = saturate((0.9 - hh) / 0.5) * smoothstep(7.0, 11.0, riverD) * (1 - smoothstep(8.0, 18.0, -gWd));
                        float bank = 1 - smoothstep(1.5, 4.5, riverD);                           // a sandy strip along each river
                        dbgSand = float3(beach, bank, low);
                        beach = max(beach, saturate(max(low, bank)) * (1 - wetS) * (1 - rockK) * warm);
                        if (_EvoGroundTexOn > 0.5) sandC = SRGBToLinear(half3(0.93, 0.79, 0.65) * 0.84) * (1 - 0.3 * smoothstep(-1.5, -0.3, wd));   // damp by the water
                        albedo = lerp(albedo, sandC * (0.95 + 0.1 * EvoNoise(wp * 0.8 + 71)), beach);
                        albedo = lerp(albedo, bedC, wetS);
                        // a river's bed is wet and dark under its water, damp a little way up the bank: bright beach sand there
                        // showed through as pale patches wherever the water ran thin (at junctions, bends)
                        float wetR = (1 - smoothstep(-0.5, 1.2, riverD)) * (1 - rockK);
                        float dampR = (1 - smoothstep(_EvoGroundTexOn > 0.5 ? 2.5 : 1.2, _EvoGroundTexOn > 0.5 ? 3.3 : 3.2, riverD)) * (1 - wetR) * (1 - rockK);
                        half3 riverBedC = SRGBToLinear(half3(0.40, 0.45, 0.38));   // (matched on screen to the river's water between core and shallows)
                        albedo = lerp(albedo, riverBedC, wetR * 0.9);
                        albedo *= 1 - (_EvoGroundTexOn > 0.5 ? 0.42 : 0.3) * dampR;                  // wet sand along the waterline (EvoRiver ends its water ~1.4..2.5 out)
                        sandK = max(sandK, beach);
                        wetK = wetS;                 // (ground.z is the river distance on the planet, not wetness)
                        rockK *= 1 - wetS;
                    }
                    // (rock used to lean toward each triangle's flat face here: chiselled facets, which the style has no
                    // place for. Its forms stay as smooth as the rest; its detail is the layers below.)
                    float landK = 1 - wetK;
                    float soilK = (1 - rockK) * landK;                       // anything that isn't rock or under water
                    float grassK = (1 - sandK) * (1 - dirtK) * soilK;
                    float earthK = saturate(sandK + dirtK) * soilK;          // bare earth showing (sand, dirt; grass gaps below)
                    float patchBand = 0;
                    float canopy = 0;
                    bool matOn = _EvoGroundTexOn > 0.5 && _EvoPlanetR > 0;      // the floor's materials (EvoGroundMat.hlsl)
                    if (_EvoPlanetR > 0 && _EvoCanopyOn > 0)
                    {
                        float3 un = normalize(wp);
                        float2 cuv = float2(atan2(un.z, un.x) * 0.15915494 + 0.5, asin(clamp(un.y, -1, 1)) * 0.31830989 + 0.5);
                        canopy = SAMPLE_TEXTURE2D_LOD(_EvoCanopy, sampler_EvoCanopy, cuv, 0).a;   // (rgb: the woods' colour, for the grass)
                    }
                    EvoGMat gm = EvoGMatFlat(), gmSoil = gm, gmThatch = gm;
                    EvoGMat mats[8]; [unroll] for (int gi = 0; gi < 8; gi++) mats[gi] = gm;
                    float gnear = 0, gpick = 0, gstone = 0, glit = 0, glitW = 0, gdrift = 0;
                    float3 gwob = 0; float gn1 = 0.5, gn2 = 0.5, gclump = 0;             // broad noise (3 at 0.7, one at 1.3 and 3.7 a metre), shared by all that wander: noise is what costs here
                    [branch] if (matOn)
                    {
                        gnear = smoothstep(0.05, 0.012, length(fwidth(wp)));             // the materials' heights can still be told apart
                        gpick = smoothstep(0.42, 0.58, EvoGNoise(wp * 0.31 + 19));
                        gn1 = EvoGNoise(wp * 1.3 + 3); gn2 = EvoGNoise(wp * 3.7 + 8);
                        gwob = float3(edgeN, EvoGNoise(wp * 0.7 + 61), EvoGNoise(wp * 0.7 + 67)) - 0.5;
                        float gn0 = EvoGNoise(wp * 0.27 + 51);
                        gdrift = smoothstep(0.5, 0.85, gn0 * 0.55 + gn1 * 0.45);
                        gclump = smoothstep(0.44, 0.56, gn0 * 0.5 + gwob.y * 0.32 + 0.16 + gn1 * 0.18) * 2 - 1;      // -1 or 1, clumps 2 to 5 m across       // where gravel gathers
                        glitW = saturate(canopy * 1.5 - 0.15) * soilK * (1 - sandK) * (0.35 + 0.65 * smoothstep(0.35, 0.6, gwob.z + 0.5));
                        float gsand = sandK * soilK;
                        float want[8] = { soilK * (1 - gpick), soilK * gpick, max(grassK, rockK * landK), gsand * (1 - gpick), gsand * gpick, glitW, max(gdrift * soilK, wetK * landK), rockK * landK };
                        // (which sheet the textures lie on changes over along a wandering line, not a straight one)
                        EvoGMatAll(wp, ddx(wp), ddy(wp), normalize(normalize(wp) + gwob * 0.12), normalize(n + gwob * 0.16), want, mats);
                        gmSoil = EvoGMatPair(mats[EVO_GT_SOIL], mats[EVO_GT_SOIL2], gpick);
                        gmThatch = mats[EVO_GT_THATCH];
                        float busy = lerp(0.58, 1.1, smoothstep(0.4, 0.68, gwob.y + 0.5));       // quiet trodden stretches between the crumbly ones
                        gmSoil.t *= busy; gmSoil.g *= busy;
                        gm = gmSoil;
                    }
                    if (_EvoPlanetR > 0 && _EvoGrassGround > 0)
                    {
                        // the grass's soil (EvoGrass.hlsl: the same patches EvoGroundCover grows the clumps in): dark grassy
                        // earth under a patch, warm grainy bare dirt between (Savage Planet), a darker band where they meet.
                        // Far off, where no blades are drawn, a patch takes the grass's own colour: the field carries on,
                        // painted, past the meshes. Where a pixel covers several patches they average (no shimmer).
                        float3 pb = normalize(wp) * _EvoPlanetR;
                        float Tg = EvoGroundTemperature(wp), wdG = gWd;
                        float3 pbw = pb;                                      // (its edge wandering half a metre: the patches' noise runs straight along its grid)
                        pbw += gwob * 2.4;
                        float m = EvoGrassPatch(pbw, wdG, Tg, canopy);
                        float wetness = smoothstep(-30, -6, wdG);
                        float cut = lerp(0.42, 0.2, wetness) + 0.1 * EvoAridDry(pb, Tg) + 0.12 * canopy;
                        float patchFine = smoothstep(2.5, 0.8, length(fwidth(pb)));
                        if (matOn) m = saturate(m + ((gn1 - 0.5) * 0.9 * smoothstep(0.22, 0.05, length(fwidth(wp))) + gwob.x * 0.5 + (gn2 - 0.5) * 0.5 * smoothstep(0.1, 0.03, length(fwidth(wp)))) * saturate(m * (1 - m) * 4));
                        m = lerp(saturate(0.5 + (0.5 - cut) * 2.5), m, patchFine);
                        if (matOn) m = lerp(m, EvoGMatOver(gmSoil.h, gmThatch.h, m, 0.42), gnear);          // thatch fraying over the soil, not a soft edge
                        half3 gBase = EvoGrassBase(wdG, Tg, pb);
                        if (_EvoCanopyOn > 0) gBase = EvoGrassWoodHue(gBase, SAMPLE_TEXTURE2D_LOD(_EvoCanopy, sampler_EvoCanopy, EvoGrassCanopyUV(wp), 0).rgb, 0.9);
                        float camD = distance(_WorldSpaceCameraPos, wp);
                        float farK = smoothstep(35, 110, camD);
                        // the roots' colour close up (a glimpse down reads as deep grass); a few metres off it lifts toward
                        // the blades' own soft tone, so the gaps between them don't flicker dark against bright tips
                        float gapT = 1 - saturate((camD - 2.5) / 10);                // (eased as the blades' own fade, EvoGrass.shader)
                        half3 patchC = lerp(gBase * half3(0.42, 0.45, 0.28), gBase * 0.72, 1 - gapT * gapT);
                        patchC = lerp(patchC, gBase * 0.92, farK);
                        float grain = 0.5;
                        [branch] if (!matOn) grain = EvoGrassNoise(wp * 6.0) * 0.55 + EvoGrassNoise(wp * 19.0 + 5) * 0.45;
                        // mid-value warm earth (it was the brightest thing in view), painted further by EvoEarth below
                        half3 dirtC = matOn ? half3(0.50, 0.425, 0.335) : half3(0.60, 0.47, 0.33) * (0.92 + 0.16 * lerp(0.5, grain, gfade));
                        float band = (1 - abs(m * 2 - 1)) * (1 - farK);
                        if (matOn)
                        {   // from further off the blades run out: the country's tufts and hollows are painted instead
                            float broad = smoothstep(14, 45, camD);
                            m = lerp(m, smoothstep(0.32, 0.68, m), broad * patchFine);
                            half pl = dot(patchC, half3(0.3, 0.55, 0.15));
                            patchC = lerp(patchC, pl.xxx, 0.42 * broad) * (1 + (0.11 * gclump + 0.12 * gwob.z) * broad);      // (broad patches only: finer noise lies in streaks on a slope seen flat)
                            dirtC *= 1 - 0.09 * gclump * broad;
                            gmThatch.t *= 1 - 0.8 * broad; gmThatch.g *= 1 - 0.7 * broad;
                        }
                        if (matOn) { dirtC = lerp(dirtC, patchC, 0.10 + 0.16 * farK); patchC = lerp(patchC, dirtC, 0.14 * farK); }     // one country, not green on orange
                        half3 gc = lerp(dirtC, patchC, m) * (1 - 0.22 * band);
                        albedo = lerp(albedo, SRGBToLinear(gc), grassK);
                        earthK = max(earthK, grassK * (1 - m) * (1 - farK));
                        patchBand = band * grassK;
                        gm = EvoGMatLerp(gmSoil, gmThatch, m * grassK);
                    }
                    if (_EvoPlanetR > 0)
                    {
                        float T = EvoGroundTemperature(wp);
                        // palette 4 (dry khaki), 38 (tundra sage), 8 (ice), forest floor between 24 and 25
                        half3 dryC = SRGBToLinear(half3(0.671, 0.580, 0.478)), tundraC = SRGBToLinear(half3(0.698, 0.729, 0.565));
                        half3 iceC = SRGBToLinear(half3(0.780, 0.863, 0.816)), forestC = SRGBToLinear(half3(0.35, 0.31, 0.17));
                        albedo = lerp(albedo, dryC, EvoAridDry(wp, T) * 0.8 * grassK);
                        albedo = lerp(albedo, tundraC, saturate((0.34 - T) * 6) * soilK);
                        albedo = lerp(albedo, iceC, saturate((0.17 - T) * 10) * soilK);
                        float under = canopy * (1 - sandK) * soilK;
                        albedo = lerp(albedo, forestC, under * 0.45) * (1 - 0.12 * under);
                    }
                    float rockMoss = 0;
                    [branch] if (rockK > 0.001)
                    {
                        // Rock, painted: cool blue-grey (palette 7, as the stones lying on it) a step down in value, warmer
                        // and darker in big patches, streaked down the slope by the rain, the layers' rises in shade, and
                        // lime moss on the treads and the flatter tops (as the stones' moss caps) where it is mild
                        float3 upR = _EvoPlanetR > 0 ? normalize(wp) : float3(0, 1, 0);
                        float hgtR = _EvoPlanetR > 0 ? length(wp) - _EvoPlanetR : wp.y;
                        half3 stoneC = SRGBToLinear(half3(0.608, 0.671, 0.698)) * 0.78;            // palette 7
                        half3 deepC = SRGBToLinear(half3(0.384, 0.333, 0.396));                    // palette 2
                        half3 paleC = SRGBToLinear(half3(0.780, 0.863, 0.816)) * 0.8;              // palette 8
                        float bigR = EvoNoise(wp * 0.05 + 71) * 0.65 + EvoNoise(wp * 0.17 + 73) * 0.35;
                        half3 rc = lerp(deepC, stoneC, smoothstep(0.2, 0.7, bigR));
                        rc = lerp(rc, paleC, smoothstep(0.62, 0.9, bigR) * 0.45);
                        float3 lat = wp - upR * dot(wp, upR);                                       // streaks: long down the slope
                        float streak = EvoNoise(lat * 0.9 + upR * hgtR * 0.06 + 77);
                        rc *= 0.9 + 0.18 * streak;
                        float rise;
                        EvoRockLayers(wp, rise);
                        rise *= 1 - smoothstep(0.86, 1.0, rise);                                    // (back to 0 at the lip: it stepped there, cutting straight lines through the moss)
                        float riseBand = rise * (1 - rise) * 4;                                     // mid-rise: the ledge's face
                        rc *= 1 - 0.08 * riseBand - 0.04 * rise;
                        float Tm = _EvoPlanetR > 0 ? EvoGroundTemperature(wp) : 0.5;
                        float mild = smoothstep(0.2, 0.32, Tm) * (1 - smoothstep(0.84, 0.95, Tm));
                        float flat = smoothstep(0.55, 0.85, dot(n, upR));
                        float mossN = EvoNoise(wp * 0.6 + 83) * 0.7 + EvoNoise(wp * 2.3 + 87) * 0.3;
                        float moss = saturate(flat * (1 - rise) * 1.3 + flat * 0.3) * smoothstep(0.45, 0.65, mossN) * mild;
                        int mvi; float mvd;
                        if (_EvoVentN > 0) moss *= 1 - smoothstep(0.1, 0.5, EvoVolcanoK(wp, mvi, mvd));   // not on a live cone
                        half3 mossC = lerp(SRGBToLinear(half3(0.635, 0.663, 0.278)), SRGBToLinear(half3(0.569, 0.859, 0.412)), mossN) * 0.8;   // palette 23, 32
                        mossC = EvoLeafHue(mossC);                                                   // the colour this world's plants favour
                        float mcav;
                        float mdome = EvoMossCushion(wp, 1.1, mcav);
                        // it grows in cushions: its edge breaks up round them instead of fading smoothly, and it is shaded
                        // down between them and lit on their tops
                        moss = saturate(moss * (0.35 + 1.1 * mdome)) * smoothstep(0.08, 0.3, moss);
                        if (matOn)
                        {
                            moss *= 1 - EvoPathK(normalize(wp) * _EvoPlanetR);               // trodden off the walkways
                            mossC = EvoMossOlive(mossC);
                            moss = lerp(moss, smoothstep(0.30, 0.62, moss + (0.5 - mats[EVO_GT_ROCK].h) * 0.6 + (gmThatch.h - 0.62) * 0.9 + (gn2 - 0.5) * 0.35) * saturate(moss * 3), gnear);
                            rc *= 1 - 0.3 * saturate(moss * (1 - moss) * 4) * gnear;   // the cracks and hollows first, a broken edge
                        }
                        mossC *= 0.62 + 0.46 * mdome;
                        rc = lerp(rc, mossC, moss * 0.72);
                        rockMoss = moss * 0.72 * rockK;
                        // close up: soft mottling and the odd dark fleck (STYLE.md 9, as the stones)
                        float fleckR = smoothstep(0.74, 0.88, EvoNoise(wp * 16.0 + 93));
                        rc *= lerp(1, (0.88 + 0.24 * EvoNoise(wp * 1.3 + 91)) * (1 - 0.22 * fleckR), gfade);
                        // a soft dark seam where the rock meets the soil (STYLE.md: contact darkening)
                        float seam = saturate(rockK * (1 - rockK) * 4);
                        rc *= 1 - 0.2 * seam;
                        albedo = lerp(albedo, rc, rockK);
                    }
                    // the bump from the height a small step either way along the ground, not from screen-space
                    // derivatives (shared by each 2x2 block of pixels: blocky on rock). The step grows with the pixel's
                    // footprint, which smooths the pattern into the distance instead of letting it alias.
                    float grassH, gh_;
                    float fine = smoothstep(0.25, 0.08, length(fwidth(wp)));   // the pixel's footprint on the ground
                    if (_EvoPlanetR > 0)
                    {
                        // wet where it rains (EvoClimate.hlsl EvoRain, as the clouds and the falling drops), not where it
                        // snows: darker (soil and rock most, the grass a little), and glossy (below, in the light)
                        float wetR = EvoRainK(wp) * smoothstep(0.12, 0.18, EvoTemperature(wp)) * landK;
                        albedo *= 1 - wetR * lerp(0.32, 0.14, grassK);
                        groundWet = wetR;
                    }
                    #if defined(_EVO_SNOW)
                    // snow lying on rock fills its ledges and cracks: the bump fades under it (_EVO_SNOW paints it white
                    // below; the ledges showed through as dark stripes)
                    if (_EvoPlanetR > 0 && rockK > 0.001)
                    {
                        float snowLie = smoothstep(0.17, 0.07, EvoTemperature(wp));
                        rockK *= 1 - 0.8 * snowLie; rockMoss *= 1 - snowLie;
                    }
                    #endif
                    float h0 = 0; grassH = 0.5;
                    [branch] if (!matOn) h0 = EvoGroundHeight(wp, grassK, sandK, soilK, rockK, landK, dirtK, wetK, canopy, fine, grassH, earthK, rockMoss);
                    [branch] if (matOn)
                    {
                        // sand over the soil, litter under the trees, drifts of gravel in the bare earth and along the water
                        EvoGMat sd = EvoGMatPair(mats[EVO_GT_SAND], mats[EVO_GT_SAND2], gpick), gv = mats[EVO_GT_GRAVEL], rk = mats[EVO_GT_ROCK];
                        float gsand = sandK * soilK, soilOnly = saturate(1 - grassK * (1 - earthK) - gsand);
                        gm.g *= 1 - 0.42 * soilOnly;                                                             // (soil is trodden: its crumbs shallow)
                        if (gsand > 0.004) gm = EvoGMatLerp(gm, sd, EvoGMatOver(gm.h, sd.h, gsand, 0.25));
                        if (glitW > 0.01) { glit = EvoGMatOver(gm.h, mats[EVO_GT_LITTER].h, glitW * 0.8, 0.12); gm = EvoGMatLerp(gm, mats[EVO_GT_LITTER], glit); }
                        float grav = max(gdrift * 0.75 * earthK, wetK * landK) * (1 - 0.7 * glit);
                        if (grav > 0.01) { gstone = EvoGMatOver(gm.h, gv.h, grav * 0.64, 0.06) * smoothstep(0.3, 0.42, gv.h); gm = EvoGMatLerp(gm, gv, gstone); }
                        float mossy = saturate(rockMoss / max(rockK, 0.01));
                        rk.g *= 1 - 0.7 * mossy; rk.t *= 1 - 0.6 * mossy;
                        rk.g += gmThatch.g * 0.55 * mossy; rk.t += gmThatch.t * 0.75 * mossy;           // a short pile on the moss
                        gm = EvoGMatLerp(gm, rk, rockK * landK);
                        // broad soft lumps under it all, so the ground isn't a smooth ball with a print on it
                        float e = max(0.06, length(fwidth(wp)));
                        float3 t1 = normalize(cross(n, abs(n.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0))), t2 = cross(n, t1);
                        #define EVO_LUMP(q) (EvoGNoise((q) * 1.1 + 5) * 0.17)
                        float lumpK = gfade * landK * (1 + rockK) * (1 - 0.85 * soilK * smoothstep(10, 32, distance(_WorldSpaceCameraPos, wp))), l0 = 0;     // (not on far soil or grass: streaks again)
                        float3 gl = 0;
                        [branch] if (lumpK > 0.01) l0 = EVO_LUMP(wp);
                        [branch] if (lumpK > 0.01) gl = (t1 * (EVO_LUMP(wp + t1 * e) - l0) + t2 * (EVO_LUMP(wp + t2 * e) - l0)) / e * lumpK;
                        float bump = lerp(0.62, 0.72, rockK) * (1 - 0.35 * wetK) * (1 - 0.3 * sandK * soilK);
                        float3 g = gm.g * bump; g -= n * dot(g, n);
                        n = normalize(n - g - gl);
                        indirectAO *= lerp(0.72, 1.06, saturate(gm.h * 1.25));
                        grassH = gm.h;
                    }
                    else if (gfade > 0.001)
                    {
                        float3 t1 = normalize(cross(n, abs(n.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
                        float3 t2 = cross(n, t1);
                        float e = clamp(length(fwidth(wp)) * 0.75, 0.01, 0.2);
                        float h1 = EvoGroundHeight(wp + t1 * e, grassK, sandK, soilK, rockK, landK, dirtK, wetK, canopy, fine, gh_, earthK, rockMoss);
                        float h2 = EvoGroundHeight(wp + t2 * e, grassK, sandK, soilK, rockK, landK, dirtK, wetK, canopy, fine, gh_, earthK, rockMoss);
                        n = normalize(n - (t1 * (h1 - h0) + t2 * (h2 - h0)) / e * gfade);
                    }
                    float mott = matOn ? gwob.z + 0.5 : EvoNoise(wp * 0.9 + 5);
                    albedo *= lerp(1, (0.86 + 0.28 * mott) * (0.9 + 0.12 * grassH), gfade * soilK * (1 - earthK));
                    [branch] if (matOn)
                    {
                        // the same big damp and dry patches, then what the ground is made of: its tone over the biome's
                        // colour, leaves in the litter, grey stones where they stand out
                        float big = EvoGNoise(wp * 0.16 + 3) * 0.5 + EvoGNoise(wp * 0.45 + 7) * 0.32 + gn1 * 0.12 + gn2 * 0.06;
                        float damp = 1 - smoothstep(0.34, 0.55, big), dry = smoothstep(0.58, 0.8, big);
                        half3 e = albedo;
                        e = lerp(e, e * half3(0.66, 0.63, 0.60), damp * 0.75);
                        e = lerp(e, lerp(e, dot(e, half3(0.3, 0.55, 0.15)).xxx, 0.22) * 1.14, dry * 0.7);
                        e *= 1 - 0.22 * patchBand;
                        albedo = lerp(albedo, e, earthK);
                        half3 leafC = lerp(SRGBToLinear(half3(0.27, 0.20, 0.14)), SRGBToLinear(half3(0.54, 0.40, 0.24)), saturate(gm.t * 0.5 + 0.5));
                        albedo = lerp(albedo, leafC, glit * 0.62);
                        half3 stoneG = SRGBToLinear(half3(0.56, 0.55, 0.53));
                        albedo = lerp(albedo, lerp(albedo, stoneG, 0.62), gstone);
                        albedo = EvoGMatTint(albedo, gm.t, lerp(0.95, 0.8, rockK));
                    }
                    else
                    {
                        // bare earth, painted (Savage Planet's warm dirt; STYLE.md: fine detail on soft forms): big soft
                        // patches of damp red-brown and paler dry ground a few metres across, mottling between, then fine
                        // grain with dark flecks and the pebbles (a dark contact ring, a lit top). The big patches carry on
                        // into the distance; the fine detail fades as a pixel grows past it.
                        float big = EvoNoise(wp * 0.16 + 3) * 0.6 + EvoNoise(wp * 0.45 + 7) * 0.4;
                        float mid = EvoNoise(wp * 1.9 + 13) * 0.7 + EvoNoise(wp * 4.3 + 23) * 0.3;
                        float damp = 1 - smoothstep(0.34, 0.55, big), dry = smoothstep(0.58, 0.8, big);
                        half3 e = albedo * 0.88;                                                 // a step down in value
                        e = lerp(e, e * half3(0.72, 0.58, 0.5), damp * 0.85);                  // damp: darker, redder
                        e = lerp(e, lerp(e, dot(e, half3(0.3, 0.55, 0.15)).xxx, 0.25) * 1.14, dry * 0.7);   // dry: paler, greyer
                        e *= 0.84 + 0.32 * mid;
                        float coarseK = saturate(1.6 - distance(_WorldSpaceCameraPos, wp) / 60);
                        float2 pb = EvoPebble(wp);
                        float fleck = smoothstep(0.72, 0.86, EvoNoise(wp * 36.0 + 29));
                        float grit = EvoNoise(wp * 60.0 + 37);
                        e *= lerp(1, (1 - 0.32 * fleck) * (0.92 + 0.16 * grit), fine);
                        e = lerp(e, lerp(e, dot(e, half3(0.3, 0.55, 0.15)).xxx * 1.05, 0.3) * 1.1, pb.x * coarseK * 0.6);   // pebble tops
                        e *= 1 - 0.18 * pb.y * coarseK;                                          // their contact shadow
                        e *= 1 - 0.12 * patchBand;                                               // damp edge of the grass
                        indirectAO *= 1 - 0.2 * pb.y * coarseK;
                        albedo = lerp(albedo, e, earthK);
                    }
                    if (!matOn) albedo *= lerp(1, 0.94 + 0.12 * EvoNoise(wp * 6.0 + 9), gfade * rockK);   // a fine grain close up
                    volcEmit = EvoVolcanoGround(albedo, wp, groundRock);     // a volcano's dark cone, its crater's glow (EvoBurn.hlsl)
                    EvoContactApply(albedo, wp);                            // soft shade round what stands in the camps
                    EvoTerritoryApply(albedo, wp);                          // the tribes' land (EvoTerritory.hlsl)
                }
                #endif
                #if defined(_EVO_SNOW)
                if (_EvoPlanetR > 0)
                {
                    // snow settles where it is cold enough (follows the seasons and the weather) on upward faces
                    float3 upv = normalize(i.positionWS);
                    float T = EvoTemperature(i.positionWS);
                    float snow = smoothstep(0.17, 0.07, T) * saturate((dot(n, upv) - 0.35) * 2.5);
                    int svi; float svd;
                    if (_EvoVentN > 0) snow *= 1 - smoothstep(0.15, 0.6, EvoVolcanoK(i.positionWS, svi, svd));   // a volcano's cone is too warm to hold it
                    albedo = lerp(albedo, half3(1, 1, 1), snow);   // snow: palette 9
                }
                #endif
                // fire (EvoBurn.hlsl): what stands in a burning cell catches, then is left charred; lava glows (not animals)
                half3 burnEmit = 0;
                #if !defined(_EVO_SKIN)
                if (_NoBurn < 0.5) burnEmit = EvoBurnApply(albedo, i.positionWS, normalize(i.normalWS));   // (the smooth normal: lava runs downhill on it)
                #endif
                burnEmit += volcEmit;
                shadow *= EvoCloudShadow(i.positionWS);       // cloud shadows drift over the land (and on over the water)
                // the shared style (EvoStyle.hlsl): soft wrapped sun, cool sky fill, warm terminator, rim, saturation
                EvoSurface s = EvoDefaultSurface(albedo, n);
                s.wrap = _Wrap; s.rim = _Rim; s.spec = _Smoothness * lerp(1, specK, 0.5) * 0.6;   // per-hair / per-scale highlights stay subtle (no sparkle)
                s.gloss = _Smoothness; s.sheen = sheen;
                s.sss = 0.12 + 0.5 * _Wrap;                                            // soft skin and leaves glow more at the edge
                // rock is stone, not plastic: a little crisper than soil, matte, a faint sheen
                s.wrap *= 1 - 0.3 * groundRock; s.spec += 0.06 * groundRock; s.gloss = lerp(s.gloss, 0.4, groundRock); s.sss *= 1 - 0.6 * groundRock;
                // wet ground: a sheen of water on it (sharper and brighter on bare earth and rock than in the grass)
                s.spec += groundWet * 0.45; s.gloss = lerp(s.gloss, 0.86, groundWet);
                #if defined(_EVO_SKIN)
                half cgWet = 0;
                if (cgOn > 0.5)
                {
                    // per surface: soft skin glows warm at the terminator (wet skin is glossier); eyes are wet glass;
                    // teeth, horn and shell are hard and shiny; fins and ears let the light through (below)
                    cgWet = saturate(i.skinStyle.z);
                    s.sss = lerp(s.sss, _SkinSss, cgSkin + cgMem);
                    s.spec = lerp(s.spec, 0.22 + 0.4 * cgWet, cgSkin) * cgCav;
                    s.gloss = lerp(s.gloss, 0.35 + 0.45 * cgWet, cgSkin);
                    s.spec = lerp(s.spec, 0.65, cgHard); s.gloss = lerp(s.gloss, 0.72, cgHard); s.sss *= 1 - cgHard; s.wrap *= 1 - 0.4 * cgHard;
                    s.spec = lerp(s.spec, 1.6 * _EyeGloss, cgEye); s.gloss = lerp(s.gloss, 1, cgEye); s.sss *= 1 - cgEye; s.wrap *= 1 - 0.5 * cgEye;
                }
                #endif
                half glowK = 1;
                #if defined(_EVO_NIGHTGLOW)
                // bioluminescence (plants, lichen, algae): wakes as the light goes
                glowK = _EvoPlanetR > 0 ? saturate(0.25 - dot(EvoUp(i.positionWS), _EvoSunDir.xyz) * 3) : 0.3;
                #endif
                half3 color = EvoShade(s, i.positionWS, viewDir, light.direction, light.color, shadow, directAO, indirectAO)
                            + albedo * EvoGlowLight(i.positionWS, n)
                            + albedo * glowA * _GlowBoost * glowK
                              * (0.75 + 0.25 * sin(_Time.y * 2.2 + dot(i.positionWS, float3(0.7, 0.3, 0.5)) * 1.3))    // glowing parts pulse softly
                            + burnEmit;
                // the tide pool: the sunlight the surface ripples focus, wandering in bright threads over everything under it
                if (_EvoPondCaus.x > 0)
                {
                    float under = _EvoPondCaus.y - i.positionWS.y;
                    if (under > 0)
                    {
                        float tc = _EvoPondCaus.z;
                        float3 cp = i.positionWS * 0.9 + float3(0, under * 0.15, 0);
                        float ca = 1 - abs(EvoNoise3(cp + float3(tc * 0.35, tc * 0.22, 0)) * 2 - 1);
                        float cb = 1 - abs(EvoNoise3(cp * 1.37 - float3(0, tc * 0.28, tc * 0.33) + 5.0) * 2 - 1);
                        ca *= ca; ca *= ca; cb *= cb; cb *= cb;
                        float caus = ca * ca * 0.8 + cb * cb * 0.7 + ca * cb * 0.6;         // threads, brighter where they cross
                        float fw = length(fwidth(i.positionWS));
                        caus *= saturate(1.5 - fw * 3) * exp(-under * 0.06) * saturate(dot(n, light.direction) * 1.2 + 0.25);
                        color += albedo * light.color * shadow * caus * _EvoPondCaus.x;
                    }
                }
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_SKIN) && !defined(_EVO_TEXTURED) && !defined(_EVO_GROUND)
                {
                    // leaves: the sun through them when you look toward it (warm, yellow-green, most at the thin tips and
                    // round the crown's edge), and the side away from the sun a cool deep blue-green, not a grey dark
                    half leafK = i.leaf.z, foliage = leafK > 0.5 ? 1 : saturate(i.leaf.x * 2);   // a card, or a crown's core (x 0.3)
                    half ndl = dot(n, light.direction);
                    half edge = 1 - saturate(dot(n, viewDir));
                    half back = pow(saturate(dot(viewDir, -light.direction)), 3);
                    half trans = back * (0.35 + 0.65 * cardR) * (0.45 + 0.55 * edge) * max(shadow, 0.6);
                    half3 glowC = albedo * 2.2 + half3(0.10, 0.12, 0.0);                 // lit through: brighter, yellower
                    color += glowC * half3(1.1, 1.15, 0.5) * light.color * trans * _LeafTrans * leafK;
                    half away = (1 - saturate(ndl * 2 + 0.4) * shadow);
                    color *= lerp(half3(1, 1, 1), half3(0.78, 0.95, 1.12), away * foliage * _LeafCool);
                }
                #endif
                #if defined(_EVO_SKIN)
                if (cgOn > 0.5)
                {
                    half ndl = dot(n, light.direction);
                    half back = pow(saturate(dot(viewDir, -light.direction)), 4);
                    half edge = 1 - saturate(dot(n, viewDir));
                    // the light through thin parts (fins, frills, ears and the skin's silhouette) when it's behind them
                    half trans = back * max(shadow, 0.5) * (cgMem + cgSkin * 0.35 * edge * edge) * _Transmit;
                    color += albedo * (albedo * 1.4 + 0.25) * light.color * trans * 2;
                    // the subsurface glow at the terminator takes the skin's own colour (orange-red in an orange skin)
                    half term = saturate(1 - abs(ndl) * 2.0) * shadow * (cgSkin + cgMem) * cgCav;
                    color += albedo * normalize(albedo + 1e-3) * light.color * term * 0.35 * _SkinSss;
                    // eyes: a sky window reflected high in them (always a sparkle), and the sky on their rim
                    float3 up = EvoUp(i.positionWS);
                    half3 refl = reflect(-viewDir, n);
                    half catchL = pow(saturate(dot(refl, normalize(up * 0.8 + viewDir * 0.5))), 180);
                    color += cgEye * (catchL * 1.8 + edge * edge * 0.25 * _EvoSkyAmbient.rgb);
                }
                // the den studio: the limb under your hand glows warm at its edges; one pulled past what it can pay for is
                // flushed red and taut (a tight shine); your hand is a soft pool of light on the skin, a socket a lit ring
                if (i.hi.x + i.hi.y > 0.001 || _EvoTouchK.x + _EvoTouchK.z + _EvoTouchK.w > 0.001)
                {
                    half edgeS = 1 - saturate(dot(n, viewDir));
                    half glow = i.hi.x, strain = saturate(i.hi.y);
                    color += half3(1.0, 0.66, 0.32) * (pow(edgeS, 2.2) * 0.85 + 0.07) * glow;
                    color = lerp(color, color * 0.5 + half3(0.62, 0.05, 0.05) * (0.7 + 0.6 * edgeS), strain * 0.75);
                    half3 hv = normalize(light.direction + viewDir);
                    color += pow(saturate(dot(n, hv)), 80) * strain * 0.7 * light.color;
                    color += half3(0.55, 0.72, 1.0) * pow(edgeS, 3) * _EvoTouchK.w * 0.4;
                    float dT = length(i.positionWS - _EvoTouch.xyz), rT = max(_EvoTouch.w, 1e-4);
                    half pool = exp(-dT * dT / (rT * rT * 0.3)) * _EvoTouchK.x;
                    color += (albedo * 0.6 + half3(0.35, 0.28, 0.18)) * pool;
                    half ringW = (dT - rT) / (rT * 0.14);
                    color = lerp(color, half3(1.0, 0.93, 0.8), exp(-ringW * ringW) * _EvoTouchK.z * 0.85);
                }
                if (_EvoCgDebug > 0.5)
                    color = _EvoCgDebug < 1.5 ? cgCav.xxx : _EvoCgDebug < 2.5 ? (cgOn > 0.5 ? half3(cgSkin, cgMem, cgEye) + cgHard : half3(1, 0, 1)) : i.spot.rgb;
                #endif
                if (_EvoRiverDebug > 0.5 && dbgOn > 0.5) color = lerp(color, dbgSand, 0.8);
                #if defined(_EVO_SKIN)
                if (_EvoVeil > 1.5)
                {   // a betta's veil: thin and clear face-on, denser where it folds away from you; the light caught in it
                    // glows in its own colour, so it reads as tinted glass, not a grey film
                    half edgeV = 1 - saturate(abs(dot(n, viewDir)));
                    half mw = EvoMemW(i.surfS.z);
                    cardA = lerp(_VeilAlpha.x, _VeilAlpha.y, edgeV * edgeV);
                    if (i.surfS.w > 0.5)
                    {   // a fin sheet (PondFins): w = 1 + how far out, spot.w the ray coordinate (a ray at each whole
                        // number). Dense where it leaves the body, clearing toward the edge but never gone; thin rays
                        // that fork past halfway; a crisp pale margin; and the light caught in it, glowing in its colour
                        float q = i.surfS.w - 1, lvl = floor(q * 0.5 + 1e-3);
                        half u = saturate(q - 2 * lvl), solid = lvl * 0.1;              // how far out, how far it stays opaque
                        float rc = i.spot.w;
                        float rid = floor(rc + 0.5);
                        rc += u * 0.12 * sin(rid * 7.13 + 1.7) + u * u * 0.08 * sin(rid * 3.7 + u * 4.0);   // each ray bends its own way
                        float fwR = max(fwidth(rc), 1e-3);
                        float dR = abs(frac(rc + 0.5) - 0.5);                              // to the nearest ray
                        float fork = 0.16 * smoothstep(0.35, 0.9, u);                     // past a third each ray splits in two
                        float wR = lerp(0.075, 0.03, u);                                  // tapering out
                        half ray = 1 - smoothstep(wR, wR + fwR * 1.2, abs(dR - fork));
                        ray *= smoothstep(0.02, 0.12, u) * (1 - 0.7 * smoothstep(0.78, 0.93, u));   // stopping short of the margin
                        float fwU = max(fwidth(u), 1e-3);
                        half rim = smoothstep(0.985 - fwU * 2.0, 0.985, u) * smoothstep(0.995 + fwU, 0.995, u) * 0 + smoothstep(0.988 - fwU * 1.5, 0.988, u);
                        cardA = lerp(0.8, 0.5, smoothstep(0.0, 0.85, u)) * lerp(1, 1.3, edgeV * edgeV);
                        cardA = saturate(cardA + 0.2 * ray);
                        cardA = lerp(cardA, 0.6, rim);
                        // over the body the fin is solid (the body mustn't show through it); the veil starts beyond
                        half nearRay = saturate(1 - dR * 2.5);                            // 1 on a ray, 0 midway between
                        float solidR = solid * (1 + 0.38 * nearRay * nearRay);           // the solid core streaks out along the rays
                        cardA = lerp(1, cardA, smoothstep(solidR * 0.8, solidR + 0.1, u));
                        color = lerp(color, color * 1.25 + albedo * 0.06, ray);
                        color = lerp(color, color * 1.15 + albedo * 0.12, rim);              // a margin a shade lighter than the fin
                        // light through the membrane from behind, in its own colour
                        half backT = saturate(dot(viewDir, -light.direction) * 0.5 + 0.5);
                        color += albedo * albedo * light.color * shadow * backT * 0.5;
                        color += albedo * 0.1;                                              // a little of its own glow
                        half sheen = exp(-pow((u - 0.72) / 0.07, 2));                      // a faint lighter band before the margin
                        color += albedo * 0.18 * sheen;
                    }
                    else cardA = lerp(1, cardA, smoothstep(0.9, 0.97, mw)) * smoothstep(0.3, 0.6, mw);   // solid at the root
                    half3 tint = albedo / max(max(albedo.r, max(albedo.g, albedo.b)), 1e-3);       // the hue at full value
                    color = lerp(color, color * tint * 1.25, 0.45);                                  // stained glass, not grey film
                    color += tint * albedo * (0.3 + 0.5 * saturate(dot(viewDir, -light.direction))) * light.color * shadow;
                }
                #endif
                return half4(MixFog(color, i.fogFactor), cardA);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON     // EvoBRG draws (BatchRendererGroup)
            #pragma target 4.5 DOTS_INSTANCING_ON
            #pragma multi_compile_local _ _EVO_TEXTURED
            #pragma multi_compile_local _ _EVO_FLEX
            #pragma multi_compile_local _ _EVO_FOLIAGE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 uv : TEXCOORD0;
                float4 emerge : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct ShadowV { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float4 card : TEXCOORD1; };

            ShadowV vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 posOS = v.positionOS.xyz, nrmOS = v.normalOS;
                float evoK; bool evoKeep = EvoCoverFade(evoK); posOS *= evoK;     // ground cover's distance fade (EvoCoverFade.hlsl)
                EvoFlex(posOS, nrmOS, half3(0, 0, 0));
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_TEXTURED)
                posOS = EvoEmerge(posOS, v.emerge);
                #endif
                float3 wp = TransformObjectToWorld(posOS);
                ShadowV o;
                o.card = 0;
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_TEXTURED)
                if (v.uv.z > 0)
                {   // the card faces the sun
                    float3 r = normalize(cross(_LightDirection, abs(_LightDirection.y) < 0.95 ? float3(0, 1, 0) : float3(1, 0, 0)));
                    wp += EvoCardOffsetN(v.uv, r, cross(r, _LightDirection), normalize(TransformObjectToWorldNormal(nrmOS)), normalize(TransformObjectToWorldDir(float3(0, 1, 0))));
                    o.card = float4(v.uv.xy, 1, v.uv.w);
                }
                else if (_EvoPondSway > 0) wp += EvoPondSway(v.uv.x, v.uv.y, v.uv.w);   // (as the forward pass: else the
                #endif                                                                  //  shadows, depth and AO lag the stems)
                float3 positionWS = EvoCurve(wp);
                float3 normalWS = TransformObjectToWorldNormal(nrmOS);
                o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection)));
                if (!evoKeep) o.positionCS = 0;
                o.uv = TRANSFORM_TEX(v.uv.xy, _BaseMap);
                return o;
            }

            half4 frag(ShadowV i) : SV_Target
            {
                #if defined(_EVO_TEXTURED)
                half a; EvoTextured(i.uv, a); clip(a - _Cutoff);
                #endif
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_TEXTURED)
                if (i.card.z > 0.5) clip(EvoCardMask(i.card.xy, i.card.w));
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON     // EvoBRG draws (BatchRendererGroup)
            #pragma target 4.5 DOTS_INSTANCING_ON
            #pragma multi_compile_local _ _EVO_TEXTURED
            #pragma multi_compile_local _ _EVO_FLEX

            #pragma multi_compile_local _ _EVO_FOLIAGE

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 uv : TEXCOORD0; float4 emerge : TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct DepthV { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float4 card : TEXCOORD1; float3 wp : TEXCOORD2; float pat : TEXCOORD3; };

            DepthV vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                DepthV o;
                float3 posOS = v.positionOS.xyz, nrmOS = v.normalOS;
                float evoK; bool evoKeep = EvoCoverFade(evoK); posOS *= evoK;     // ground cover's distance fade (EvoCoverFade.hlsl)
                EvoFlex(posOS, nrmOS, half3(0, 0, 0));
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_TEXTURED)
                posOS = EvoEmerge(posOS, v.emerge);
                #endif
                float3 wp = TransformObjectToWorld(posOS);
                o.card = 0;
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_TEXTURED)
                if (v.uv.z > 0) { wp += EvoCardOffsetN(v.uv, UNITY_MATRIX_V[0].xyz, UNITY_MATRIX_V[1].xyz, normalize(TransformObjectToWorldNormal(nrmOS)), normalize(TransformObjectToWorldDir(float3(0, 1, 0)))); o.card = float4(v.uv.xy, 1, v.uv.w); }
                else if (_EvoPondSway > 0) wp += EvoPondSway(v.uv.x, v.uv.y, v.uv.w);
                #endif
                o.positionCS = TransformWorldToHClip(EvoCurve(wp));
                if (!evoKeep) o.positionCS = 0;
                o.wp = wp;
                o.uv = TRANSFORM_TEX(v.uv.xy, _BaseMap);
                o.pat = v.emerge.z;            // (on a creature mesh TEXCOORD2 is the CG skin data: z its pattern)
                return o;
            }

            half frag(DepthV i) : SV_Target
            {
                #if defined(_EVO_TEXTURED)
                half a; EvoTextured(i.uv, a); clip(a - _Cutoff);
                #endif
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_TEXTURED)
                if (i.card.z > 0.5) clip(EvoCardMask(i.card.xy, i.card.w));
                else EvoPondFade(i.wp, i.positionCS.xy);
                #endif
                EvoVeilClip(i.pat);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            // needed so SSAO sees these surfaces
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON     // EvoBRG draws (BatchRendererGroup)
            #pragma target 4.5 DOTS_INSTANCING_ON
            #pragma multi_compile_local _ _EVO_TEXTURED
            #pragma multi_compile_local _ _EVO_FLEX

            #pragma multi_compile_local _ _EVO_FOLIAGE

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 uv : TEXCOORD0; float4 emerge : TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float2 uv : TEXCOORD1; float4 card : TEXCOORD2; float3 wp : TEXCOORD3; float pat : TEXCOORD4; };

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 posOS = v.positionOS.xyz, nrmOS = v.normalOS;
                float evoK; bool evoKeep = EvoCoverFade(evoK); posOS *= evoK;     // ground cover's distance fade (EvoCoverFade.hlsl)
                EvoFlex(posOS, nrmOS, half3(0, 0, 0));
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_TEXTURED)
                posOS = EvoEmerge(posOS, v.emerge);
                #endif
                float3 wp = TransformObjectToWorld(posOS);
                o.card = 0;
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_TEXTURED)
                if (v.uv.z > 0) { wp += EvoCardOffsetN(v.uv, UNITY_MATRIX_V[0].xyz, UNITY_MATRIX_V[1].xyz, normalize(TransformObjectToWorldNormal(nrmOS)), normalize(TransformObjectToWorldDir(float3(0, 1, 0)))); o.card = float4(v.uv.xy, 1, v.uv.w); }
                else if (_EvoPondSway > 0) wp += EvoPondSway(v.uv.x, v.uv.y, v.uv.w);
                #endif
                o.positionCS = TransformWorldToHClip(EvoCurve(wp));
                if (!evoKeep) o.positionCS = 0;
                o.wp = wp;
                o.normalWS = TransformObjectToWorldNormal(nrmOS);
                o.uv = TRANSFORM_TEX(v.uv.xy, _BaseMap);
                o.pat = v.emerge.z;            // (on a creature mesh TEXCOORD2 is the CG skin data: z its pattern)
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                #if defined(_EVO_TEXTURED)
                half a; EvoTextured(i.uv, a); clip(a - _Cutoff);
                #endif
                #if defined(_EVO_FOLIAGE) && !defined(_EVO_TEXTURED)
                if (i.card.z > 0.5) clip(EvoCardMask(i.card.xy, i.card.w));
                else EvoPondFade(i.wp, i.positionCS.xy);
                #endif
                EvoVeilClip(i.pat);
                return half4(NormalizeNormalPerPixel(i.normalWS), 0);
            }
            ENDHLSL
        }
    }
}
