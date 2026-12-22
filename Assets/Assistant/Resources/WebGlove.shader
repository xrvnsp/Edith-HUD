Shader "SuryaMR/WebGlove"
{
    Properties
    {
        _Fabric ("Crimson alloy", Color) = (0.86,0.055,0.085,1)
        _Panel ("Wrist panels", Color) = (0.06,0.09,0.24,1)
        _Gold ("Alloy", Color) = (1,0.68,0.19,1)
        _Power ("Charge", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float4 _Fabric, _Panel, _Gold;
            float _Power;
            struct InputVertex
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 pattern : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct OutputVertex
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 world : TEXCOORD1;
                float2 pattern : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            OutputVertex vert(InputVertex v)
            {
                OutputVertex o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.pattern = v.pattern * 1000;
                return o;
            }

            // A fixed horizon and long softboxes reflect across the moving knuckles.
            float3 studio(float3 r)
            {
                float sky = smoothstep(-0.18,0.32,r.y);
                float3 room = lerp(float3(0.24,0.16,0.12),float3(0.68,0.77,0.94),sky);
                float strip = abs(dot(r,normalize(float3(0.76,0.60,-0.24))) - 0.15);
                float key = 1-smoothstep(0.025,0.38,strip);
                float edge = 1-smoothstep(0.01,0.21,abs(r.y+0.42));
                float fill = pow(saturate(dot(r,normalize(float3(-0.6,0.35,-0.72)))),7);
                return room + key*float3(0.59,0.55,0.51) + edge*float3(0.29,0.34,0.43) + 0.48*fill;
            }

            fixed4 frag(OutputVertex i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n = normalize(i.normal);
                float3 view = normalize(UnityWorldSpaceViewDir(i.world));
                float rim = pow(1 - saturate(abs(dot(view,n))), 3);
                float2 p = i.pattern;
                float panel = p.y - 9 - abs(p.x)*0.55;
                float3 base = lerp(_Panel.rgb,_Fabric.rgb,smoothstep(-1,1,panel));

                // Scalloped bands converge at a knot on the back of the glove.
                float2 q = p - float2(-3,53);
                float r = length(q);
                float a = atan2(q.y,q.x+0.0001);
                float spokes = abs(sin(6*a))*r/6;
                float bands = abs(frac((r + min(1.65,r*0.052)*cos(12*a))/14 + 0.5)-0.5)*14;
                float ribs = abs(frac((p.x+0.16*p.y)/12 + 0.5)-0.5)*12;
                float d = min(bands,lerp(spokes,ribs,smoothstep(40,62,p.y-53)));
                float aa = clamp(fwidth(d)*0.6,0.18,1.4);
                float seam = 1-smoothstep(0.95-aa,0.95+aa,d);
                float thread = 1-smoothstep(0.22-aa,0.22+aa,d);
                float rail = abs(abs(q.x) - (7 + 0.48*abs(q.y)));
                float edging = min(abs(panel), min(abs(p.y+6), rail + max(0,p.y-96)));
                float metal = 1-smoothstep(1.35,2.4,edging);

                // Perturb the reflection at the rolled edges of the gold inlay.
                float height = 0.00041*(1-smoothstep(0.6,2.5,edging)) - 0.00010*seam;
                float3 dx = ddx(i.world), dy = ddy(i.world);
                float3 u = cross(dy,n), v = cross(n,dx);
                float det = dot(dx,u);
                float3 slope = ddx(height)*u + ddy(height)*v;
                n = normalize(n - sign(det)*slope/max(abs(det),1e-9));
                float3 refl = reflect(-view,n);
                float3 env = studio(refl);
                float glint = pow(saturate(dot(refl,normalize(float3(0.38,0.48,-0.79)))),21);
                float3 gold = _Gold.rgb*(0.39+0.56*env)+0.15*glint;
                // A satin finish keeps the crimson visible under broad highlights.
                float diffuse = 0.38 + 0.25*abs(dot(n,normalize(float3(-0.35,0.68,-0.64))));
                float3 c = base*(diffuse+0.35*env) + 0.13*max(env-0.72,0) + 0.13*glint;
                c = c*(1-0.92*seam) + gold*thread*0.33;
                c = lerp(c,gold,metal);
                float core = abs(length(q*float2(1.2,0.85))-7);
                float channel = min(abs(p.y),min(core,abs(rail-3.3)+max(0,p.y-92)));
                float heat = 0.40 + 0.07*sin(_Time.y*3) + 0.68*_Power;
                float halo = exp2(-0.48*channel);
                float3 current = float3(0.09,0.64,1);
                c += heat*(current*halo + float3(0.58,0.8,1)*(1-smoothstep(0.25,1.05,channel)));
                c += _Power * (0.22*current + 0.8*gold*exp2(-0.42*edging));
                c += (0.08+0.14*env)*rim;
                c /= 1+max(c-0.86,0)*0.80;
                return fixed4(c,1);
            }
            ENDCG
        }
    }
}
