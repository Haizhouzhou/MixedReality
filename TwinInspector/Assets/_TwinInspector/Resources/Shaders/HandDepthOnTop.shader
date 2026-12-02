Shader "TwinInspector/HandDepthOnTop"
{
    // Hand depth written over everything (panel and twin alike) just before the hand colour pass, which then tests
    // against it: the hand is frontmost and still hides its own far fingers. Replaces the hand sample's DepthOnly.
    // In Resources so that builds include it (Shader.Find).
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+200" }
        Pass
        {
            ZWrite On ZTest Always ColorMask 0 Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A { float3 position:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 position:SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A i) { V o; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.position=TransformObjectToHClip(i.position); return o; }
            half4 Frag(V i):SV_Target { return 0; }
            ENDHLSL
        }
    }
}
