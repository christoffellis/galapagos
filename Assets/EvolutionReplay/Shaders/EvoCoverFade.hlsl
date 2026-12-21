#ifndef EVO_COVER_FADE_INCLUDED
#define EVO_COVER_FADE_INCLUDED
// Ground cover's distance fade, worked out on the GPU (EvoGroundCover.gpuFade): its tiles hand EvoBRG the same instances
// every frame (kept blocks), and each instance decides here what the CPU used to decide clump by clump:
// - thinned away toward the reach (its rank above the keep share there), and shrunk to 55% as it goes;
// - which detail it shows: the near mesh within the LOD distance, the far one beyond (both are drawn for a tile that
//   straddles it, and each instance keeps only its own).
// The instance's data rides in _EvoGrow (EvoInstProps.hlsl), as 2 + 2 x mode + rank (rank 0..1): mode 0 has no far mesh,
// 1 is the near mesh, 2 the far one. Plants' growth is 0..1 and everything else's 1, so anything under 1.5 is left alone
// (and to EvoEmerge any value over 1 is simply full grown). Only the BatchRendererGroup path carries it: classic
// instancing (EvoBRG off) keeps the CPU fade.
//
// Include after EvoInstProps.hlsl. EvoCoverFade(k) is false for an instance that is thinned away or not its detail here
// (draw nothing: put its vertex at 0 clip-space so the triangle has no area); k is the scale to apply to object space.

float4 _EvoCoverFade;   // x fade from, y reach (metres from the camera), z keep share (zooming out; 1 when full), w LOD distance squared
float4 _EvoCoverCam;    // xyz the camera position the tiles were judged from

bool EvoCoverFade(out float k)
{
    k = 1;
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    float g = EVO_GROW;
    if (g < 1.5) return true;
    float c = g - 2;
    float mode = floor(c * 0.5);
    float rank = c - 2 * mode;
    float3 o = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
    float3 d = o - _EvoCoverCam.xyz;
    float d2 = dot(d, d);
    if (mode > 0.5 && mode < 1.5 && d2 > _EvoCoverFade.w) return false;    // near mesh past the LOD distance
    if (mode > 1.5 && d2 <= _EvoCoverFade.w) return false;                 // far mesh within it
    float t = saturate((sqrt(d2) - _EvoCoverFade.x) / max(_EvoCoverFade.y - _EvoCoverFade.x, 1e-4));
    float e = t * t * (3 - 2 * t);
    if (rank > _EvoCoverFade.z * (1 - e)) return false;
    k = lerp(1, 0.55, e);
#endif
    return true;
}
#endif
