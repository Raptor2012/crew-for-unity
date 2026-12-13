// The line around what an agent is working on. Everything is drawn once into a multisampled mask,
// then one pass over just that part of the screen finds the edge.
Shader "Hidden/Crew/Outline"
{
    HLSLINCLUDE
    #pragma target 3.5
    #include "UnityCG.cginc"
    float4x4 _CrewVP;
    float4 _CrewTint;   // rgb, strength
    float4 _CrewRise;   // bottom, 1/height, how far up it has been drawn
    float4 _CrewSize;   // 1/width, 1/height, line width in pixels, depth to test against
    float4 _CrewRect;   // the part of the screen that has anything in it
    float4 _CrewStep;

    float4 Quad(uint id)
    {
        float2 c = float2(id == 1 || id == 2 || id == 4, id == 2 || id == 4 || id == 5);
        return float4(lerp(_CrewRect.xy, _CrewRect.zw, c), 0, 1);
    }
    float4 ToClip(float2 uv)
    {
        float4 p = float4(uv * 2 - 1, 0.5, 1);
        #if UNITY_UV_STARTS_AT_TOP
        p.y = -p.y;
        #endif
        return p;
    }
    ENDHLSL

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass // 0: what is being worked on
        {
            Blend One One
            BlendOp Max
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ SPRITE CUTOUT
            UNITY_DECLARE_DEPTH_TEXTURE(_CrewDepth);
            sampler2D _MainTex, _CrewTex;
            float4 _CrewTex_ST;
            float _CrewCut;
            struct v2f { float4 pos : SV_POSITION; float3 at : TEXCOORD0; };
            v2f vert(float4 v : POSITION, float2 uv : TEXCOORD0)
            {
                v2f o;
                float4 w = mul(unity_ObjectToWorld, float4(v.xyz, 1));
                o.pos = mul(_CrewVP, w);
                o.at = float3(uv, w.y);
                return o;
            }
            float Eye(float z)
            {
                #if UNITY_REVERSED_Z
                float flat01 = 1 - z;
                #else
                float flat01 = z;
                #endif
                return unity_OrthoParams.w > 0 ? lerp(_ProjectionParams.y, _ProjectionParams.z, flat01) : LinearEyeDepth(z);
            }
            float4 frag(v2f i) : SV_Target
            {
                #ifdef SPRITE
                clip(tex2D(_MainTex, i.at.xy).a - 0.1);
                #elif defined(CUTOUT)
                clip(tex2D(_CrewTex, i.at.xy * _CrewTex_ST.xy + _CrewTex_ST.zw).a - _CrewCut);
                #endif
                float show = _CrewTint.a;
                if (_CrewSize.w > 0)
                {
                    float there = Eye(SAMPLE_DEPTH_TEXTURE_LOD(_CrewDepth, float4(i.pos.xy * _CrewSize.xy, 0, 0)));
                    if (Eye(i.pos.z) > there * 1.006 + 0.03) show *= 0.22;   // behind something
                }
                float up = saturate((i.at.z - _CrewRise.x) * _CrewRise.y);
                show *= saturate((_CrewRise.z - up) * 12);
                return float4(_CrewTint.rgb * show, 1);
            }
            ENDHLSL
        }

        Pass // 1: soften, for the fade inside the edge
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ SECOND
            #ifdef SECOND
            #define CHANNEL r
            #else
            #define CHANNEL a
            #endif
            sampler2D _CrewFrom;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(uint id : SV_VertexID) { v2f o; o.uv = Quad(id).xy; o.pos = ToClip(o.uv); return o; }
            float frag(v2f i) : SV_Target
            {
                const float w[4] = { 0.2042, 0.1802, 0.1238, 0.0662 };
                float a = tex2Dlod(_CrewFrom, float4(i.uv, 0, 0)).CHANNEL * w[0];
                for (int k = 1; k < 4; k++)
                    a += (tex2Dlod(_CrewFrom, float4(i.uv + _CrewStep.xy * k * 1.4, 0, 0)).CHANNEL + tex2Dlod(_CrewFrom, float4(i.uv - _CrewStep.xy * k * 1.4, 0, 0)).CHANNEL) * w[k];
                return a * 1.061;
            }
            ENDHLSL
        }

        Pass // 2: the line
        {
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            sampler2D _CrewMask, _CrewSoft;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(uint id : SV_VertexID) { v2f o; o.uv = Quad(id).xy; o.pos = ToClip(o.uv); return o; }
            float4 frag(v2f i) : SV_Target
            {
                // Nearly all of the screen is nowhere near an edge, and stops here.
                float soft = tex2Dlod(_CrewSoft, float4(i.uv, 0, 0)).r;
                if (soft < 0.004) return 0;
                float4 here = tex2Dlod(_CrewMask, float4(i.uv, 0, 0));
                float4 near = here;
                float wide = 0;
                [branch] if (here.a < 1) for (int k = 0; k < 16; k++)
                {
                    float2 d; sincos(k * 0.39269908, d.y, d.x);
                    d *= _CrewSize.xy * _CrewSize.z;
                    near = max(near, tex2Dlod(_CrewMask, float4(i.uv + d, 0, 0)));
                    near = max(near, tex2Dlod(_CrewMask, float4(i.uv + d * 0.5, 0, 0)));
                    wide = max(wide, tex2Dlod(_CrewMask, float4(i.uv + d * 1.75, 0, 0)).a);
                }
                float power = max(near.r, max(near.g, near.b));
                float3 hue = near.rgb / max(power, 0.004);
                // Not around every gap between leaves, only around the whole.
                float edge = near.a * (1 - here.a) * smoothstep(0.78, 0.52, soft);

                // A hair of shadow outside the line keeps it readable on bright ground.
                float shadow = max(wide, near.a) * (1 - here.a) * 0.4 * power;
                float lineA = edge * power;

                float inside = max(here.r, max(here.g, here.b));
                float rim = saturate(2 - 2 * soft);
                float fill = here.a * inside * (0.04 + 0.34 * rim * rim);
                float3 rimHue = here.rgb / max(inside, 0.004);

                float4 o = float4(0, 0, 0, shadow);
                o = o * (1 - lineA) + float4(lerp(hue, 1, 0.08), 1) * lineA;
                o = o * (1 - fill) + float4(rimHue, 1) * fill;
                return o;
            }
            ENDHLSL
        }
    }
}
