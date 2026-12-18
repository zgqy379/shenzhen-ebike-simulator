// 湿路平面反射叠加层（W2）：透明 quad 采样平面反射 RT，菲涅尔+水洼遮罩调制。
// 不改 URP/Lit 本体：反射以叠加层合成，反射 pass 由 PlanarReflectionFeature 提供。
Shader "SZDQ/WetRoadOverlay"
{
    Properties
    {
        _Wetness ("Wetness", Range(0,1)) = 0.62
        _ReflStrength ("Reflection Strength", Range(0,1)) = 1.0
        _PuddleScale ("Puddle Scale", Float) = 0.35
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+50" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "WetRoadOverlay"
            Tags { "LightMode"="UniversalForward" }
            ZWrite Off
            ZTest LEqual
            // 预乘 alpha：frag 输出 (refl*a, a)，故用 One OneMinusSrcAlpha（SrcAlpha 会二次乘 a）
            Blend One OneMinusSrcAlpha
            Cull Off // 叠加层双面：避免 quad 绕序/旋转导致正面朝下被剔除

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_SZDQPlanarReflection); SAMPLER(sampler_SZDQPlanarReflection);
            float4x4 _SZDQReflVP;
            float _Wetness;
            float _ReflStrength;
            float _PuddleScale;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 reflUV : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs vpi = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = vpi.positionCS;
                o.positionWS = vpi.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.reflUV = mul(_SZDQReflVP, float4(vpi.positionWS, 1.0));
                return o;
            }

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i), b = hash21(i + float2(1, 0));
                float c = hash21(i + float2(0, 1)), d = hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uv = input.reflUV.xy / max(input.reflUV.w, 1e-4) * 0.5 + 0.5;
                // 镜像相机的 clip 空间与 RT 纹理坐标同向，不做额外 v 翻转
                if (uv.x < 0.001 || uv.x > 0.999 || uv.y < 0.001 || uv.y > 0.999)
                    return half4(0, 0, 0, 0);
                half3 refl = SAMPLE_TEXTURE2D(_SZDQPlanarReflection, sampler_SZDQPlanarReflection, uv).rgb;

                float3 viewDir = normalize(GetCameraPositionWS() - input.positionWS);
                float fres = pow(1.0 - saturate(dot(viewDir, normalize(input.normalWS))), 3.0);
                float puddle = smoothstep(0.42, 0.72, vnoise(input.positionWS.xz * _PuddleScale));
                float mask = saturate(_Wetness * (0.35 + 0.65 * puddle) * (0.35 + 0.65 * fres));
                float a = mask * _ReflStrength;
                return half4(refl * a, a);
            }
            ENDHLSL
        }
    }
}