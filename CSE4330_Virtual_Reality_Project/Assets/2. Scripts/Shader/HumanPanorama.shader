
Shader "Hidden/HumanPanorama"
{
    Properties
    {
        _Cube ("Cubemap", Cube) = "" {}
        _HorizontalFOV ("Horizontal FOV", Float) = 200
        _VerticalFOV ("Vertical FOV", Float) = 135
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "Panorama"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURECUBE(_Cube);
            SAMPLER(sampler_Cube);

            float _HorizontalFOV;
            float _VerticalFOV;
            float4x4 _ViewRotation;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;

                output.positionCS = TransformObjectToHClip(
                    input.positionOS.xyz
                );

                output.uv = input.uv;

                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // Horizontal: -100 to +100 degrees
                float yaw = (input.uv.x - 0.5)
                    * radians(_HorizontalFOV);

                // Vertical: -75 to +60 degrees
                float pitch = (input.uv.y - 0.5)
                    * radians(_VerticalFOV)
                    - radians(7.5);

                float3 direction = float3(
                    sin(yaw) * cos(pitch),
                    sin(pitch),
                    cos(yaw) * cos(pitch)
                );

                float3 worldDirection = mul(
                    (float3x3)_ViewRotation,
                    direction
                );

                return SAMPLE_TEXTURECUBE(
                    _Cube,
                    sampler_Cube,
                    normalize(worldDirection)
                );
            }

            ENDHLSL
        }
    }

    FallBack Off
}
