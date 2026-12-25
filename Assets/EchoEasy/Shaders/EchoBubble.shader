Shader "EchoEasy/Bubble"
{
    Properties
    {
        _MainTex ("Three lines, the far one on top", 2D) = "white" {}
        _Lift ("Height above the head bone", Float) = 0.5
        _Middle ("Closer than this: second line (metres)", Float) = 4
        _Near ("Closer than this: third line (metres)", Float) = 1.5
        _Far ("Further than this: nothing (metres)", Float) = 15
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+20" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" "VRCFallback" = "Hidden" }
        Pass
        {
            ZTest LEqual ZWrite Off Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Lift, _Middle, _Near, _Far;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                #if defined(USING_STEREO_MATRICES)
                float3 viewer = (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
                #else
                float3 viewer = _WorldSpaceCameraPos;
                #endif
                float3 at = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                float size = length(mul((float3x3)unity_ObjectToWorld, float3(0, 1, 0)));
                float away = distance(viewer, at);
                float3 to = viewer - at;
                to.y = 0;
                to = dot(to, to) > 0.0001 ? normalize(to) : float3(0, 0, 1);
                float3 right = cross(to, float3(0, 1, 0));
                float3 p = at + (right * v.vertex.x + float3(0, 1, 0) * (v.vertex.y + _Lift)) * size;
                o.pos = away > _Far ? float4(2, 2, 2, 1) : UnityWorldToClipPos(p);
                float row = away < _Near ? 0 : away < _Middle ? 1 : 2;
                o.uv = float2(v.uv.x, (v.uv.y + row) / 3);
                return o;
            }
            fixed4 frag (v2f i) : SV_Target { return tex2D(_MainTex, i.uv); }
            ENDCG
        }
    }
}
