// Earth tiles: satellite imagery, the day / night terminator and a blue atmospheric haze towards the limb.
// The tiles have real relief, so they are sorted with the depth buffer (only they use it; everything else in the scene
// is ordered by render queue). The depth written is logarithmic in the distance, which stays precise from 50 m to
// hundreds of thousands of km, whatever the camera's clip planes are. Several levels of detail lie on top of each
// other with slightly different heights; a coarser level is written a little further away than it is (more, the
// coarser it is compared with the finest level in use), so the finest tile present always wins. A coarse level never
// has to hide a finer one: the finer levels are the ones closer to you.
// The relief of two levels can differ by more than that push (a coarse level cuts off valleys and ridges), so the
// order is also enforced with the stencil buffer: the finest tiles are drawn first (render queue, set from script) and
// write their zoom; a tile is only drawn where nothing finer has been drawn. Tiles of the same zoom are sorted by depth.
// Sun direction, Earth centre, the always-day switch and the finest zoom come from script: _IssSunDir,
// _IssEarthCentre, _IssAlwaysDay, _IssFinestZoom.
// Supports single-pass instanced stereo (Quest).
Shader "IssView/Earth"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Colour", Color) = (1, 1, 1, 1)
        _Zoom ("Tile zoom", Float) = 3
        _MorphRadius ("Ground radius of this level (km)", Float) = 1000000
        _TileCentre ("Origin of the mesh from the Earth's centre (km)", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "Queue" = "Background+100" "RenderType" = "Opaque" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Back
            Stencil
            {
                Ref [_Zoom]
                Comp GEqual
                Pass Replace
            }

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
            float _IssFinestZoom;
            float _Zoom;
            float _MorphRadius;
            float4 _IssUpDir;           // the point below the viewer, as a direction in the Earth's own axes
            // A tile's vertices are measured from the tile's own centre, not from the centre of the Earth (6371 km
            // away, where a float only resolves half a metre: the ground would tremble when you are close to it).
            float4 _TileCentre;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 texcoord : TEXCOORD0;
                float2 texcoord1 : TEXCOORD1;   // x = how much higher the next coarser level's surface is here (km)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 wpos : TEXCOORD1;
                float dist : TEXCOORD2;     // distance along the view axis (km)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Towards the outer edge of its level a tile takes the shape of the next coarser level, so that the
                // two join without a step where this level ends (the tiles' own axes are the Earth's).
                float3 radial = normalize(i.vertex.xyz + _TileCentre.xyz);
                float ground = 6371.0 * length(radial - _IssUpDir.xyz);
                i.vertex.xyz += radial * (i.texcoord1.x * smoothstep(0.78 * _MorphRadius, 0.95 * _MorphRadius, ground));
                o.pos = UnityObjectToClipPos(i.vertex);
                o.uv = TRANSFORM_TEX(i.texcoord, _MainTex);
                o.wpos = mul(unity_ObjectToWorld, i.vertex).xyz;
                o.dist = o.pos.w;
                return o;
            }

            fixed4 frag(v2f i, out float depth : SV_Depth) : SV_Target
            {
                float push = min(60.0, 0.008 * exp2(max(0.0, _IssFinestZoom - _Zoom)));
                float d01 = saturate(log2(max(i.dist, 1e-4) * (1.0 + push) * 1000.0 + 1.0) / 33.3);    // 2^33.3 m = 1e7 km
                #if defined(UNITY_REVERSED_Z)
                depth = 1.0 - d01;
                #else
                depth = d01;
                #endif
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
