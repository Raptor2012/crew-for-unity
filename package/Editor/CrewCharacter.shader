Shader "Hidden/Crew/Character"
{
    Properties { [NoScaleOffset] _CrewLooks ("Portrait surfaces", 2D) = "white" {} }
    SubShader
    {
        HLSLINCLUDE
        #include "UnityCG.cginc"
        float4 _CrewTint, _CrewMotion;
        // Colours here are the ones to see. A linear project wants them decoded.
        float4 show(float3 c, float a)
        {
            #ifndef UNITY_COLORSPACE_GAMMA
            c = GammaToLinearSpace(saturate(c));
            #endif
            return float4(c, a);
        }
        float circle(float2 uv) { return length(uv - float2(.5,.458)); }
        ENDHLSL
        Pass
        {
            Cull Back ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            float4x4 _CrewBones[32];
            float2 _CrewLook;
            sampler2D _CrewLooks;
            struct Varying { float4 pos : SV_POSITION; float3 norm : TEXCOORD0; float shade : TEXCOORD1; float2 uv : TEXCOORD2; };
            Varying vert(float4 p : POSITION, float3 n : NORMAL, float4 indices : TEXCOORD1, float4 weights : TEXCOORD2, float4 color : COLOR)
            {
                int4 b = int4(indices);
                float4x4 skin = _CrewBones[b.x]*weights.x + _CrewBones[b.y]*weights.y + _CrewBones[b.z]*weights.z + _CrewBones[b.w]*weights.w;
                Varying o;
                o.norm = mul((float3x3)UNITY_MATRIX_V,mul((float3x3)skin,n));
                o.shade = color.r;
                o.pos = mul(UNITY_MATRIX_VP,float4(mul(skin,p).xyz,1));
                o.uv = .5 + .5 * o.pos.xy/o.pos.w;
                #if UNITY_UV_STARTS_AT_TOP
                o.uv.y = 1 - o.uv.y;
                #endif
                return o;
            }
            float4 frag(Varying i) : SV_Target
            {
                // The shoulders sit inside the lower rim. The crown is free above it.
                if (i.uv.y < .458) clip(.413 - circle(i.uv));
                // A photo of a ball of this material knows every light in the portrait studio.
                float2 at=(_CrewLook+.5+float2(1,-1)*normalize(i.norm).xy*.46)/float2(6,3);
                float3 outColor=tex2Dlod(_CrewLooks,float4(at.x,1-at.y,0,0)).rgb;
                float3 n = normalize(i.norm);
                float edge = pow(1-saturate(abs(n.z)),3);
                outColor=pow(outColor,1.03) + edge * (.08 + .12*_CrewTint.rgb) * saturate(.65+n.y);
                outColor*=lerp(lerp(outColor*.45+.10,1,.25),1,smoothstep(.08,.72,i.shade));
                return show(outColor*1.08,1);
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            struct Varying { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            Varying vert(uint id : SV_VertexID)
            {
                Varying o;
                o.uv=float2((id << 1) & 2,id & 2);
                o.pos=float4(o.uv*2-1,0,1);
                #if UNITY_UV_STARTS_AT_TOP
                o.uv.y = 1 - o.uv.y;
                #endif
                return o;
            }
            float4 frag(Varying i) : SV_Target
            {
                float d=circle(i.uv);
                float alpha=saturate((.425-d)/fwidth(d)+.5);
                float rim=smoothstep(.407,.415,d);
                float3 c=lerp(_CrewTint.rgb*(.18+.18*saturate(1-d/.425))+.015,_CrewTint.rgb*.85+.045,rim);
                float gleam = saturate(dot(i.uv - .5,float2(-1.2,1.6)));
                c += gleam * lerp(.11,.38,rim) + _CrewTint.rgb*.09*saturate(1-d/.42);
                // A specular sweep while working and a breathing amber rim in the queue.
                float2 v = i.uv - float2(.5,.458);
                float phase = _CrewMotion.x * 3.141593;
                float shine = pow(saturate(dot(v,float2(sin(phase),cos(phase)))/.42),9);
                float pulse = .55 + .35*sin(phase);
                c += rim * shine * _CrewMotion.y * _CrewMotion.w * .72;
                c = lerp(c,float3(1,.72,.29),rim*pulse*_CrewMotion.z*_CrewMotion.w);
                return show(c,alpha);
            }
            ENDHLSL
        }
    }
}
