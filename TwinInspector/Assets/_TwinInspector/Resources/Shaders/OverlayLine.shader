Shader "TwinInspector/OverlayLine"
{
    // Interaction rays and pinch feedback over the panel and the twin: premultiplied alpha like the XRI default line,
    // without the depth test. In Resources so that builds include it (Shader.Find).
    Properties { _MainTex("Texture", 2D)="white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+150" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Blend One OneMinusSrcAlpha ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
            CBUFFER_END
            struct A { float3 position:POSITION; half4 color:COLOR; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 position:SV_POSITION; half4 color:COLOR; float2 uv:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A i) { V o; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.position=TransformObjectToHClip(i.position); o.color=i.color; o.uv=TRANSFORM_TEX(i.uv,_MainTex); return o; }
            half4 Frag(V i):SV_Target { half4 c=i.color*SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv); c.rgb*=c.a; return c; }
            ENDHLSL
        }
    }
}
