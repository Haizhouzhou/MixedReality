Shader "TwinInspector/Twin"
{
    Properties
    {
        _SoftReveal("Soft shell", Float)=0 _ZWrite("Depth write", Float)=1
        // Set by TwinStyle: SrcAlpha/OneMinusSrcAlpha (5/10) while the twin blends with the room, One/Zero (1/0) with _TWIN_OPAQUE.
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend("Source blend", Float)=5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend("Destination blend", Float)=10
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        // Transparent surfaces write depth only in the solid inner reveal. The
        // soft outer shell blends without occluding passthrough or other tiles.
        // _TWIN_OPAQUE (2022 Twin view, nothing of the room shown): the material moves to the Geometry queue and draws without
        // clip() or blending, so the GPU can reject hidden fragments early (front-to-back, early depth) instead of shading every
        // layer of the building back to front. Selection tint and contour lines stay.
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "TwinInspection.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _SoftReveal;
        CBUFFER_END
        struct A { float3 positionOS:POSITION; float3 normal:NORMAL; float2 cavity:TEXCOORD1; half4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct V { float4 positionCS:SV_POSITION; float3 world:TEXCOORD0; half3 normal:TEXCOORD1; half cavity:TEXCOORD2; half4 color:COLOR; UNITY_VERTEX_OUTPUT_STEREO };
        float SelectedOrRevealed(float3 world) { return max(TwinReveal(world),step(.01,TwinSelected(world))); }
        V Vert(A i)
        {
            V o; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.world=TransformObjectToWorld(i.positionOS); o.positionCS=TransformWorldToHClip(o.world);
            o.normal=TransformObjectToWorldNormal(i.normal); o.cavity=i.cavity.x; o.color=i.color; return o;
        }
        half4 Shade(V i)
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            float reveal=TwinReveal(i.world);
            float selected=TwinSelected(i.world);
            float alpha=max(_TwinAlpha*reveal,selected*_TwinSelectionColor.a);
            #if defined(_TWIN_OPAQUE)
            alpha=1;
            #else
            clip(alpha-.001);
            #endif
            half3 colour=SRGBToLinear(i.color.rgb);
            float3 n=normalize(i.normal);
            float tone=.76+.24*abs(dot(n,normalize(float3(-.35,.8,.48))));
            half3 technical=SRGBToLinear(half3(.77,.79,.80))*tone*(1-saturate(i.cavity)*.12);
            technical=lerp(technical,half3(.0056,.0056,.0056),Contour(TwinCoordinate(i.world).z-_TwinDatum));
            half3 surface=lerp(colour,technical,_TwinTechnical);
            // Selection: the object keeps its shading under a strong tint, with a rim where it turns away from the viewer.
            float3 view=normalize(GetWorldSpaceViewDir(i.world));
            float rim=pow(1-abs(dot(n,view)),2);
            half3 tint=SRGBToLinear(_TwinSelectionColor.rgb);
            surface=lerp(surface,tint*(.55+.45*tone)+rim*.6,selected*.75);
            return half4(surface,alpha);
        }
        ENDHLSL
        Pass
        {
            Name "TwinSurface"
            Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
            ZWrite [_ZWrite] Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _TWIN_OPAQUE
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // The solid pass also draws a selected object outside the lens; the soft shell leaves it to that pass.
                #if !defined(_TWIN_OPAQUE)
                float shown=SelectedOrRevealed(i.world);
                if(_SoftReveal>.5) clip(min(.999-TwinReveal(i.world),.01-TwinSelected(i.world))); else clip(shown-.999);
                #endif
                return Shade(i);
            }
            ENDHLSL
        }
    }
}
