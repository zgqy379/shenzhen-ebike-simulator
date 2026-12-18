// 地面光斑贴花（fake light，需求 9.3）：加色径向渐变 quad，铺在路面/人行道上模拟路灯与店招溢光。
Shader "SZDQ/LightPool"
{
    Properties
    {
        _Color ("Tint", Color) = (1,0.85,0.6,1)
        _Intensity ("Intensity", Range(0,2)) = 0.5
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+40" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "LightPool"
            Tags { "LightMode"="UniversalForward" }
            ZWrite Off
            ZTest LEqual
            Blend One One
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4 _Color;
            float _Intensity;

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = input.uv;
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 d = input.uv * 2.0 - 1.0;
                float r = length(d);
                float fall = saturate(1.0 - r);
                fall = fall * fall * (3.0 - 2.0 * fall); // smoothstep 径向衰减
                half3 c = _Color.rgb * (_Intensity * fall);
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
}