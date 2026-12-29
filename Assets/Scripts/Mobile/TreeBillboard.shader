// Distant trees: camera-facing cards showing the real tree pre-rendered from 8 directions under the scene's sun.
// Cards hide where the terrain still draws the real tree (same rule as Unity's LOD groups: distance, LOD bias and zoom).
Shader "F1/TreeBillboard"
{
    Properties { _MainTex ("Atlas (8 views across, tree types up)", 2D) = "white" {} _Types ("Tree types", Float) = 2 _Cutoff ("Cutoff", Range(0,1)) = 0.4 }
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" "RenderPipeline"="UniversalPipeline" "DisableBatching"="True" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float _Types; half _Cutoff; CBUFFER_END
        float _TreeLodBias;
        struct A { float3 pos : POSITION; float2 corner : TEXCOORD0; float4 size : TEXCOORD1; }; // size: width, height, tree type, switch distance
        struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half fog : TEXCOORD1; };
        V vert(A i)
        {
            V o; float3 p = TransformObjectToWorld(i.pos); float2 d = _WorldSpaceCameraPos.xz - p.xz; float dist = length(d); d /= max(dist, 0.001);
            float3 right = float3(-d.y, 0, d.x); float show = step(i.size.w * _TreeLodBias * abs(UNITY_MATRIX_P._m11) / 1.7320508, distance(_WorldSpaceCameraPos, p));
            p += (right * (i.corner.x * i.size.x) + float3(0, i.corner.y * i.size.y, 0)) * show;
            float view = fmod(floor(atan2(d.x, d.y) / 6.2831853 * 8 + 8.5), 8);
            o.pos = TransformWorldToHClip(p); o.uv = float2((view + i.corner.x + 0.5) / 8, (i.size.z + i.corner.y) / _Types); o.fog = ComputeFogFactor(o.pos.z); return o;
        }
        half4 Sample(V i) { half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv); clip(c.a - _Cutoff); return c; }
        ENDHLSL
        Pass { Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            half4 frag(V i) : SV_Target { half4 c = Sample(i); return half4(MixFog(c.rgb, i.fog), 1); }
            ENDHLSL }
        Pass { Tags { "LightMode"="DepthOnly" } ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag(V i) : SV_Target { Sample(i); return 0; }
            ENDHLSL }
    }
}
