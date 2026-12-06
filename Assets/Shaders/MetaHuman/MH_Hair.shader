// MetaHuman hair cards, opaque core: alpha-tested at _Cutoff, writes depth, casts shadows.
// Pair with MH/HairFringe on the same renderer (second material) for the soft strand edges.
Shader "MH/Hair"
{
    Properties
    {
        _MainTex ("Colour (A = coverage)", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Cutoff ("Core cutoff", Range(0,1)) = 0.55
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
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Cull Back
        CGPROGRAM
        #pragma surface surfHair Hair alphatest:_Cutoff addshadow fullforwardshadows
        #pragma target 3.5
        #include "MH_HairCommon.cginc"
        ENDCG
    }
    FallBack "Legacy Shaders/Transparent/Cutout/VertexLit"
}
