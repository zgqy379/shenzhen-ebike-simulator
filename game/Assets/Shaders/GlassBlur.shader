Shader "Hidden/GlassBlur"
{
    Properties
    {
        _BlurDir ("Blur Direction (xy = uv step)", Vector) = (1,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        Pass
        {
            Name "GlassBlur"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float4 _BlurDir;

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 d = _BlurDir.xy;
                half4 c = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv) * 0.227027;
                c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + d * 1.384615) * 0.316216;
                c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - d * 1.384615) * 0.316216;
                c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + d * 3.230769) * 0.070270;
                c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - d * 3.230769) * 0.070270;
                return c;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
