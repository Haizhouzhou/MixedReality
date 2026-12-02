Shader "TwinInspector/ScanCoverage"
{
    Properties
    {
        _Coverage("Coverage blocks (R ratio, G state/4, A known)",2D)="black"{}
        _CoverageRect("Texture rect in twin XY (x0, y0, width, height)",Vector)=(0,0,1,1)
        _BlockM("Block size (m)",Float)=1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            // Separate alpha keeps the passthrough composite correct (alpha = a + dst·(1 − a)).
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Coverage); SAMPLER(sampler_Coverage);
            CBUFFER_START(UnityPerMaterial)
            float4 _Coverage_ST;
            float4 _CoverageRect;
            float _BlockM;
            CBUFFER_END
            // Set every frame by TwinRoot: world to twin coordinates (Z up, metres).
            float4x4 _WorldToTwin;
            struct A { float3 vertex:POSITION; float3 normal:NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 position:SV_POSITION; float3 world:TEXCOORD0; float3 twin:TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A i)
            {
                V o; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world=TransformObjectToWorld(i.vertex); o.twin=mul(_WorldToTwin,float4(o.world,1)).xyz; o.position=TransformWorldToHClip(o.world);
                return o;
            }
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv=(i.twin.xy-_CoverageRect.xy)/_CoverageRect.zw;
                half4 c=SAMPLE_TEXTURE2D(_Coverage,sampler_Coverage,uv);
                if(any(uv<0)||any(uv>1)||c.a<.5) return half4(.75,.75,.72,.06); // outside the twin, or too little twin to judge
                int state=(int)round(c.g*5);
                // 1 unscanned: faint grey; 2 partly scanned: amber, stronger as it fills; 3 scanned: green;
                // 4 the scan saw floor where the twin has no data: blue-grey.
                half4 colour=state==4?half4(.45,.55,.85,.30):state==3?half4(.20,.85,.50,.34):state==2?half4(.98,.68,.18,.12+.22*c.r):half4(.75,.75,.72,.08);
                // Block outlines (1 m) make the scanned area readable as a floor map.
                float2 blocks=(i.twin.xy-_CoverageRect.xy)/max(_BlockM,1e-3);
                float2 edge=abs(frac(blocks+.5)-.5)/max(fwidth(blocks),1e-4);
                float rule=1-saturate(min(edge.x,edge.y)-.5);
                return half4(colour.rgb,saturate(colour.a+rule*.18*(state>=2)));
            }
            ENDHLSL
        }
    }
}
