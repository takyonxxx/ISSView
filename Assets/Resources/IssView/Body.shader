// Moon: a sphere with the real surface map (NASA LRO colour mosaic), lit from the direction of the Sun, so its phase
// comes out right. Does not write depth; the Earth is drawn after it and therefore hides it when the Moon goes behind
// the Earth.
Shader "IssView/Body"
{
    Properties
    {
        _MainTex ("Surface map", 2D) = "white" {}
        _Color ("Colour", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Background+20" "RenderType" = "Opaque" }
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
            fixed4 _Color;
            float4 _IssSunDir;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 n : TEXCOORD0;
                float2 uv : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata_base i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(i.vertex);
                o.n = UnityObjectToWorldNormal(i.normal);
                o.uv = i.texcoord.xy;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // The lunar soil scatters light back towards the Sun, so the full Moon shows hardly any darkening
                // towards its edge: flatter than a plain cosine.
                float l = pow(saturate(dot(normalize(i.n), _IssSunDir.xyz)), 0.55);
                float3 c = tex2D(_MainTex, i.uv).rgb * _Color.rgb * 1.5;
                return fixed4(c * (0.012 + 0.988 * l), 1);
            }
            ENDCG
        }
    }
    FallBack Off
}
