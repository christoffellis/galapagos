// Planet matter as ray-traced sphere impostors, drawn procedurally from the simulation buffers (6 vertices each).
// Each sphere is intersected exactly per pixel and writes its true depth, so bodies interpenetrate and sort correctly.
// The shading normal leans towards the surface normal the simulation measures from each particle's neighbours,
// so an intact planet reads as one smooth body while fresh fracture faces and loose rubble stay grainy.
// Lighting: one sun, eclipse / terrain shadows ray-marched through the occupancy volume (ForgeSim VolSplat),
// volume ambient occlusion, gloss on water, ice and melt, blackbody emission with crust cracks near the melting point.
Shader "PlanetForge/Particle"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "ForgeCommon.hlsl"

        StructuredBuffer<Particle> _ForgeParticles;
        StructuredBuffer<Deriv> _ForgeDerivs;
        Texture3D<float> _ForgeVol;
        SamplerState sampler_linear_clamp;
        float3 _ForgeVolOrigin; float _ForgeVolSize; float _ForgeVolRes;
        float3 _ForgeSunDir; float3 _ForgeSunColor; float3 _ForgeAmbient; float3 _ForgeRim;
        float _ForgeRadiusScale, _ForgeViewMode, _ForgeEmission, _ForgeSmoothN, _ForgeShadowK;

        struct V2F
        {
            float4 pos : SV_POSITION;
            float3 wp : TEXCOORD0;
            nointerpolation float4 sphere : TEXCOORD1;
            nointerpolation uint id : TEXCOORD2;
        };

        static const float2 kCorners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };

        float VisualRadius(Particle p, uint id) { return p.radius * _ForgeRadiusScale * (0.96 + 0.08 * Hash11(id * 0.1373 + 0.5)); }

        V2F vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
        {
            V2F o = (V2F)0;
            Particle p = _ForgeParticles[iid];
            o.id = iid;
            if (!Alive(p) || p.temp >= VaporT(p.comp)) { o.pos = float4(0, 0, -2, 1); return o; }   // vapour is drawn by the glow pass
            float rv = VisualRadius(p, iid);
            float3 toCam = _WorldSpaceCameraPos - p.pos;
            float dist = length(toCam);
            toCam /= max(dist, 1e-4);
            float3 up = UNITY_MATRIX_V[1].xyz;
            float3 right = normalize(cross(up, toCam));
            up = cross(toCam, right);
            float2 c = kCorners[vid];
            // a quad of half-size rv pulled rv towards the camera covers the sphere's silhouette in perspective
            float pull = min(rv, dist * 0.5);
            o.wp = p.pos + toCam * pull + (right * c.x + up * c.y) * rv;
            o.pos = TransformWorldToHClip(o.wp);
            o.sphere = float4(p.pos, rv);
            return o;
        }

        bool Trace(V2F i, out float3 hit, out float3 n, out float depth)
        {
            float3 ro = _WorldSpaceCameraPos;
            float3 rd = normalize(i.wp - ro);
            float3 oc = ro - i.sphere.xyz;
            float b = dot(oc, rd);
            float c = dot(oc, oc) - i.sphere.w * i.sphere.w;
            float h = b * b - c;
            hit = 0; n = 0; depth = 0;
            if (h < 0) return false;
            float t = -b - sqrt(h);
            if (t < 0) return false;
            hit = ro + rd * t;
            n = (hit - i.sphere.xyz) / i.sphere.w;
            float4 clip = TransformWorldToHClip(hit);
            depth = clip.z / clip.w;
            return true;
        }

        float VolAt(float3 w)
        {
            float3 uv = (w - _ForgeVolOrigin) / _ForgeVolSize;
            if (any(uv < 0) || any(uv > 1)) return 0;
            return _ForgeVol.SampleLevel(sampler_linear_clamp, uv, 0);
        }

        float SunShadow(float3 w, float3 L)
        {
            float vox = _ForgeVolSize / _ForgeVolRes;
            float t = vox * 1.8, stepL = vox * 0.9, od = 0;
            [loop] for (int s = 0; s < 44; s++)
            {
                float3 q = w + L * t;
                float3 uv = (q - _ForgeVolOrigin) / _ForgeVolSize;
                if (any(uv < 0) || any(uv > 1)) break;
                od += max(_ForgeVol.SampleLevel(sampler_linear_clamp, uv, 0) - 0.06, 0) * stepL;
                t += stepL; stepL *= 1.07;
                if (od > vox * 4.0) break;
            }
            return exp(-od / vox * 2.5 * _ForgeShadowK);
        }
        ENDHLSL

        Pass
        {
            Name "ForgeForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On ZTest LEqual Cull Off Blend Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float4 frag(V2F i, out float outDepth : SV_Depth) : SV_Target
            {
                float3 hit, N; float depth;
                if (!Trace(i, hit, N, depth)) discard;
                outDepth = depth;

                Particle p = _ForgeParticles[i.id];
                Deriv d = _ForgeDerivs[i.id];
                float3 V = normalize(_WorldSpaceCameraPos - hit);
                float3 L = _ForgeSunDir;

                // smooth surface normal: the gradient of the occupancy volume (large-scale shape), falling back to the
                // neighbour-derived outward direction for bodies too small for the volume; the sphere normal adds grain
                float vox = _ForgeVolSize / _ForgeVolRes;
                float e = vox * 0.85;
                float3 grad = float3(VolAt(hit + float3(e, 0, 0)) - VolAt(hit - float3(e, 0, 0)),
                                     VolAt(hit + float3(0, e, 0)) - VolAt(hit - float3(0, e, 0)),
                                     VolAt(hit + float3(0, 0, e)) - VolAt(hit - float3(0, 0, e)));
                float gl = length(grad);
                float snl = length(d.nrm);
                float3 sn = snl > 1e-3 ? d.nrm / snl : N;
                float3 vn = gl > 1e-4 ? -grad / gl : sn;
                float3 smoothN = normalize(lerp(sn, vn, saturate(gl * 4.0)));
                float w = _ForgeSmoothN * saturate(max(snl * 0.45, gl * 4.0)) * saturate(d.surf * 3.0 + 0.25);
                float3 Ns = normalize(lerp(N, smoothN, w));

                float T = p.temp;
                float melt = MeltT(p.comp);
                bool liquid = T >= melt;
                float3 albedo = UnpackSrgb(p.albedo);
                albedo *= lerp(1.0, 0.3, smoothstep(450.0, melt, T));   // heat chars and darkens: lava crust

                float ndl = dot(Ns, L);
                float diff = saturate((ndl + 0.12) / 1.12);
                float shadow = diff > 0.001 ? SunShadow(hit + Ns * i.sphere.w * 0.5, L) : 0;
                float ao = saturate(1.0 - 0.85 * VolAt(hit + Ns * vox * 1.3)) * lerp(0.45, 1.0, saturate(d.surf * 2.5 + 0.15));

                float3 col = albedo * (_ForgeSunColor * diff * shadow + _ForgeAmbient * ao * (0.7 + 0.3 * dot(Ns, -L) * 0.5 + 0.15));

                // gloss: water / ice (low composition) and anything molten
                float gloss = liquid ? 1.0 : (p.comp < 0.08 ? 0.8 : 0.08);
                float3 H = normalize(L + V);
                float fres = pow(1.0 - saturate(dot(Ns, V)), 5.0);
                float spec = pow(saturate(dot(Ns, H)), lerp(12.0, 220.0, gloss)) * lerp(0.04, 1.0, gloss) * (0.04 + 0.96 * fres + 0.5 * gloss);
                col += _ForgeSunColor * spec * shadow * saturate(ndl * 4.0);

                // limb haze on exposed sunlit surfaces
                float rim = pow(1.0 - saturate(dot(Ns, V)), 3.0) * saturate(ndl + 0.35) * saturate(d.surf * 3.0);
                col += _ForgeRim * rim * shadow;

                // blackbody glow, broken into cracks while a crust is forming
                float glow = GlowAmount(T) * _ForgeEmission;
                if (glow > 0.0)
                {
                    float3 lp = N * 2.3 + float3(i.id % 97, (i.id / 97) % 89, i.id % 83) * 1.7 + _Time.y * 0.35;
                    float cr = ValueNoise(lp) * 0.65 + ValueNoise(lp * 2.7) * 0.35;
                    // melt: slowly churning convection cells in world space, hotter in their cores
                    float3 wq = hit * 0.11 + float3(0.0, _Time.y * 0.07, _Time.y * 0.05);
                    float cell = ValueNoise(wq) * 0.6 + ValueNoise(wq * 2.9 + 4.0) * 0.4;
                    float crust = smoothstep(melt * 0.75, melt * 1.08, T);
                    float molten = lerp(0.35, 1.5, smoothstep(0.3, 0.8, cell)) * (0.8 + 0.4 * cr);
                    glow *= lerp(smoothstep(0.45, 0.75, cr) * 1.4, molten, crust);
                    col += Blackbody(T) * glow;
                }

                int mode = (int)round(_ForgeViewMode);
                if (mode != 0)
                {
                    float lit = 0.35 + 0.65 * diff;
                    float3 vc = 0;
                    if (mode == 1) vc = Inferno((log(max(T, 50.0)) - log(100.0)) / (log(6000.0) - log(100.0))) * 1.6 + Blackbody(T) * glow * 0.2;
                    else if (mode == 2)
                    {
                        float nb = (p.flags >> 8) & 15u;
                        vc = liquid ? float3(0.05, 0.6, 0.9) : lerp(float3(1.0, 0.25, 0.05), float3(0.15, 0.35, 1.0), saturate(nb / 10.0));
                        if (nb == 0 && !liquid) vc = float3(1.0, 0.85, 0.1);
                        vc *= lit;
                    }
                    else if (mode == 3) vc = Inferno(d.info.x) * (0.4 + 0.6 * lit) * 1.6;
                    else if (mode == 4) vc = Inferno(length(p.vel) / 40.0) * (0.4 + 0.6 * lit) * 1.6;
                    else
                    {
                        float c = p.comp;
                        vc = c < 0.15 ? float3(0.1, 0.35, 0.9) : c < 0.75 ? lerp(float3(0.75, 0.6, 0.4), float3(0.45, 0.3, 0.2), (c - 0.15) / 0.6) : float3(0.75, 0.3, 0.25);
                        vc *= lit;
                    }
                    col = vc;
                }
                return float4(col, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ZTest LEqual Cull Off ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragDepth
            float4 fragDepth(V2F i, out float outDepth : SV_Depth) : SV_Target
            {
                float3 hit, N; float depth;
                if (!Trace(i, hit, N, depth)) discard;
                outDepth = depth;
                return depth;
            }
            ENDHLSL
        }
    }
}
