// Used only by Tools/Euro Blocks/Bake Building Boxes to photograph a building's walls and roof.
// Pass 0: plain surface colour (texture x colour, no lighting).
// Pass 1: world normal (rgb, 0..1) and depth behind the box face in metres (a).
Shader "Hidden/BoxBake"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Color", Color) = (1,1,1,1)
    }
    SubShader
    {
        Cull Off ZWrite On ZTest LEqual

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex; float4 _MainTex_ST; float4 _Color;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert (appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = TRANSFORM_TEX(v.texcoord, _MainTex); return o; }
            float4 frag (v2f i) : SV_Target { return float4(tex2D(_MainTex, i.uv).rgb * _Color.rgb, 1); }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _BakeFace;   // xyz: outward face normal (world), w: dot(normal, point on face)
            struct v2f { float4 pos : SV_POSITION; float3 n : TEXCOORD0; float3 w : TEXCOORD1; };
            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.n = UnityObjectToWorldNormal(v.normal);
                o.w = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }
            float4 frag (v2f i) : SV_Target
            {
                float3 n = normalize(i.n);
                if (dot(n, _BakeFace.xyz) < 0) n = -n;   // double-sided meshes: the side facing the camera
                return float4(n * 0.5 + 0.5, _BakeFace.w - dot(_BakeFace.xyz, i.w));
            }
            ENDCG
        }
    }
}
