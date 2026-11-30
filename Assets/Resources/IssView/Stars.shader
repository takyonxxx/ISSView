// Sky: a large sphere seen from inside, textured with a real all-sky image (NASA SVS "Deep Star Maps 2020": the stars
// of the Hipparcos, Tycho-2 and Gaia catalogues plus the Milky Way, in right ascension / declination). The sphere is
// tied to the inertial axes, so the sky drifts as you move along the orbit.
Shader "IssView/Stars"
{
    Properties
    {
        _MainTex ("Sky map", 2D) = "black" {}
        _Brightness ("Brightness", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Opaque" }
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Brightness;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata_base i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(i.vertex);
                o.uv = i.texcoord.xy;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return fixed4(tex2D(_MainTex, i.uv).rgb * _Brightness, 1);
            }
            ENDCG
        }
    }
    FallBack Off
}
