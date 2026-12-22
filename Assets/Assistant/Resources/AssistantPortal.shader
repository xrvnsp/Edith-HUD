// A round window onto another sky. What shows through is chosen by the direction the eye looks through it, so it
// behaves like a hole in the air: step sideways and the sky behind stays where it is. Three skies are made here
// from noise and nothing else, so they need no pictures: a nebula with a star band, a folded "multiverse" of
// fractal light, and a twin-sun dawn with a ringed planet. They blend into each other through _Mix.
Shader "SuryaMR/Mystic Portal"
{
    Properties
    {
        _Mix ("Weights of the three skies", Vector) = (1, 0, 0, 0)
        _Open ("Opening (0 closed, 1 full)", Range(0, 1)) = 1
        _Clock ("Seconds, set by the script", Float) = 0
        _Zoom ("Magnification of the sky", Float) = 3
        [HDR] _Rim ("Rim fire", Color) = (1, 0.55, 0.14, 1)
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "IgnoreProjector"="True" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            ZTest LEqual

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _Mix;
            float _Open;
            float _Clock;
            float _Zoom;
            float4 _Rim;

            struct Attributes
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 direction : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv * 2.0 - 1.0;
                // The sky is read in the portal's own space, so it is always composed the same way round the opening.
                float3 eye = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1.0)).xyz;
                o.direction = v.vertex.xyz - eye;
                return o;
            }

            // ---- noise

            float h13 (float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float3 h33 (float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            float vnoise (float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                float a = h13(i), b = h13(i + float3(1, 0, 0)), c = h13(i + float3(0, 1, 0)), d = h13(i + float3(1, 1, 0));
                float e = h13(i + float3(0, 0, 1)), g = h13(i + float3(1, 0, 1)), k = h13(i + float3(0, 1, 1)), m = h13(i + float3(1, 1, 1));
                return lerp(lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y), lerp(lerp(e, g, f.x), lerp(k, m, f.x), f.y), f.z);
            }

            float fbm (float3 p)
            {
                float sum = 0.0, amp = 0.5;
                for (int i = 0; i < 5; i++)
                {
                    sum += amp * vnoise(p);
                    p = p * 2.03 + float3(1.7, 9.2, 3.1);
                    amp *= 0.5;
                }
                return sum;
            }

            float3 rotY (float3 p, float a)
            {
                float c = cos(a), s = sin(a);
                return float3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z);
            }

            // Points of light scattered through space: a random point in each cell, kept if its cell rolled high enough.
            float3 stars (float3 d, float scale, float keep, float size, float t)
            {
                float3 p = d * scale;
                float3 id = floor(p);
                float roll = h13(id + 17.0);
                if (roll < keep) return 0.0;
                float3 centre = 0.5 + (h33(id) - 0.5) * 0.6;
                float near = length(frac(p) - centre) / size;
                float shine = pow(saturate(1.0 - near), 2.0) * (roll - keep) / (1.0 - keep);
                shine *= 0.7 + 0.3 * sin(t * 2.5 + roll * 60.0);
                float3 tint = lerp(float3(1.0, 0.78, 0.55), float3(0.6, 0.78, 1.0), h13(id + 7.1));
                return tint * shine * 3.0;
            }

            // ---- the three skies

            float3 nebula (float3 d, float t)
            {
                d = rotY(d, t * 0.012);
                float3 axis = normalize(float3(0.35, 0.8, 0.4));
                float band = exp(-pow(dot(d, axis), 2.0) * 7.0);
                float dust = fbm(d * 5.0 + 4.0);
                float cloud = fbm(d * 3.4 + dust * 1.5);

                float3 col = float3(0.004, 0.004, 0.012);
                col += float3(0.55, 0.14, 0.85) * pow(cloud, 3.2) * 2.6;
                col += float3(0.08, 0.40, 1.00) * pow(fbm(d * 4.6 + 9.0 + dust), 3.6) * 3.0;
                col += float3(1.00, 0.34, 0.10) * pow(fbm(d * 2.8 - 5.0 + dust * 0.7), 3.8) * 3.4 * (0.25 + band);
                col += float3(1.0, 0.84, 0.70) * band * pow(dust, 3.0) * 1.4;
                // Dark lanes of dust crossing the bright band.
                col *= 1.0 - band * smoothstep(0.5, 0.74, fbm(d * 12.0)) * 0.85;

                col += stars(d, 26.0, 0.55, 0.2, t) * 1.6;
                col += stars(d, 62.0, 0.5, 0.22, t);
                col += stars(d, 140.0, 0.45, 0.24, t) * 0.9;
                col += (0.4 + band) * stars(d, 300.0, 0.3, 0.26, t) * 0.8;
                return col * 0.8;
            }

            // Folded space: the same shape mirrored and inverted over and over, which reads as many worlds at once.
            float3 multiverse (float3 d, float t)
            {
                float3 p = rotY(d, t * 0.04) * 0.95;
                float3 c = float3(0.82, 0.63 + 0.05 * sin(t * 0.17), 0.57);
                float travel = 0.0, last = 0.0, seam = 1000.0;
                for (int i = 0; i < 9; i++)
                {
                    p = abs(p) / max(dot(p, p), 0.06) - c;
                    float l = length(p);
                    travel += abs(l - last);
                    last = l;
                    seam = min(seam, min(abs(p.x), min(abs(p.y), abs(p.z))));
                }
                travel *= 0.032;
                float3 col = 0.5 + 0.5 * cos(6.2832 * (travel * float3(1.0, 1.07, 1.16) + float3(0.0, 0.33, 0.67) + t * 0.015));
                col *= saturate(travel * 1.5);
                col = pow(col, 2.2) * 2.4;
                col += float3(1.0, 0.6, 0.25) * exp(-seam * 22.0) * 0.9;
                col += float3(0.4, 0.8, 1.0) * exp(-seam * 90.0) * 0.8;
                return col * 0.62;
            }

            float3 dawn (float3 d, float t)
            {
                float h = d.y + 0.1;
                float3 horizon = float3(1.0, 0.50, 0.30), mid = float3(0.50, 0.18, 0.42), zenith = float3(0.02, 0.05, 0.20);
                float3 col = lerp(horizon, mid, smoothstep(-0.02, 0.28, h));
                col = lerp(col, zenith, smoothstep(0.14, 0.85, h));
                col = lerp(col, float3(0.07, 0.03, 0.06), smoothstep(0.0, -0.3, h));
                col += stars(d, 55.0, 0.8, 0.18, t) * smoothstep(0.25, 0.7, h) * 1.4;

                // Two suns.
                float3 sunA = normalize(float3(0.27, 0.0, 0.96)), sunB = normalize(float3(0.10, 0.06, 0.99));
                float a = dot(d, sunA), b = dot(d, sunB);
                col += float3(1.0, 0.82, 0.52) * (smoothstep(0.9983, 0.9990, a) * 3.0 + pow(saturate(a), 60.0) * 0.8);
                col += float3(1.0, 0.52, 0.30) * (smoothstep(0.9992, 0.9996, b) * 2.6 + pow(saturate(b), 80.0) * 0.6);

                // A flat layer of cloud, lit from below by the horizon.
                if (h > 0.01)
                {
                    float2 uv = d.xz / (h + 0.3) * 1.5 + float2(t * 0.008, 0.0);
                    float n = fbm(float3(uv * 2.0, 1.3));
                    float m = smoothstep(0.48, 0.74, n) * smoothstep(0.01, 0.18, h);
                    col = lerp(col, lerp(float3(0.95, 0.42, 0.34), float3(0.30, 0.13, 0.30), smoothstep(0.0, 0.6, h)), m * 0.75);
                }

                // A big ringed planet.
                float3 toward = normalize(float3(-0.2, 0.2, 0.96));
                float facing = dot(d, toward);
                if (facing > 0.5)
                {
                    float3 ex = normalize(cross(float3(0, 1, 0), toward));
                    float3 ey = cross(toward, ex);
                    float2 q = float2(dot(d, ex), dot(d, ey)) / facing / 0.11;
                    float inside = length(q);
                    float lit = 0.0;
                    if (inside < 1.0)
                    {
                        float z = sqrt(1.0 - inside * inside);
                        float3 n = float3(q, z);
                        lit = saturate(dot(n, normalize(float3(0.7, 0.3, 0.55))));
                        float bands = 0.5 + 0.5 * sin(q.y * 11.0 + fbm(n * 3.0) * 3.0);
                        float3 skin = lerp(float3(0.82, 0.58, 0.38), float3(0.42, 0.30, 0.46), bands);
                        float3 planet = skin * (0.05 + lit * 1.1) + float3(1.0, 0.55, 0.35) * pow(1.0 - z, 3.0) * lit * 0.9;
                        col = lerp(col, planet, smoothstep(1.0, 0.97, inside));
                    }
                    // The ring, tilted: hidden behind the planet on its far side.
                    float2 r = float2(q.x * 0.94 + q.y * 0.34, q.y * 0.94 - q.x * 0.34);
                    float ringR = length(float2(r.x, r.y / 0.27));
                    float ring = smoothstep(1.35, 1.4, ringR) * smoothstep(2.35, 2.28, ringR);
                    ring *= 1.0 - 0.85 * smoothstep(1.72, 1.76, ringR) * smoothstep(1.9, 1.86, ringR);
                    ring *= 0.75 + 0.25 * sin(ringR * 60.0);
                    if (!(r.y > 0.0 && inside < 1.0))
                        col = lerp(col, float3(0.95, 0.78, 0.58) * (0.35 + 0.8 * saturate(0.5 + 0.5 * dot(float2(0.7, 0.3), normalize(q + 0.001)))), ring * 0.9);
                }
                return col;
            }

            fixed4 frag (Varyings i) : SV_Target
            {
                float edge = _Open;
                float r = length(i.uv);
                float alpha = smoothstep(edge, edge - 0.012, r);
                if (alpha <= 0.0) discard;

                // The window is narrow, so the sky is magnified a little: it shows enough of it to read as a place.
                float3 d = normalize(i.direction);
                d = normalize(float3(d.xy * _Zoom, d.z));
                float t = _Clock;
                float3 col = 0.0;
                if (_Mix.x > 0.002) col += nebula(d, t) * _Mix.x;
                if (_Mix.y > 0.002) col += multiverse(d, t) * _Mix.y;
                if (_Mix.z > 0.002) col += dawn(d, t) * _Mix.z;
                col = 1.0 - exp(-col * 1.35);

                // Heat at the opening's edge.
                float hot = exp(-abs(r - edge + 0.012) * 42.0);
                col = col * lerp(1.0, 0.8, smoothstep(0.6, 1.0, r / max(edge, 0.01))) + _Rim.rgb * hot * 0.9;
                return fixed4(saturate(col), alpha);
            }
            ENDCG
        }
    }
}
