// Google's Photorealistic 3D Tiles (drawn by Cesium for Unity, see GoogleTiles.cs), with the scene's own lighting:
// the photographs as they are in the "always day" lighting, the real day / night terminator otherwise, and the same
// blue-grey veil of air towards the horizon as on the scene's own Earth tiles (see Earth.shader).
// Takes the place of Cesium's unlit tileset shader and reads the same material properties (Cesium sets them on every
// tile): the picture, its scale / offset / rotation and a colour factor; the picture is multiplied by the vertex
// colour. Raster overlays and clipping are not used by these tiles and are left out.
// Sun direction, Earth centre and the always-day switch come from script: _IssSunDir, _IssEarthCentre, _IssAlwaysDay.
// Supports single-pass instanced stereo (Quest).
Shader "IssView/GoogleTile"
{
    Properties
    {
        _baseColorTexture ("Picture", 2D) = "white" {}
        _baseColorTexture_ST ("Picture scale and offset", Vector) = (1, 1, 0, 0)
        _baseColorTextureRotation ("Picture rotation (sine, cosine)", Vector) = (0, 1, 0, 0)
        _baseColorTextureCoordinateIndex ("Picture texture coordinate set", Float) = 0
        _baseColorFactor ("Colour factor", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _baseColorTexture;
            float4 _baseColorTexture_ST;
            float4 _baseColorTextureRotation;
            float _baseColorTextureCoordinateIndex;
            float4 _baseColorFactor;
            float4 _IssSunDir;
            float4 _IssEarthCentre;
            float _IssAlwaysDay;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv0 : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 wpos : TEXCOORD1;
                float4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(i.vertex);
                o.wpos = mul(unity_ObjectToWorld, i.vertex).xyz;
                // The same transformation as Cesium's own shader: scale, rotate, offset.
                float2 uv = (_baseColorTextureCoordinateIndex > 0.5 ? i.uv1 : i.uv0) * _baseColorTexture_ST.xy;
                float s = _baseColorTextureRotation.x, c = _baseColorTextureRotation.y;
                o.uv = float2(uv.x * c + uv.y * s, uv.y * c - uv.x * s) + _baseColorTexture_ST.zw;
                o.color = i.color * _baseColorFactor;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 c = tex2D(_baseColorTexture, i.uv).rgb * i.color.rgb;
                float3 n = normalize(i.wpos - _IssEarthCentre.xyz);
                float3 v = normalize(_WorldSpaceCameraPos - i.wpos);
                float ndl = dot(n, _IssSunDir.xyz);
                float day = max(smoothstep(-0.10, 0.14, ndl), _IssAlwaysDay);
                ndl = lerp(ndl, 1.0, _IssAlwaysDay);
                // The photographs already carry their own light and shade: full strength by day.
                float3 col = c * (0.60 + 0.40 * saturate(ndl)) * day + (c * 0.025 + float3(0.0, 0.002, 0.007)) * (1.0 - day);
                // Air between you and the ground (as in Earth.shader).
                float slant = 1.0 - saturate(dot(n, v));
                float lit = 0.10 + 0.90 * day;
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
