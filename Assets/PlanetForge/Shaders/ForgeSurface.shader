// Merged surface for the particle matter (screen-space surface reconstruction, as used for particle fluids).
// Pass 0 Splat (half resolution): every particle as a ray-traced sphere into offscreen targets: eye depth + coverage,
//               albedo, emission + gloss, and MATERIAL COORDINATES (where the particle sat in its body when built).
// Pass 1/2 Blur: separable, depth-aware Gaussian with a radius fixed in world units, so the bumps between spheres melt
//               into one surface at any zoom. Coverage is blurred too and kept above 1/2, which rounds silhouettes.
//               Blurring the material coordinates interpolates them smoothly across the surface.
// Pass 3 Composite (full resolution, URP opaque queue): edge-aware upsample, position from the smoothed depth, normal
//               from the occupancy-volume gradient (two scales), then fine rock detail evaluated in material
//               coordinates (so it is continuous and travels with the matter as bodies spin, break and flow) and
//               bump-mapped through screen derivatives. Shading: sun, volume shadows + AO, gloss, rim, emission.
// The splat and blur passes run from a command buffer (ForgeView); only the composite is drawn by URP.
Shader "PlanetForge/Surface"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #pragma target 5.0
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "ForgeCommon.hlsl"

        StructuredBuffer<Particle> _ForgeParticles;
        StructuredBuffer<Deriv> _ForgeDerivs;
        StructuredBuffer<float4> _ForgeAnchors;
        Texture3D<float> _ForgeVol;
        SamplerState sampler_linear_clamp;
        float3 _ForgeVolOrigin; float _ForgeVolSize; float _ForgeVolRes;
        float3 _ForgeSunDir; float3 _ForgeSunColor; float3 _ForgeAmbient; float3 _ForgeRim;
        float _ForgeRadiusScale, _ForgeViewMode, _ForgeEmission, _ForgeShadowK;

        float4x4 _PfVP, _PfInvVP;
        float3 _PfCamPos, _PfCamUp, _PfCamFwd;
        float4 _PfSize;                 // width, height, 1/width, 1/height of the offscreen targets
        float _PfBlurWorld, _PfProjScale, _PfRefDepth, _PfRangeSigma, _PfVolNormal, _PfDetailFreq, _PfBump;
        Texture2D<float4> _PfD;         // x eye depth (0 = empty), y coverage, z crust/melt factor
        Texture2D<float4> _PfC;         // rgb albedo (linear), a exposure
        Texture2D<float4> _PfE;         // rgb emission (HDR), a gloss
        Texture2D<float4> _PfA;         // xyz material coordinates, w water

        static const float2 kCorners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };

        float VolAt(float3 w)
        {
            float3 uv = (w - _ForgeVolOrigin) / _ForgeVolSize;
            if (any(uv < 0) || any(uv > 1)) return 0;
            return _ForgeVol.SampleLevel(sampler_linear_clamp, uv, 0);
        }

        float SunShadow(float3 w, float3 L)
        {
            float vox = _ForgeVolSize / _ForgeVolRes;
            float t = vox * 2.0, stepL = vox, od = 0;
            [loop] for (int s = 0; s < 30; s++)
            {
                float3 uv = (w + L * t - _ForgeVolOrigin) / _ForgeVolSize;
                if (any(uv < 0) || any(uv > 1)) break;
                od += max(_ForgeVol.SampleLevel(sampler_linear_clamp, uv, 0) - 0.06, 0) * stepL;
                t += stepL; stepL *= 1.1;
                if (od > vox * 4.0) break;
            }
            return exp(-od / vox * 2.5 * _ForgeShadowK);
        }

        struct FV { float4 pos : SV_POSITION; };
        FV vfull(uint vid : SV_VertexID)
        {
            FV o;
            float2 uv = float2((vid << 1) & 2, vid & 2);
            o.pos = float4(uv * 2.0 - 1.0, 0.5, 1.0);
            return o;
        }

        // world ray through an offscreen uv (the flip of the offscreen projection is inside _PfInvVP)
        float3 UvRay(float2 uv)
        {
            float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
            float4 a = mul(_PfInvVP, float4(ndc, 0.2, 1.0));
            float4 b = mul(_PfInvVP, float4(ndc, 0.8, 1.0));
            float3 d = normalize(b.xyz / b.w - a.xyz / a.w);
            return dot(d, _PfCamFwd) < 0 ? -d : d;
        }

        float3 UvWorld(float2 uv, float eyeDepth)
        {
            float3 d = UvRay(uv);
            return _PfCamPos + d * (eyeDepth / max(dot(d, _PfCamFwd), 1e-4));
        }
        ENDHLSL

        // ---------------------------------------------------------------------------------------------- 0 splat
        Pass
        {
            Name "ForgeSplat"
            Tags { "LightMode" = "ForgeSplat" }
            ZWrite On ZTest LEqual Cull Off Blend Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            struct V2F
            {
                float4 pos : SV_POSITION;
                float3 wp : TEXCOORD0;
                nointerpolation float4 sphere : TEXCOORD1;
                nointerpolation uint id : TEXCOORD2;
            };

            V2F vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                V2F o = (V2F)0;
                Particle p = _ForgeParticles[iid];
                o.id = iid;
                if (!Alive(p) || p.temp >= VaporT(p.comp)) { o.pos = float4(0, 0, -2, 1); return o; }
                float rv = p.radius * _ForgeRadiusScale;
                float3 toCam = _PfCamPos - p.pos;
                float dist = length(toCam);
                toCam /= max(dist, 1e-4);
                float3 right = normalize(cross(_PfCamUp, toCam));
                float3 up = cross(toCam, right);
                float2 c = kCorners[vid];
                o.wp = p.pos + toCam * min(rv, dist * 0.5) + (right * c.x + up * c.y) * rv;
                o.pos = mul(_PfVP, float4(o.wp, 1));
                o.sphere = float4(p.pos, rv);
                return o;
            }

            struct MRT { float4 d : SV_Target0; float4 c : SV_Target1; float4 e : SV_Target2; float4 a : SV_Target3; float depth : SV_Depth; };

            MRT frag(V2F i)
            {
                float3 ro = _PfCamPos;
                float3 rd = normalize(i.wp - ro);
                float3 oc = ro - i.sphere.xyz;
                float b = dot(oc, rd);
                float h = b * b - (dot(oc, oc) - i.sphere.w * i.sphere.w);
                if (h < 0) discard;
                // flattened sphere: only 35% of the bulge, so a packed layer of particles splats as a nearly flat sheet
                // (the blur then removes the rest) instead of a field of domes that shade as grain
                float t = -b - 0.35 * sqrt(h);
                if (t < 0) discard;
                float3 hit = ro + rd * t;
                float4 clip = mul(_PfVP, float4(hit, 1));

                Particle p = _ForgeParticles[i.id];
                Deriv dv = _ForgeDerivs[i.id];
                float T = p.temp;
                float melt = MeltT(p.comp);
                bool liquid = T >= melt;
                float3 albedo = UnpackSrgb(p.albedo) * lerp(1.0, 0.3, smoothstep(450.0, melt, T));
                float gloss = liquid ? 1.0 : (p.comp < 0.08 ? 0.8 : 0.06);
                float crust = smoothstep(melt * 0.75, melt * 1.08, T);
                float3 emis = Blackbody(T) * GlowAmount(T) * _ForgeEmission;

                int mode = (int)round(_ForgeViewMode);
                if (mode != 0)
                {
                    float3 vc;
                    if (mode == 1) vc = Inferno((log(max(T, 50.0)) - log(100.0)) / (log(6000.0) - log(100.0)));
                    else if (mode == 2)
                    {
                        float nb = (p.flags >> 8) & 15u;
                        vc = liquid ? float3(0.05, 0.6, 0.9) : lerp(float3(1.0, 0.25, 0.05), float3(0.15, 0.35, 1.0), saturate(nb / 10.0));
                        if (nb == 0 && !liquid) vc = float3(1.0, 0.85, 0.1);
                    }
                    else if (mode == 3) vc = Inferno(dv.info.x);
                    else if (mode == 4) vc = Inferno(length(p.vel) / 40.0);
                    else
                    {
                        float c = p.comp;
                        vc = c < 0.15 ? float3(0.1, 0.35, 0.9) : c < 0.75 ? lerp(float3(0.75, 0.6, 0.4), float3(0.45, 0.3, 0.2), (c - 0.15) / 0.6) : float3(0.75, 0.3, 0.25);
                    }
                    albedo = vc * 0.7; emis = vc * 0.45; gloss = 0.05; crust = 0;
                }

                MRT o;
                o.d = float4(dot(hit - _PfCamPos, _PfCamFwd), 1.0, crust, 0);
                o.c = float4(albedo, dv.surf);
                o.e = float4(emis, gloss);
                o.a = _ForgeAnchors[i.id];
                o.depth = clip.z / clip.w;
                return o;
            }
            ENDHLSL
        }

        // ---------------------------------------------------------------------------------------------- 1, 2 blur
        HLSLINCLUDE
        struct BlurOut { float4 d : SV_Target0; float4 c : SV_Target1; float4 e : SV_Target2; float4 a : SV_Target3; };

        BlurOut Blur(int2 p, int2 dir)
        {
            float4 d0 = _PfD.Load(int3(p, 0));
            bool filled = d0.x > 0;
            float zref = filled ? d0.x : _PfRefDepth;
            float rpx = clamp(_PfBlurWorld * _PfProjScale / max(zref, 0.1), 1.0, 40.0);
            const int N = 8;
            float stepPx = max(rpx / N, 1.0);
            float sig = rpx * 0.5;
            float inv2s2 = 1.0 / (2.0 * sig * sig);
            float inv2r2 = 1.0 / (2.0 * _PfRangeSigma * _PfRangeSigma);
            float cut = 3.5 * _PfRangeSigma;
            float sumW = 0, sumZ = 0, sumK = 0, covW = 0, allW = 0;
            float4 sumC = 0, sumE = 0, sumA = 0;
            int2 maxP = int2(_PfSize.xy) - 1;
            [loop] for (int k = -N; k <= N; k++)
            {
                float off = k * stepPx;
                int2 q = clamp(p + dir * (int)round(off), int2(0, 0), maxP);
                float4 s = _PfD.Load(int3(q, 0));
                float wg = exp(-off * off * inv2s2);
                allW += wg;
                covW += wg * s.y;
                if (s.x > 0)
                {
                    float dz = s.x - d0.x;
                    float wr = filled ? (abs(dz) > cut ? 0.0 : exp(-dz * dz * inv2r2)) : 1.0;
                    float w = wg * wr * max(s.y, 1e-3);
                    sumW += w; sumZ += w * s.x; sumK += w * s.z;
                    sumC += w * _PfC.Load(int3(q, 0));
                    sumE += w * _PfE.Load(int3(q, 0));
                    sumA += w * _PfA.Load(int3(q, 0));
                }
            }
            BlurOut o;
            float iw = sumW > 0 ? 1.0 / sumW : 0;
            o.d = float4(sumZ * iw, covW / allW, sumK * iw, 0);
            o.c = sumC * iw;
            o.e = sumE * iw;
            o.a = sumA * iw;
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "ForgeBlurH"
            Tags { "LightMode" = "ForgeBlur" }
            ZWrite Off ZTest Always Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex vfull
            #pragma fragment frag
            BlurOut frag(FV i) { return Blur(int2(i.pos.xy), int2(1, 0)); }
            ENDHLSL
        }

        Pass
        {
            Name "ForgeBlurV"
            Tags { "LightMode" = "ForgeBlur" }
            ZWrite Off ZTest Always Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex vfull
            #pragma fragment frag
            BlurOut frag(FV i) { return Blur(int2(i.pos.xy), int2(0, 1)); }
            ENDHLSL
        }

        // ---------------------------------------------------------------------------------------------- 3 composite
        HLSLINCLUDE
        // camera pixel -> offscreen uv (the offscreen targets are always rendered with a flipped projection)
        float2 ToOffscreenUv(float2 svpos)
        {
            float2 uv = svpos / _ScaledScreenParams.xy;
            if (_ProjectionParams.x > 0) uv.y = 1.0 - uv.y;
            return uv;
        }

        struct Fetch { float4 d, c, e, a; float cov; bool ok; };

        // edge-aware bilinear upsample: blend only texels that hold surface at about the front-most depth
        Fetch Upsample(float2 uv, bool full)
        {
            float2 f = uv * _PfSize.xy - 0.5;
            int2 i0 = int2(floor(f));
            float2 t = f - i0;
            int2 maxP = int2(_PfSize.xy) - 1;
            float4 dd[4]; int2 q[4];
            float wb[4] = { (1 - t.x) * (1 - t.y), t.x * (1 - t.y), (1 - t.x) * t.y, t.x * t.y };
            float zfront = 1e20, cov = 0;
            [unroll] for (int k = 0; k < 4; k++)
            {
                q[k] = clamp(i0 + int2(k & 1, k >> 1), int2(0, 0), maxP);
                dd[k] = _PfD.Load(int3(q[k], 0));
                cov += wb[k] * dd[k].y;
                if (dd[k].x > 0 && dd[k].y > 0.3) zfront = min(zfront, dd[k].x);
            }
            Fetch o = (Fetch)0;
            o.cov = cov;
            float sw = 0;
            [unroll] for (int j = 0; j < 4; j++)
            {
                float w = (dd[j].x > 0 && abs(dd[j].x - zfront) < _PfRangeSigma * 2.0) ? wb[j] : 0;
                if (w <= 0) continue;
                sw += w;
                o.d += w * dd[j];
                if (full)
                {
                    o.c += w * _PfC.Load(int3(q[j], 0));
                    o.e += w * _PfE.Load(int3(q[j], 0));
                    o.a += w * _PfA.Load(int3(q[j], 0));
                }
            }
            o.ok = sw > 0 && cov > 0.5;
            if (sw > 0) { float iw = 1.0 / sw; o.d *= iw; o.c *= iw; o.e *= iw; o.a *= iw; }
            return o;
        }

        // band-limited fade for a noise octave: fp = cycles per screen pixel at that octave's frequency; an octave
        // finer than ~1/3 cycle per pixel would alias into speckle, so it fades to its mean instead
        float OctaveFade(float fp) { return 1.0 - smoothstep(0.15, 0.35, fp); }

        // detail noise in material coordinates, from boulder scale down to the pixel; fp = pixel footprint in q units
        float DetailHeight(float3 q, float fp)
        {
            float v = 0, a = 0.3, n = 0;
            [unroll] for (int k = 0; k < 6; k++)
            {
                float w = a * OctaveFade(fp);
                float o = ValueNoise(q) - 0.5;
                if (k == 1 || k == 2) o = 0.35 - abs(o) * 2.0;   // ridged mid octaves: chips and crests, not blobs
                v += w * o; n += a;
                q = q * 2.03 + 13.1; fp *= 2.03; a *= (k == 0 ? 1.1 : 0.62);
            }
            float base = 0.5 + v / n;
            // ridges: soft crests of strata on the large scale only
            float rq = 1.0 - abs(ValueNoise(q * 0.0185) * 2.0 - 1.0);
            return base * 0.75 + rq * rq * 0.25;
        }
        ENDHLSL

        Pass
        {
            Name "ForgeComposite"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On ZTest LEqual Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex vfull
            #pragma fragment frag

            float4 frag(FV i, out float outDepth : SV_Depth) : SV_Target
            {
                float2 uv = ToOffscreenUv(i.pos.xy);
                Fetch s = Upsample(uv, true);
                float3 P = UvWorld(uv, max(s.d.x, 1e-3));
                float4 hc = TransformWorldToHClip(P);
                outDepth = hc.z / hc.w;
                float3 V = normalize(_WorldSpaceCameraPos - P);

                // base normal: occupancy-volume gradient at two scales (smooth, no lattice terraces); screen-space
                // depth normal for debris too small for the volume
                float3 N;
                {
                    // central differences over two half-res texels each way: averages out the residue the separable
                    // blur leaves (which forward differences turn into streaks); one-sided where a side leaves the surface
                    float2 tx = _PfSize.zw * 2.0;
                    float3 px = 0, py = 0;
                    {
                        Fetch a = Upsample(uv + float2(tx.x, 0), false), b = Upsample(uv - float2(tx.x, 0), false);
                        bool oa = a.ok && abs(a.d.x - s.d.x) < _PfRangeSigma * 3.0, ob = b.ok && abs(b.d.x - s.d.x) < _PfRangeSigma * 3.0;
                        float3 pa = oa ? UvWorld(uv + float2(tx.x, 0), a.d.x) : P, pb = ob ? UvWorld(uv - float2(tx.x, 0), b.d.x) : P;
                        px = (oa || ob) ? pa - pb : 0;
                    }
                    {
                        Fetch a = Upsample(uv + float2(0, tx.y), false), b = Upsample(uv - float2(0, tx.y), false);
                        bool oa = a.ok && abs(a.d.x - s.d.x) < _PfRangeSigma * 3.0, ob = b.ok && abs(b.d.x - s.d.x) < _PfRangeSigma * 3.0;
                        float3 pa = oa ? UvWorld(uv + float2(0, tx.y), a.d.x) : P, pb = ob ? UvWorld(uv - float2(0, tx.y), b.d.x) : P;
                        py = (oa || ob) ? pa - pb : 0;
                    }
                    N = normalize(cross(px, py));
                    if (!all(isfinite(N)) || dot(px, px) * dot(py, py) == 0) N = V;
                    if (dot(N, V) < 0) N = -N;
                }
                float vox = _ForgeVolSize / _ForgeVolRes;
                float3 grad = 0;
                [unroll] for (int k = 1; k <= 2; k++)
                {
                    float e3 = vox * 1.1 * k;
                    grad += float3(VolAt(P + float3(e3, 0, 0)) - VolAt(P - float3(e3, 0, 0)),
                                   VolAt(P + float3(0, e3, 0)) - VolAt(P - float3(0, e3, 0)),
                                   VolAt(P + float3(0, 0, e3)) - VolAt(P - float3(0, 0, e3)));
                }
                float gl = length(grad);
                if (gl > 1e-4)
                {
                    float3 nv = -grad / gl;
                    if (dot(nv, V) > -0.2) N = normalize(lerp(N, nv, saturate(gl * 2.0) * _PfVolNormal));
                }

                float3 albedo = s.c.rgb;
                float gloss = s.e.a;
                float water = saturate(s.a.w);

                // fine rock detail in material coordinates, bump-mapped with screen derivatives (surface gradient)
                float3 mq = s.a.xyz * _PfDetailFreq;
                // pixel footprint in material units; capped so a seam between bodies (anchor jump) only kills detail
                float fp = min(max(length(ddx_fine(mq)), length(ddy_fine(mq))), 4.0);
                float hgt = DetailHeight(mq, fp);
                // soft, broad colour mottling only (two low octaves); the relief itself comes from the simulated shape
                float tone = 0.5 + ((ValueNoise(mq * 0.12 + 7.0) - 0.5) * 0.65 + (ValueNoise(mq * 0.37 + 3.0) - 0.5) * 0.35) * OctaveFade(fp * 0.37);
                float rough = (1.0 - gloss) * (1.0 - water);
                albedo *= lerp(1.0, 0.86 + 0.28 * tone, rough);
                {
                    float3 dPdx = ddx_fine(P), dPdy = ddy_fine(P);
                    float dhx = ddx_fine(hgt), dhy = ddy_fine(hgt);
                    float3 r1 = cross(dPdy, N), r2 = cross(N, dPdx);
                    float det = dot(dPdx, r1);
                    float3 sg = sign(det) * (dhx * r1 + dhy * r2);
                    float sgl = length(sg);
                    float lim = abs(det) * 2.0;
                    if (sgl > lim) sg *= lim / sgl;   // no spikes across silhouettes
                    float3 nb = normalize(abs(det) * N - sg * _PfBump / max(_PfDetailFreq, 1e-3) * rough);
                    if (all(isfinite(nb))) N = nb;
                }
                if (!s.ok) discard;

                float3 L = _ForgeSunDir;
                float ndl = dot(N, L);
                float diff = saturate((ndl + 0.06) / 1.06);
                float shadow = diff > 0.001 ? SunShadow(P + N * vox * 0.6, L) : 0;
                float ao = saturate(1.0 - 0.75 * VolAt(P + N * vox * 1.5)) * (1.0 - 0.4 * saturate(_PfBump) * (1.0 - hgt));

                float3 col = albedo * (_ForgeSunColor * diff * shadow + _ForgeAmbient * ao * (1.2 + 0.4 * dot(N, -L)));
                float3 H = normalize(L + V);
                float fres = pow(1.0 - saturate(dot(N, V)), 5.0);
                float spec = pow(saturate(dot(N, H)), lerp(16.0, 380.0, gloss)) * lerp(0.03, 1.5, gloss) * (0.04 + 0.96 * fres + 0.4 * gloss);
                col += _ForgeSunColor * spec * shadow * saturate(ndl * 4.0);
                float rim = pow(1.0 - saturate(dot(N, V)), 3.0) * saturate(ndl + 0.3);
                col += _ForgeRim * rim * shadow;

                // emission: churning convection cells on melt, a web of glowing cracks on a forming crust (both in
                // material coordinates, so they flow with the matter)
                float3 emis = s.e.rgb;
                if (dot(emis, 1) > 1e-3 && _ForgeViewMode < 0.5)
                {
                    float3 wq = s.a.xyz * 0.1 + float3(0.0, _Time.y * 0.05, _Time.y * 0.04);
                    float cells = ValueNoise(wq) * 0.6 + ValueNoise(wq * 2.7 + 4.0) * 0.4;
                    float cracks = 1.0 - abs(ValueNoise(s.a.xyz * 0.32) * 2.0 - 1.0);
                    cracks = lerp(0.5, cracks, OctaveFade(fp / _PfDetailFreq * 0.32 * 3.0));
                    cracks = pow(saturate(cracks), 7.0) * 2.0 + 0.06 + 0.2 * (1.0 - hgt);
                    float molten = lerp(0.3, 1.6, smoothstep(0.3, 0.8, cells));
                    emis *= lerp(cracks, molten, s.d.z);
                }
                col += emis;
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
            #pragma vertex vfull
            #pragma fragment frag
            float4 frag(FV i, out float outDepth : SV_Depth) : SV_Target
            {
                float2 uv = ToOffscreenUv(i.pos.xy);
                Fetch s = Upsample(uv, false);
                if (!s.ok) discard;
                float4 hc = TransformWorldToHClip(UvWorld(uv, s.d.x));
                outDepth = hc.z / hc.w;
                return outDepth;
            }
            ENDHLSL
        }
    }
}
