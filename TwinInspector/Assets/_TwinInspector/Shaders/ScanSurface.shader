Shader "TwinInspector/ScanSurface"
{
    // _ScanFloor (world floor height) is a global set by AutoAlignment: a per-material value went stale in material copies
    // (HandsOnTop made one before v1.10.1), so the floor kept the first height and never showed green after the floor
    // reference changed.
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
            float _ScanFloor;
            // Floor-plan cells (0.2 m) holding a wall that rises from the floor to 2 m or more, written by AutoAlignment.
            TEXTURE2D(_ScanWallMap); SAMPLER(sampler_ScanWallMap); float4 _ScanWallMapArea; // xz min, xz size in metres
            struct A { float3 vertex:POSITION; float3 normal:NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 position:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A i)
            {
                V o; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world=TransformObjectToWorld(i.vertex); o.normal=TransformObjectToWorldNormal(i.normal); o.position=TransformWorldToHClip(o.world);
                return o;
            }
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n=normalize(i.normal); float height=i.world.y-_ScanFloor;
                // Colours follow AutoAligner's evidence: walls that rise from the floor to 2 m or more, whole (blue; desks and
                // cabinets stay grey), floor (green), ceiling 2.2 m or more above the floor (amber), the rest (grey).
                float2 mapUv=(i.world.xz-_ScanWallMapArea.xy)/max(_ScanWallMapArea.zw,1e-3);
                bool onMap=all(mapUv>0) && all(mapUv<1);
                bool tall=onMap && SAMPLE_TEXTURE2D_LOD(_ScanWallMap,sampler_ScanWallMap,mapUv,0).r>.5;
                bool wall=abs(n.y)<.3, floorLike=abs(n.y)>.9 && abs(height)<.3, ceiling=abs(n.y)>.9 && height>2.2;
                half4 colour=wall&&tall?half4(.10,.55,.95,.38):floorLike?half4(.20,.80,.45,.24):ceiling?half4(.95,.65,.15,.32):half4(.75,.75,.72,.14);
                // A 25 cm world grid shows the scanned surface's shape and extent; the axis along the normal draws no lines.
                float3 cell=abs(frac(i.world/.25+.5)-.5)/max(fwidth(i.world/.25),1e-4), an=abs(n);
                float d=1e3;
                if(an.x<.7) d=min(d,cell.x);
                if(an.y<.7) d=min(d,cell.y);
                if(an.z<.7) d=min(d,cell.z);
                float rule=1-saturate(d-.5); // "line" is an HLSL keyword
                return half4(colour.rgb,saturate(colour.a+rule*.35));
            }
            ENDHLSL
        }
    }
}
