// Shared hair-card lighting: Kajiya-Kay dual highlight along the strand direction, wrapped diffuse.
#ifndef MH_HAIR_COMMON
#define MH_HAIR_COMMON
#include "UnityPBSLighting.cginc"

sampler2D _MainTex;
half4 _Color, _SpecColor1, _SpecColor2;
half _StrandAxis, _Shift1, _Shift2, _Exp1, _Exp2, _SpecScale, _Wrap, _ShiftNoise, _RootDark;

struct Input { float2 uv_MainTex; float3 worldNormal; INTERNAL_DATA };

struct SurfaceOutputHair
{
    fixed3 Albedo; fixed3 Normal; half3 Emission; half Alpha;
    half3 Strand;   // world strand direction
    half Noise;
};

half hash12(float2 p) { return frac(sin(dot(floor(p), float2(12.9898, 78.233))) * 43758.5453); }

void surfHair(Input IN, inout SurfaceOutputHair o)
{
    half4 t = tex2D(_MainTex, IN.uv_MainTex);
    o.Albedo = t.rgb * _Color.rgb;
    o.Alpha = t.a;
    o.Normal = half3(0, 0, 1);
    half3 T = WorldNormalVector(IN, float3(1, 0, 0));
    half3 B = WorldNormalVector(IN, float3(0, 1, 0));
    o.Strand = normalize(lerp(T, B, _StrandAxis));
    // per-strand jitter from the atlas column (cards carry many strands side by side)
    float2 q = IN.uv_MainTex * float2(512, 4);
    if (_StrandAxis < 0.5) q = IN.uv_MainTex.yx * float2(512, 4);
    o.Noise = hash12(q) - 0.5;
}

inline half KK(half3 T, half3 H, half e)
{
    half th = dot(T, H);
    half s = sqrt(saturate(1 - th * th));
    return smoothstep(-1, 0, th) * pow(s, e);
}

inline half4 LightingHair(SurfaceOutputHair s, half3 viewDir, UnityGI gi)
{
    half3 N = s.Normal, L = gi.light.dir, V = viewDir;
    // cards are double-sided: face the normal toward the viewer
    N = dot(N, V) < 0 ? -N : N;
    half3 H = normalize(L + V);
    half3 T1 = normalize(s.Strand + N * (_Shift1 + s.Noise * _ShiftNoise));
    half3 T2 = normalize(s.Strand + N * (_Shift2 + s.Noise * _ShiftNoise));
    half nl = dot(N, L);
    half diffW = saturate((nl + _Wrap) / (1 + _Wrap));
    half spec1 = KK(T1, H, _Exp1);
    half spec2 = KK(T2, H, _Exp2) * saturate(0.6 + s.Noise * 1.5);
    half lightMask = saturate(nl * 0.5 + 0.6);
    half3 spec = (_SpecColor1.rgb * spec1 + _SpecColor2.rgb * s.Albedo * spec2 * 2) * _SpecScale * lightMask;
    half3 c = (s.Albedo * diffW + spec) * gi.light.color;
    c += s.Albedo * gi.indirect.diffuse;
    return half4(c, s.Alpha);
}

inline void LightingHair_GI(SurfaceOutputHair s, UnityGIInput data, inout UnityGI gi)
{
    gi = UnityGI_Base(data, 1, s.Normal);
    gi.light = data.light;
}
#endif
