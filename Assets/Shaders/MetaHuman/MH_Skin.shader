// MetaHuman skin for the built-in pipeline: per-channel wrapped diffuse (cheap sub-surface scatter: red light bleeds
// past the terminator), a softened normal for diffuse vs. the full detail normal for specular, dual-lobe GGX
// specular (MH skin uses two roughness lobes) driven by the MH SRMF specular/roughness maps, and rim backscatter.
// _MaskTex: R = specular (0.5 = default F0 0.028), G = flush, A = smoothness (1 - MH roughness).
Shader "MH/Skin"
{
    Properties
    {
        _MainTex ("Base colour", 2D) = "white" {}
        _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _MaskTex ("Mask (R spec, G flush, A smooth)", 2D) = "white" {}
        _ScatterWrap ("Scatter wrap (per channel)", Vector) = (0.45, 0.18, 0.12, 0)
        _ScatterTint ("Scatter tint", Color) = (1.0, 0.55, 0.45, 1)
        _DiffuseNormalSoften ("Diffuse normal soften", Range(0,1)) = 0.3
        _SpecScale ("Specular scale", Float) = 1.4
        _RoughnessScale ("Roughness scale", Float) = 1
        _Lobe2Mix ("Second lobe mix", Range(0,1)) = 0.15
        _Rim ("Rim backscatter", Float) = 0.08
        _AlbedoGain ("Albedo gain", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300
        CGPROGRAM
        #pragma surface surf Skin fullforwardshadows
        #pragma target 3.5
        #include "UnityPBSLighting.cginc"

        sampler2D _MainTex, _BumpMap, _MaskTex;
        half _BumpScale, _DiffuseNormalSoften, _SpecScale, _RoughnessScale, _Lobe2Mix, _Rim, _AlbedoGain;
        half4 _ScatterWrap, _ScatterTint;

        struct Input { float2 uv_MainTex; float3 worldNormal; INTERNAL_DATA };

        struct SurfaceOutputSkin
        {
            fixed3 Albedo;
            fixed3 Normal;        // world-space detail normal (filled in by the surface-shader plumbing)
            half3 Emission;
            half Alpha;
            half Smoothness;
            half Specular;
            half Occlusion;
            half3 VertexNormal;   // world-space geometric normal (for the softened diffuse normal)
        };

        void surf (Input IN, inout SurfaceOutputSkin o)
        {
            half4 bc = tex2D(_MainTex, IN.uv_MainTex);
            half4 m = tex2D(_MaskTex, IN.uv_MainTex);
            o.Albedo = bc.rgb * _AlbedoGain;
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale);
            o.VertexNormal = WorldNormalVector(IN, float3(0, 0, 1));
            o.Smoothness = saturate(1 - (1 - m.a) * _RoughnessScale);
            o.Specular = m.r;
            o.Occlusion = 1;
            o.Alpha = 1;
        }

        inline half3 SkinDirect(SurfaceOutputSkin s, half3 V, half3 L, half3 lightCol)
        {
            half3 Nd = normalize(lerp(s.Normal, s.VertexNormal, _DiffuseNormalSoften));
            half ndlD = dot(Nd, L);
            half3 w = _ScatterWrap.rgb;
            // wrapped, energy-normalised per channel; the extra (red) light past the terminator gets the scatter tint
            // scatter only around the terminator: wrapped minus lambert peaks near N.L = 0 and fades in full light
            half3 wrapped = saturate((ndlD + w) / (1 + w));
            half lambert = saturate(ndlD);
            half3 term = saturate(1 - abs(ndlD) * 2.5);
            half3 diff = lambert + max(0, wrapped - lambert) * _ScatterTint.rgb * term;

            half3 N = s.Normal;
            half3 H = Unity_SafeNormalize(L + V);
            half nl = saturate(dot(N, L)), nv = abs(dot(N, V)), nh = saturate(dot(N, H)), lh = saturate(dot(L, H));
            half r1 = max(0.08, PerceptualRoughnessToRoughness(1 - s.Smoothness));
            half r2 = max(0.08, r1 * 0.55);
            half vis = SmithJointGGXVisibilityTerm(nl, nv, r1);
            half D = lerp(GGXTerm(nh, r1), GGXTerm(nh, r2), _Lobe2Mix);
            half f0 = 0.028 * 2 * s.Specular;
            half spec = max(0, vis * D * UNITY_PI * nl) * FresnelTerm(f0.xxx, lh).r * _SpecScale;
            return (s.Albedo * diff + spec) * lightCol;
        }

        inline half4 LightingSkin (SurfaceOutputSkin s, half3 viewDir, UnityGI gi)
        {
            half3 V = viewDir;
            half3 c = SkinDirect(s, V, gi.light.dir, gi.light.color);
            // indirect: soft diffuse ambient, slightly reddened in the scatter tint; rim backscatter on silhouettes
            half nv = saturate(dot(s.Normal, V));
            c += s.Albedo * gi.indirect.diffuse;
            half fr = pow(1 - nv, 4);
            c += s.Albedo * _ScatterTint.rgb * fr * _Rim * (gi.indirect.diffuse + gi.light.color * 0.25);
            half f0 = 0.028 * 2 * s.Specular;
            half r = PerceptualRoughnessToRoughness(1 - s.Smoothness);
            half surfaceReduction = 1.0 / (r * r + 1.0);
            c += surfaceReduction * gi.indirect.specular * FresnelLerp(f0.xxx, 0.3.xxx, nv) * _SpecScale;
            return half4(c, 1);
        }

        inline void LightingSkin_GI (SurfaceOutputSkin s, UnityGIInput data, inout UnityGI gi)
        {
            Unity_GlossyEnvironmentData g = UnityGlossyEnvironmentSetup(s.Smoothness, data.worldViewDir, s.Normal, 0.028.xxx);
            gi = UnityGlobalIllumination(data, s.Occlusion, s.Normal, g);
        }
        ENDCG
    }
    FallBack "Standard"
}
