// Territory on the ground (EvoReplayDirector.Camp uploads it each frame in live play): each tribe's land as a union of
// circles (its home, and for yours every building and torch). Yours: a soft line in your kind's colour just inside the
// edge, nothing inside it. A neighbour's: no line, only a very faint "smell" on the ground, wisps of its
// colour drifting over its land, thinning toward the edge.
//
// _EvoTerr[k]: xyz the circle's centre (Unity space), w its radius (m); _EvoTerrCol[k]: rgb the tribe's colour (linear),
// a 0 for yours, 1 for a neighbour's far off (smell only), 0.5 for a neighbour's you're near (its border shows too). The circles of one tribe are given one after another.
#ifndef EVO_TERRITORY_INCLUDED
#define EVO_TERRITORY_INCLUDED

#define EVO_TERR_MAX 32
float _EvoTerrN;
float4 _EvoTerr[EVO_TERR_MAX];
float4 _EvoTerrCol[EVO_TERR_MAX];

float EvoSmin(float a, float b, float k) { float h = saturate(0.5 + 0.5 * (b - a) / k); return lerp(b, a, h) - k * h * (1 - h); }

void EvoTerritoryApply(inout half3 albedo, float3 wp)
{
    if (_EvoTerrN < 0.5) return;
    float mine = 1e5; half3 mineC = 0;
    half3 smellC = 0; float smellK = 0;
    half3 theirC = 0; float theirLine = 0;
    int n = (int)min(_EvoTerrN, EVO_TERR_MAX);
    for (int k = 0; k < n; k++)
    {
        float4 c = _EvoTerr[k], col = _EvoTerrCol[k];
        float d = distance(wp, c.xyz) - c.w;
        if (col.a < 0.5) { mine = EvoSmin(mine, d, 3.0); mineC = col.rgb; }
        else
        {
            if (col.a < 0.75)
            {   // a neighbour's border, once you're near it: a thinner line than yours
                float dd = d + 0.5 + (EvoNoise(wp * 0.6 + 23) - 0.5) * 0.5;
                float l = (1 - smoothstep(0.1, 0.4, abs(dd))) * (0.75 + 0.25 * EvoNoise(wp * 2.3 + 11));
                if (l > theirLine) { theirLine = l; theirC = col.rgb; }
            }
            // a neighbour's smell: strongest well inside, gone a little past the edge
            float in_ = saturate(-d / max(4.0, c.w * 0.6) + 0.35);
            if (in_ > smellK) { smellK = in_; smellC = col.rgb; }
        }
    }
    if (mine < 1e4)
    {
        // the line: ~0.8 m wide just inside the edge, its strength wandering a little (trodden, not painted)
        float wob = EvoNoise(wp * 0.6 + 17) - 0.5;
        float dd = mine + 0.6 + wob * 0.5;
        float line_ = 1 - smoothstep(0.15, 0.55, abs(dd));
        line_ *= 0.75 + 0.25 * EvoNoise(wp * 2.3 + 5);
        albedo = lerp(albedo, mineC * 1.15, saturate(line_ * 0.5));            // the border only: no tint inside
    }
    if (theirLine > 0.001) albedo = lerp(albedo, theirC * 1.15, saturate(theirLine * 0.42));
    if (smellK > 0.001)
    {
        // the smell: slow drifting wisps, very faint
        float t = _Time.y * 0.05;
        float w = EvoNoise(wp * 0.22 + float3(t, 0.0, -t) + 31) * 0.65 + EvoNoise(wp * 0.6 + 43) * 0.35;
        float wisp = smoothstep(0.55, 0.85, w);
        albedo = lerp(albedo, smellC, wisp * smellK * 0.12);
    }
}
#endif
