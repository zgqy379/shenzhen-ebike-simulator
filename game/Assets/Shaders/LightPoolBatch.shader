Shader "SZDQ/LightPoolBatch"
{
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+40" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "LightPoolBatch"
            Tags { "LightMode"="UniversalForward" }
            ZWrite Off
            ZTest LEqual
            Blend One One
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 vcol : COLOR; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = input.uv;
                o.vcol = input.color; // rgb 已预乘 _Color.rgb * _Intensity
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 d = input.uv * 2.0 - 1.0;
                float r = length(d);
                float fall = saturate(1.0 - r);
                fall = fall * fall * (3.0 - 2.0 * fall);
                half3 c = input.vcol.rgb * fall;
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
}
