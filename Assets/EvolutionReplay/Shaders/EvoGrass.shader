// Grass, in the soft stylized-CG look (Inspo/STYLE.md): wide curved ribbon blades in clumps (EvoGrassMesh), shaded as
// soft volumes (the mesh's normals lean out from the clump, not across each blade), dark at the root where the clump
// grows out of the ground, bright and yellower at the tips, glowing warm where the sun shines through them, rippling
// in gusts that roll across the field. Colour: the clump's kind (vertex colour: lush, meadow, dry...) with its hue
// pulled toward the woods round about (EvoCanopy rgb), whatever their colour.
// Vertex streams (EvoGrassMesh): colour rgb = the blade's colour (sRGB); uv0 = (side -1..1, height along the blade
// 0..1, the blade's random, its length in metres).
// Drawn instanced (EvoBRG, or Graphics.RenderMeshInstanced without it; EvoGroundCover); casts no shadow, receives them.
Shader "Evolution/Grass"
{
    Properties
    {
        _Wrap ("Wrap lighting", Range(0, 1)) = 0.8
        _Rim ("Rim light", Range(0, 1)) = 0.05
        _Translucency ("Light through the blades", Range(0, 2)) = 0.45
        _RootDark ("Root darkness", Range(0, 1)) = 0.66
        _TipLift ("Tip brightness", Range(0, 1)) = 0.35
        _Wind ("Wind strength", Range(0, 2)) = 1
        _TreeTint ("Colour pulled toward the woods", Range(0, 1)) = 0.9
        _Jitter ("Clump-to-clump variation", Range(0, 1)) = 0.3
        _Velvet ("Soft sheen at grazing angles", Range(0, 1)) = 0.25
        _FarSoft ("Blades melt into one tone with distance", Range(0, 1)) = 0.85
        _TerrainBlend ("Grass takes the earth's colour toward a patch's edge", Range(0, 1)) = 0.8
        _ShadowCool ("Shade turns a cool blue-green", Range(0, 1)) = 0.7
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "EvoInstProps.hlsl"
    #include "EvoCoverFade.hlsl"
    #include "EvoCurve.hlsl"
    #include "EvoClimate.hlsl"
    #include "EvoGrass.hlsl"
    #include "EvoBurn.hlsl"

    TEXTURE2D(_EvoCanopy); SAMPLER(sampler_EvoCanopy);
    float _EvoCanopyOn;

    CBUFFER_START(UnityPerMaterial)
        half _Wrap, _Rim, _Translucency, _RootDark, _TipLift, _Wind, _TreeTint, _Jitter, _Velvet, _FarSoft, _TerrainBlend, _ShadowCool;
    CBUFFER_END

    float3 GrassUp(float3 p) { return _EvoPlanetR > 0 ? normalize(p) : float3(0, 1, 0); }

    // what pushes the grass aside (EvoGroundCover.SetPushers: the animals nearest the camera): xyz where, w radius
    #define EVO_GRASS_PUSHERS 16
    float4 _EvoGrassPush[EVO_GRASS_PUSHERS];
    float4 _EvoGrassPushDir[EVO_GRASS_PUSHERS];   // xyz: which way it travels (or faces)
    float _EvoGrassPushCount;

    float GrassHash(float3 p)
    {
        p = frac(p * 0.1031);
        p += dot(p, p.zyx + 31.32);
        return frac((p.x + p.y) * p.z);
    }

    // the blade in the wind: tips move, roots stay. A gust front rolls across the field (the clumps it reaches lean
    // together, a visible ripple), each blade flutters on its own, and it bends about its root (dropping as it leans,
    // so it keeps its length instead of stretching).
    float3 GrassWind(float3 wp, float3 root, float h01, float bladeRand)
    {
        float3 up = GrassUp(root);
        float3 t1 = normalize(cross(up, abs(up.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0))), t2 = cross(up, t1);
        float hgt = max(0, dot(wp - root, up));
        float ang = 0.7 + 0.35 * sin(_Time.y * 0.05);
        float3 wdir = t1 * cos(ang) + t2 * sin(ang), side = cross(up, wdir);
        float along = dot(root, wdir);
        float wave = sin(along * 0.55 - _Time.y * 1.9) * 0.5 + 0.5;
        float wave2 = sin(dot(root, side) * 0.31 + along * 0.17 - _Time.y * 0.7) * 0.5 + 0.5;
        float gust = 0.25 + 0.75 * wave * wave * (0.55 + 0.45 * wave2);
        // (blade by blade flutter dies away with distance: far off, blades a pixel wide each moving their own way shimmer)
        float flutter = sin(_Time.y * 3.4 + bladeRand * 6.2832 + along * 1.3) * (1 - smoothstep(5, 18, distance(root, _WorldSpaceCameraPos)));
        float k = h01 * h01;
        float3 lean = (wdir * (0.06 + 0.26 * gust) + side * flutter * 0.05) * k * hgt * _Wind * 1.6;
        // pressed down: blades under an animal bend the way it travels (or faces), splayed a little to either side,
        // never back against it; flattest right under it
        int pc = (int)_EvoGrassPushCount;
        for (int q = 0; q < pc; q++)
        {
            float3 d = wp - _EvoGrassPush[q].xyz;
            d -= up * dot(d, up);
            float dd = length(d), f = saturate(1 - dd / _EvoGrassPush[q].w);
            float3 fw = _EvoGrassPushDir[q].xyz;
            fw -= up * dot(fw, up);
            float3 rad = d / max(dd, 1e-3);
            float3 dir = rad;
            if (dot(fw, fw) > 1e-4)
            {
                fw = normalize(fw);
                dir = normalize(fw + (rad - fw * dot(rad, fw)) * 0.5);
            }
            lean += dir * (f * f * (3 - 2 * f)) * hgt * h01 * 1.3;
        }
        float ll = length(lean);
        lean *= min(1, hgt * 1.05 / max(ll, 1e-4));
        float drop = min(dot(lean, lean) / (2 * max(hgt, 0.05)), hgt * 0.5);
        return wp + lean - up * drop;
    }

    // A sheet of tufts (EvoGrassMesh.Sheet): tuft.xyz = this vertex's tuft's centre (object space), tuft.w its random.
    // A sheet's Y scale is (1 + cut) x its X scale: cut = the patch noise level its grass starts above (EvoGroundCover,
    // without the trees' part, added here from the canopy map as the ground does). Each tuft looks up the patch mask at
    // its own centre (EvoGrass.hlsl, the ground's too) and shrinks to nothing outside a patch, short at the edge, full in
    // the middle: soft patch edges, tuft by tuft. A lone clump (uniform scale) is left as it is.
    // root: the tuft's root in world space (for wind, colour); patch: the mask there.
    // side: the blade's half width across it (object space, mesh tangent; 0 at the tip). Far off, a blade thinner than
    // about two pixels is widened to that (fewer, broader blades on screen instead of sub-pixel slivers that
    // break up into speckle); the tip stays a point.
    static bool evoCoverKeep;      // (GrassWorld: false = this instance is faded out; the passes then draw nothing)
    float3 GrassWorld(float3 posOS, float4 g, float4 tuft, float3 side, out float3 root, out float patch)
    {
        float evoK; evoCoverKeep = EvoCoverFade(evoK);   // ground cover's distance fade (EvoCoverFade.hlsl): the same as scaling its matrix
        posOS *= evoK; tuft.xyz *= evoK; side *= evoK;
        float sx = length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20));
        float sy = length(float3(UNITY_MATRIX_M._m01, UNITY_MATRIX_M._m11, UNITY_MATRIX_M._m21));
        float cut = sy / max(sx, 1e-5) - 1;
        root = TransformObjectToWorld(float3(tuft.x, 0, tuft.z));
        float pix = distance(root, _WorldSpaceCameraPos) * 2 / (_ScreenParams.y * abs(UNITY_MATRIX_P._m11));   // a pixel there, in metres
        float bladeW = 2 * length(side) * sx;
        posOS += side * g.x * (clamp(2 * pix / max(bladeW, 1e-5), 1, 3) - 1);
        posOS.y /= 1 + max(cut, 0);
        float3 wp = TransformObjectToWorld(posOS);
        patch = 1;
        if (cut > 0.01 && _EvoPlanetR > 0)
        {
            if (_EvoCanopyOn > 0) cut += 0.12 * SAMPLE_TEXTURE2D_LOD(_EvoCanopy, sampler_EvoCanopy, EvoGrassCanopyUV(root), 0).a;
            patch = smoothstep(cut - 0.08, cut + 0.14, EvoGrassPatchRaw(normalize(root) * _EvoPlanetR));
            float k = smoothstep(0.0, 0.3, patch) * lerp(0.6, 1.15, patch) * (0.92 + 0.16 * tuft.w);
            wp = root + (wp - root) * k;
        }
        wp = root + (wp - root) * EvoBurnGrassK(root);      // burnt off by a fire, growing back (EvoBurn.hlsl)
        wp = root + (wp - root) * (1 - EvoPathK(root));     // worn away on the village's paths
        return GrassWind(wp, root, g.y, g.z);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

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
            #pragma multi_compile_local _ _EVO_SNOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "EvoGlowLights.hlsl"
            #include "EvoStyle.hlsl"
            float _EvoGrassDebug;      // > 0.5: the grass shows the woods' colour it leans toward (EvoCanopy rgb), unlit

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float4 grass : TEXCOORD0;
                float4 tuft : TEXCOORD1;
                float4 side : TANGENT;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half3 color : TEXCOORD2;          // the clump's colour (linear), its gradient already in
                float4 grass : TEXCOORD3;         // x side, y height 0..1, z blade random, w fog
            };

            // the clump's colour (sRGB, per clump: all in the vertex shader): its own, its colour pulled toward the woods'
            // (EvoGrass.hlsl: any colour; pink woods, pink grass), varied clump to clump
            // patch: the patch mask at the tuft (GrassWorld). Terrain colour blending (Inspo/STYLE.md section 7): toward a
            // patch's edge the tufts take the bare earth's colour (the ground's dirtC), so green grass turns to tan grass
            // and then to dirt, one surface, instead of green blades stuck on brown soil.
            half3 ClumpColour(half3 srgb, float3 root, float rnd, float patch)
            {
                if (_EvoPlanetR > 0 && _EvoCanopyOn > 0)
                    srgb = EvoGrassWoodHue(srgb, SAMPLE_TEXTURE2D_LOD(_EvoCanopy, sampler_EvoCanopy, EvoGrassCanopyUV(root), 0).rgb, _TreeTint);
                half3 dirtC = half3(0.68, 0.54, 0.38) * (0.95 + 0.1 * rnd);
                srgb = lerp(srgb, lerp(dirtC, srgb, 0.25), (1 - smoothstep(0.1, 0.8, patch)) * _TerrainBlend);
                half3 hsv = EvoGrassRgbToHsv(srgb);
                // drifts across the field: yellower, paler stretches and deeper green ones, some metres across
                float drift = EvoGrassNoise(root * 0.11 + 13.3) * 0.65 + EvoGrassNoise(root * 0.33 + 4.1) * 0.35;
                hsv.x += (0.5 - drift) * 0.05;
                hsv.z *= 0.74 + 0.46 * drift;
                hsv.y *= 1.05 - 0.25 * drift;
                hsv.x += (rnd - 0.5) * 0.05 * _Jitter;
                hsv.y *= 1 + (frac(rnd * 7.31) - 0.5) * 0.3 * _Jitter;
                hsv.z *= 1 + (frac(rnd * 3.17) - 0.5) * 0.35 * _Jitter;
                hsv.x = frac(hsv.x);                                    // (a red-pink wood's grass wraps past hue 0)
                return EvoGrassHsvToRgb(saturate(hsv));
            }

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 root; float patch;
                float3 wp = GrassWorld(v.positionOS.xyz, v.grass, v.tuft, v.side.xyz, root, patch);
                o.positionWS = EvoCurve(wp);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                if (!evoCoverKeep) o.positionCS = 0;
                float rnd = GrassHash(root * 3.1 + 7);
                half3 c = ClumpColour(v.color.rgb, root, rnd, patch);
                if (_EvoGrassDebug > 0.5) c = SAMPLE_TEXTURE2D_LOD(_EvoCanopy, sampler_EvoCanopy, EvoGrassCanopyUV(root), 0).rgb;
                #if !defined(UNITY_COLORSPACE_GAMMA)
                c = SRGBToLinear(c);
                #endif
                o.color = c;
                o.grass = float4(v.grass.x, v.grass.y, v.grass.z, ComputeFogFactor(o.positionCS.z));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float h = i.grass.y;
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.positionWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                light.color *= saturate((dot(EvoUp(i.positionWS), light.direction) + 0.08) * 7.0);   // set: nothing lit from below at night (EvoVertexLit)
                half shadow = light.shadowAttenuation * light.distanceAttenuation * EvoCloudShadow(i.positionWS);
                half directAO = 1, indirectAO = 1;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                directAO = ao.directAmbientOcclusion; indirectAO = ao.indirectAmbientOcclusion;
                #endif

                // the gradient up the blade: a dark, warm root (where the clump grows out of the soil: its contact
                // shadow), the clump's colour through the middle, a brighter, yellower tip
                half3 base = i.color;
                // past a few metres the per-blade detail (root-to-tip ramp, stripe, glow on the tips) fades into one soft
                // tone: blades only a few pixels across, each with its own dark root and bright tip, read as speckle
                float dist = distance(_WorldSpaceCameraPos, i.positionWS);
                // (eased out: most of the way by 8 m, where the speckle starts; all of it by 12.5 m)
                half farT = 1 - saturate((dist - 2.5) / 10);
                half farK = (1 - farT * farT) * _FarSoft;
                half hF = lerp(h, 0.65, farK);
                // (the lawn look: the ramp does the depth; the light is even, the ground's)
                half3 rootC = base * (1 - _RootDark) * half3(0.9, 0.92, 0.55);
                half3 tipC = lerp(base * (1 + _TipLift), half3(0.62, 0.7, 0.2), 0.3) * half3(1.08, 1.05, 0.8);
                half3 albedo = lerp(rootC, base, smoothstep(0.0, 0.6, h));
                albedo = lerp(albedo, tipC, smoothstep(0.5, 1.0, h));
                // a faint lighter stripe down the middle of each blade
                albedo *= 1 + 0.08 * (1 - abs(i.grass.x)) * h * (1 - farK);
                albedo = lerp(albedo, base * 0.9, farK);
                #if defined(_EVO_SNOW)
                if (_EvoPlanetR > 0)
                {
                    float T = EvoTemperature(i.positionWS);
                    albedo = lerp(albedo, half3(1, 1, 1), smoothstep(0.17, 0.07, T) * smoothstep(0.3, 0.9, h));
                }
                #endif

                half3 burnEmit = EvoBurnApply(albedo, i.positionWS);    // flames up the blades, then char
                EvoSurface s = EvoDefaultSurface(albedo, n);
                s.wrap = _Wrap; s.rim = _Rim; s.spec = 0.06; s.gloss = 0.2; s.sheen = 0; s.sss = 0.45;
                half3 color = EvoShade(s, i.positionWS, viewDir, light.direction, light.color, shadow, directAO, indirectAO);
                // in shadow the lawn goes a deep, cool blue-green (Inspo/STYLE.md section 7: sunlit lime pools beside
                // saturated teal shade), not a greyed-down copy of the sunlit colour
                half sunK = saturate(dot(n, light.direction)) * saturate(dot(GrassUp(i.positionWS), light.direction) * 4 + 0.5);
                half3 cool = lerp(half3(1, 1, 1), half3(0.72, 0.95, 1.12), _ShadowCool);
                color *= lerp(cool, half3(1, 1, 1), shadow * (1 - 0.5 * (1 - sunK)) + (1 - sunK) * 0.5);

                // the sun through the blades: looking toward it, the thin tips glow warm (most where they're thinnest)
                // (half the shadow: a blade's own clump doesn't cast, so a fully shadowed tip is rare and it still glows a little)
                half back = saturate(dot(-viewDir, light.direction));
                half through = (pow(back, 2) * 1.4 + pow(back, 8) * 1.2 + 0.25) * smoothstep(0.1, 1.0, hF) * hF;
                half3 glowC = lerp(tipC, half3(0.85, 0.9, 0.25) * max(0.25, dot(tipC, half3(0.3, 0.6, 0.1))) * 2.4, 0.55);   // yellow-green, warm
                color += glowC * light.color * through * lerp(0.35, 1, shadow) * _Translucency * directAO * 0.62;

                // velvet: seen at a grazing angle the field catches a soft pale sheen (sky and a little sun), like a pile
                // of fur, strongest on the tips: the plush, soft read
                half fz = pow(1 - saturate(abs(dot(n, viewDir))), 2) * smoothstep(0.2, 1.0, hF);
                color += tipC * (_EvoSkyAmbient.rgb * 1.2 + light.color * 0.35 * shadow) * fz * _Velvet;

                color += albedo * EvoGlowLight(i.positionWS, n) + burnEmit;
                if (_EvoGrassDebug > 0.5) color = i.color;
                return half4(MixFog(color, i.grass.w), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON     // EvoBRG draws (BatchRendererGroup)
            #pragma target 4.5 DOTS_INSTANCING_ON

            struct Attributes { float4 positionOS : POSITION; float4 grass : TEXCOORD0; float4 tuft : TEXCOORD1; float4 side : TANGENT; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct DepthV { float4 positionCS : SV_POSITION; };

            DepthV vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                DepthV o; float3 root; float patch;
                o.positionCS = TransformWorldToHClip(EvoCurve(GrassWorld(v.positionOS.xyz, v.grass, v.tuft, v.side.xyz, root, patch)));
                if (!evoCoverKeep) o.positionCS = 0;
                return o;
            }
            half frag(DepthV i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            // so SSAO sees the clumps: the ground darkens softly round their feet
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON     // EvoBRG draws (BatchRendererGroup)
            #pragma target 4.5 DOTS_INSTANCING_ON

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 grass : TEXCOORD0; float4 tuft : TEXCOORD1; float4 side : TANGENT; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o; float3 root; float patch;
                o.positionCS = TransformWorldToHClip(EvoCurve(GrassWorld(v.positionOS.xyz, v.grass, v.tuft, v.side.xyz, root, patch)));
                if (!evoCoverKeep) o.positionCS = 0;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return half4(NormalizeNormalPerPixel(i.normalWS), 0); }
            ENDHLSL
        }
    }
}
