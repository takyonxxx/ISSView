// Atmosphere limb: a shell around the Earth. For every pixel the height at which the view ray passes the Earth is
// worked out, and the glow falls off with that height the way the real limb does: a thin, almost white-blue line right
// on the horizon that fades through blue into black within a few tens of kilometres. On the night side (real lighting
// only) a faint green airglow band at about 90 km remains. Pixels in front of the Earth's disc add nothing; the haze
// over the ground is done by the Earth shader. The inside of the shell is drawn (front faces culled), so it also works
// when you fly down into the atmosphere; low down the sky itself turns blue. Additive, no depth test. Supports
// single-pass instanced stereo.
Shader "IssView/Atmosphere"
{
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Background+200" "RenderType" = "Transparent" }
        Pass
        {
            Blend One One
            ZWrite Off
            ZTest Always
            Cull Front
            // Not over the relief: the Earth tiles mark their pixels in the stencil buffer (with their zoom, 3 or
            // more), and the sky is only drawn where there is no tile. Without this a mountain that stands above
            // the horizon is painted over with sky, because its view ray passes above the smooth sphere this
            // shader reckons with.
            Stencil
            {
                Ref 0
                Comp Equal
            }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;
            float4 _IssSunDir;
            float4 _IssEarthCentre;
            float _IssAlwaysDay;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wpos : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata_base i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(i.vertex);
                o.wpos = mul(unity_ObjectToWorld, i.vertex).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                const float R = 6371.0;                         // 1 unit = 1 km
                float3 ro = _WorldSpaceCameraPos;
                float3 rd = normalize(i.wpos - ro);
                float3 oc = _IssEarthCentre.xyz - ro;
                float tca = dot(oc, rd);
                float3 p = ro + rd * tca;                       // point of the ray closest to the Earth's centre
                float h = length(p - _IssEarthCentre.xyz) - R;  // height of that point above the ground (km)
                float hc = length(oc) - R;                      // your own height
                if (tca > 0.0 && h < 0.0) return fixed4(0, 0, 0, 1);    // the ray hits the ground
                // Looking away from the Earth the ray only gets higher: its lowest point is where you are.
                if (tca <= 0.0) { h = hc; p = ro; }

                float3 n = normalize(p - _IssEarthCentre.xyz);
                float day = max(smoothstep(-0.20, 0.10, dot(n, _IssSunDir.xyz)), _IssAlwaysDay);
                // Day: a bright thin line on the horizon, then a wider, darker blue.
                float3 glow = float3(0.72, 0.88, 1.00) * exp(-h / 6.0) * 1.05
                            + float3(0.16, 0.42, 1.00) * exp(-h / 22.0) * 0.55
                            + float3(0.05, 0.12, 0.45) * exp(-h / 60.0) * 0.25;
                // Night: faint blue at the ground and the green airglow layer.
                float band = (h - 92.0) / 13.0;
                float3 night = float3(0.10, 0.18, 0.40) * exp(-h / 9.0) * 0.20
                             + float3(0.30, 0.55, 0.16) * exp(-band * band) * 0.30;
                // Inside the lower atmosphere the whole sky is blue, brighter towards the horizon.
                float low = saturate(1.0 - hc / 55.0);
                float up = saturate(dot(rd, normalize(-oc)));
                // The limb glow is replaced by it on the way down, otherwise the two add up to white.
                float3 sky = lerp(float3(0.60, 0.76, 0.96), float3(0.16, 0.36, 0.80), sqrt(up));
                glow = lerp(glow, sky, low * low);
                return fixed4((glow * day + night * (1.0 - day)) * _Color.rgb, 1);
            }
            ENDCG
        }
    }
    FallBack Off
}
