// MetaHuman hair cards, soft fringe: alpha-blended, only the coverage below the core cutoff (the core pass owns the rest).
Shader "MH/HairFringe"
{
    Properties
    {
        _MainTex ("Colour (A = coverage)", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Cutoff ("Core cutoff", Range(0,1)) = 0.55
        _FringeMin ("Fringe min alpha", Range(0,1)) = 0.04
        _StrandAxis ("Strand axis (0 = U, 1 = V)", Range(0,1)) = 1
        _SpecColor1 ("Primary highlight", Color) = (0.9,0.85,0.8,1)
        _SpecColor2 ("Secondary highlight (x albedo)", Color) = (1,1,1,1)
        _Shift1 ("Primary shift", Float) = -0.08
        _Shift2 ("Secondary shift", Float) = 0.12
        _Exp1 ("Primary exponent", Float) = 120
        _Exp2 ("Secondary exponent", Float) = 24
        _ShiftNoise ("Shift jitter", Float) = 0.35
        _SpecScale ("Specular scale", Float) = 0.35
        _Wrap ("Diffuse wrap", Float) = 0.6
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "IgnoreProjector"="True" }
        Cull Back
        ZWrite Off
        CGPROGRAM
        #pragma surface surfFringe Hair alpha:blend
        #pragma target 3.5
        #include "MH_HairCommon.cginc"
        half _FringeMin, _Cutoff;
        void surfFringe(Input IN, inout SurfaceOutputHair o)
        {
            surfHair(IN, o);
            clip(_Cutoff - o.Alpha);
            clip(o.Alpha - _FringeMin);
        }
        ENDCG
    }
}
