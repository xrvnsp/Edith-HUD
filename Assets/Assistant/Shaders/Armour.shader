// Lacquered metal for the gauntlets. The scene has no lights or surroundings to reflect (the glasses show the
// real room, which the program cannot see into), so a studio with a few soft lamps is worked out here and
// mirrored in the paint.
Shader "SuryaMR/Armour"
{
    Properties
    {
        _Color ("Paint", Color) = (0.62, 0.03, 0.04, 1)
        _Gloss ("Lamp sharpness", Range(8, 200)) = 80
        _Coat ("Clear coat", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }

        Pass
        {
            Cull Off
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;
            float _Gloss;
            float _Coat;

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 world : TEXCOORD1;
                fixed shade : TEXCOORD2;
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
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.shade = v.color.r;
                return o;
            }

            // What the metal mirrors: dark floor, bright walls, dimmer ceiling, and three lamps.
            float Studio(float3 r, float sharp)
            {
                float room = lerp(0.12, 0.75, smoothstep(-0.35, 0.1, r.y));
                room = lerp(room, 0.4, smoothstep(0.15, 0.75, r.y));
                float lamp = pow(saturate(dot(r, normalize(float3(0.4, 0.75, -0.5)))), sharp) * 3.2;
                float fill = pow(saturate(dot(r, normalize(float3(-0.8, 0.2, -0.45)))), sharp * 0.25) * 0.9;
                float back = pow(saturate(dot(r, normalize(float3(0.1, 0.35, 0.93)))), sharp * 0.4) * 1.2;
                return room + lamp + fill + back;
            }

            fixed4 frag (Varyings i, fixed facing : VFACE) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 view = normalize(UnityWorldSpaceViewDir(i.world));
                float3 n = normalize(i.normal) * (facing > 0 ? 1.0 : -1.0);

                float3 r = reflect(-view, n);
                float facingView = saturate(dot(n, view));
                float edge = pow(1.0 - facingView, 4.0);
                float body = 0.22 + 0.3 * saturate(dot(n, normalize(float3(0.3, 0.8, -0.5))));

                // Metal tints what it mirrors; the clear coat over it mirrors in white.
                float3 colour = _Color.rgb * (body + Studio(r, _Gloss) * 0.75);
                colour += _Coat * (pow(saturate(dot(r, normalize(float3(0.4, 0.75, -0.5)))), _Gloss * 2.5) * 1.4);
                colour += edge * lerp(_Color.rgb, float3(1, 1, 1), 0.45) * 0.7;
                colour *= i.shade;

                // Bright spots roll off instead of clipping flat.
                colour = colour / (1.0 + max(colour - 0.8, 0.0) * 0.6);
                return fixed4(saturate(colour), 1);
            }
            ENDCG
        }
    }
}
