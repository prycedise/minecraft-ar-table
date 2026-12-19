// Unlit block shader: texture (from a Texture2DArray bound globally by BlockTextureArray) times vertex
// colour. Shading and tint are baked into the colours by the mesher, so this stays cheap (one material
// for the whole miniature). Slice 0 is white, so blocks without a texture keep their flat colour.
// Vertex alpha 1 marks cut-out faces (glass); 0 draws texels solid. No LightMode tag, so it renders in
// the built-in pipeline and in URP.
Shader "ArTable/VertexColor"
{
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma require 2darray
            #include "UnityCG.cginc"

            UNITY_DECLARE_TEX2DARRAY(_ArTableBlocks);

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float3 uv : TEXCOORD0; // u, v in blocks; z = slice
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float3 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 tex = UNITY_SAMPLE_TEX2DARRAY(_ArTableBlocks, float3(i.uv.xy, floor(i.uv.z + 0.5)));
                clip(lerp(1.0, tex.a, i.color.a) - 0.5);
                return fixed4(tex.rgb * i.color.rgb, 1.0);
            }
            ENDCG
        }
    }
}
