// Solid outline for the user's own tracked hand (inverted hull). Used as a second material after
// UserHandFill; its later render queue makes it draw after the fill, whose depth hides the hull
// everywhere except just outside the silhouette.
Shader "SuryaMR/User Hand Outline"
{
    Properties
    {
        _OutlineColor ("Outline Color", Color) = (1.0, 0.6, 0.1, 1.0)
        _OutlineWidth ("Outline Width (metres)", Range(0, 0.01)) = 0.0025
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+11" "IgnoreProjector"="True" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull Front

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _OutlineColor;
            float _OutlineWidth;

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Push the surface out along its normal by a fixed world-space width.
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                world += normalize(UnityObjectToWorldNormal(v.normal)) * _OutlineWidth;
                o.position = mul(UNITY_MATRIX_VP, float4(world, 1.0));
                return o;
            }

            fixed4 frag (Varyings i) : SV_Target
            {
                return _OutlineColor;
            }
            ENDCG
        }
    }
}
