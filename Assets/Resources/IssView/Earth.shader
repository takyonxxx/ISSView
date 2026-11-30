// Earth tiles: satellite imagery, the day / night terminator and a blue atmospheric haze towards the limb.
// Does not write or test depth: tiles are drawn in order of level of detail (coarse first) and back faces are culled,
// so nothing beyond the horizon is drawn. Sun direction, Earth centre and the always-day switch come from script:
// _IssSunDir, _IssEarthCentre, _IssAlwaysDay.
// Supports single-pass instanced stereo (Quest).
Shader "IssView/Earth"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Colour", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Background+100" "RenderType" = "Opaque" }
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float4 _IssSunDir;
            float4 _IssEarthCentre;
            float _IssAlwaysDay;        // 1 = the whole globe is lit (no night side), 0 = real day / night

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 wpos : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata_base i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(i.vertex);
                o.uv = TRANSFORM_TEX(i.texcoord, _MainTex);
                o.wpos = mul(unity_ObjectToWorld, i.vertex).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.wpos - _IssEarthCentre.xyz);
                float3 v = normalize(_WorldSpaceCameraPos - i.wpos);
                float ndl = dot(n, _IssSunDir.xyz);
                float day = max(smoothstep(-0.10, 0.14, ndl), _IssAlwaysDay);
                ndl = lerp(ndl, 1.0, _IssAlwaysDay);
                float3 c = tex2D(_MainTex, i.uv).rgb * _Color.rgb;
                float3 col = c * (0.55 + 0.45 * saturate(ndl)) * day * 1.15 + (c * 0.025 + float3(0.0, 0.002, 0.007)) * (1.0 - day);
                // Air between you and the ground: a slight blue-grey veil that grows with the slant of the view, and a
                // pale, almost white-blue haze right at the limb (it meets the glow drawn by the atmosphere shell).
                float slant = 1.0 - saturate(dot(n, v));
                float lit = 0.10 + 0.90 * day;
                // The veil also needs air to look through: ground that is close (you are flying low) stays clear, and
                // only what is a few hundred kilometres away, towards the horizon, fades. From orbit everything is
                // further than that, so nothing changes there.
                float air = smoothstep(20.0, 320.0, distance(_WorldSpaceCameraPos, i.wpos));
                col = lerp(col, float3(0.50, 0.63, 0.86) * lit, slant * slant * 0.38 * air);
                col = lerp(col, float3(0.70, 0.86, 1.00) * lit, pow(slant, 6.0) * 0.90 * air);
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
    FallBack Off
}
