Shader "TwinInspector/SceneMeshShade"
{
    // Reality-mode Select object: the headset's scene mesh drawn for SAM. Flat face normals as colour (each surface
    // direction its own hue) and darker with distance, so object edges, creases and occlusions become image edges.
    // Normals alone made the floor and a bed top the same colour (device test Dec 1), so horizontal surfaces are also
    // banded by height (a new hue every 0.6 m) and surfaces turning away from the eye darken toward the silhouette.
    // In Resources so that builds include it (loaded with Resources.Load).
    Properties { _Eye("Eye position", Vector)=(0,0,0,0) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            ZWrite On ZTest LEqual Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Eye;
            CBUFFER_END
            struct A { float3 position:POSITION; };
            struct V { float4 position:SV_POSITION; float3 world:TEXCOORD0; };
            V Vert(A i) { V o; o.world=TransformObjectToWorld(i.position); o.position=TransformWorldToHClip(o.world); return o; }
            half4 Frag(V i):SV_Target
            {
                float3 n=normalize(cross(ddy(i.world),ddx(i.world)));
                float3 toEye=normalize(_Eye.xyz-i.world); if(dot(n,toEye)<0) n=-n;
                float d=distance(i.world,_Eye.xyz);
                half3 colour=(half3)(n*.5+.5);
                float h=frac(i.world.y/.6)*6.2831853;
                half3 band=(half3)(.5+.45*float3(cos(h),cos(h-2.094),cos(h+2.094)));
                colour=lerp(colour,band,(half)(.7*abs(n.y)));
                colour*=(half)(.25+.75*saturate(dot(n,toEye)*2.5));
                colour*=(half)(.35+.65*saturate(1.2-d/8));
                return half4(colour,1);
            }
            ENDHLSL
        }
    }
}
