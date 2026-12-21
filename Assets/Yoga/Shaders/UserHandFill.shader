// Faint see-through fill for the user's own tracked hand, with a bright rim at the silhouette.
// Writes depth so the outline material (drawn right after, see UserHandOutline) only shows at the edges.
Shader "SuryaMR/User Hand Fill"
{
    Properties
    {
        _FillColor ("Fill Color", Color) = (0.08, 0.08, 0.08, 0.12)
        _RimColor ("Rim Color", Color) = (1.0, 0.62, 0.15, 0.85)
        _RimPower ("Rim Power", Range(0.5, 8)) = 2.5
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+10" "IgnoreProjector"="True" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite On
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _FillColor;
            fixed4 _RimColor;
            float _RimPower;

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 viewDir : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.viewDir = WorldSpaceViewDir(v.vertex);
                return o;
            }

            fixed4 frag (Varyings i) : SV_Target
            {
                float nDotV = saturate(dot(normalize(i.normal), normalize(i.viewDir)));
                float rim = pow(1.0 - nDotV, _RimPower);
                fixed3 color = lerp(_FillColor.rgb, _RimColor.rgb, rim);
                fixed alpha = saturate(_FillColor.a + rim * _RimColor.a);
                return fixed4(color, alpha);
            }
            ENDCG
        }
    }
}
