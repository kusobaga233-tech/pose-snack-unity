Shader "PoseSnake/WebSixAdditive"
{
    Properties { _MainTex ("Motion mask", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off
        Blend SrcAlpha One
        ColorMask RGB
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            struct Input { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 tint : COLOR; };
            struct Output { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 tint : COLOR; };
            sampler2D _MainTex;
            Output vert(Input v)
            {
                Output o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.tint = v.tint;
                return o;
            }
            fixed4 frag(Output i) : SV_Target
            {
                // Sprite masks carry coverage only. RGB stays unpremultiplied for SrcAlpha One.
                return fixed4(i.tint.rgb, i.tint.a * tex2D(_MainTex, i.uv).a);
            }
            ENDCG
        }
    }
    Fallback Off
}
