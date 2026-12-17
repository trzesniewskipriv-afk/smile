// Used only by Tools > Smile Story > 2D Sprite Studio (SmileTo2DSprites.cs).
// Draws the 3D cast straight into a render texture with a fixed, soft "2D sprite" light rig,
// so the sprites look the same no matter which scene or HDRP settings are open.
Shader "Hidden/SmileStory/Capture2D"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Color ("Color", Color) = (1,1,1,1)
        _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal scale", Float) = 1
        _HasBump ("Has normal map", Float) = 0
        _MaskTex ("Mask (R metal, G AO, A smooth)", 2D) = "white" {}
        _HasMask ("Has mask", Float) = 0
        _MetalRemap ("Metal remap", Vector) = (0,1,0,0)
        _AORemap ("AO remap", Vector) = (0,1,0,0)
        _SmoothRemap ("Smooth remap", Vector) = (0,1,0,0)
        _Metallic ("Metallic", Float) = 0
        _Smoothness ("Smoothness", Float) = 0.4
        _EmissionTex ("Emission", 2D) = "white" {}
        _EmissionColor ("Emission color", Color) = (0,0,0,0)
        _Cutoff ("Cutoff (-1 = off)", Float) = -1
        _Blend01 ("Output alpha (0 opaque, 1 blended)", Float) = 0
        _Cull ("Cull", Float) = 2
        _ZTest ("ZTest", Float) = 4
        _ZWrite ("ZWrite", Float) = 1
        _SrcBlend ("Src blend", Float) = 1
        _DstBlend ("Dst blend", Float) = 0
        _FaceSign ("Face sign", Float) = 1
        _Mode ("Flat mode", Float) = 0
        _SS ("Supersample", Float) = 4
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" }

        // Pass 0: lit surface
        Pass
        {
            Cull [_Cull]
            ZTest [_ZTest]
            ZWrite [_ZWrite]
            Blend [_SrcBlend] [_DstBlend]

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            sampler2D _MainTex; float4 _MainTex_ST;
            sampler2D _BumpMap; sampler2D _MaskTex; sampler2D _EmissionTex;
            float4 _Color; float _BumpScale; float _HasBump; float _HasMask;
            float4 _MetalRemap; float4 _AORemap; float4 _SmoothRemap;
            float _Metallic; float _Smoothness; float4 _EmissionColor;
            float _Cutoff; float _Blend01; float _FaceSign;

            // light rig, world space (the capture camera looks along +Z)
            float4 _S2D_KeyDir, _S2D_KeyCol, _S2D_FillDir, _S2D_FillCol, _S2D_RimDir, _S2D_RimCol, _S2D_Sky, _S2D_Ground;
            float4 _S2D_Params; // x toon, y rim power, z spec strength, w saturation

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 n : TEXCOORD1;
                float3 t : TEXCOORD2;
                float3 b : TEXCOORD3;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.n = UnityObjectToWorldNormal(v.normal);
                o.t = UnityObjectToWorldDir(v.tangent.xyz);
                o.b = cross(o.n, o.t) * (v.tangent.w < 0 ? -1.0 : 1.0);
                return o;
            }

            float3 Shoulder (float3 c)
            {
                float3 soft = 0.8 + 0.2 * (1.0 - exp(-(c - 0.8) * 5.0));
                return lerp(c, soft, step(0.8, c));
            }

            float4 frag (v2f i, float facing : VFACE) : SV_Target
            {
                float4 baseCol = tex2D(_MainTex, i.uv) * _Color;
                float alpha = saturate(baseCol.a);
                if (_Cutoff >= 0) clip(alpha - _Cutoff);

                float3 n = normalize(i.n);
                float tl = dot(i.t, i.t);
                if (_HasBump > 0.5 && tl > 1e-8)
                {
                    float3 tn = UnpackNormal(tex2D(_BumpMap, i.uv));
                    tn.xy *= _BumpScale;
                    float3 t = normalize(i.t);
                    float3 b = normalize(i.b);
                    float3x3 tbn = float3x3(t, b, n);
                    n = normalize(mul(tn, tbn));
                }
                if (facing * _FaceSign < 0) n = -n;

                float3 V = float3(0, 0, -1);
                float3 albedo = baseCol.rgb;
                float metal = _Metallic, ao = 1, smooth = _Smoothness;
                if (_HasMask > 0.5)
                {
                    float4 m = tex2D(_MaskTex, i.uv);
                    metal = lerp(_MetalRemap.x, _MetalRemap.y, m.r);
                    ao = lerp(_AORemap.x, _AORemap.y, m.g);
                    smooth = lerp(_SmoothRemap.x, _SmoothRemap.y, m.a);
                }
                metal = saturate(metal); ao = saturate(ao); smooth = saturate(smooth);

                float toon = _S2D_Params.x;
                float kd = saturate((dot(n, _S2D_KeyDir.xyz) + 0.25) / 1.25);
                kd = lerp(kd, smoothstep(0.30, 0.40, kd) * 0.85 + 0.15, toon);
                float fd = saturate((dot(n, _S2D_FillDir.xyz) + 0.5) / 1.5);
                float3 amb = lerp(_S2D_Ground.rgb, _S2D_Sky.rgb, n.y * 0.5 + 0.5);

                float3 diffuse = albedo * (1.0 - metal * 0.85);
                float3 light = amb * lerp(1.0, ao, 0.85)
                             + _S2D_KeyCol.rgb * kd * lerp(1.0, ao, 0.35)
                             + _S2D_FillCol.rgb * fd;
                float3 col = diffuse * light;

                // key light highlight
                float3 h = normalize(_S2D_KeyDir.xyz + V);
                float specPow = exp2(1.0 + smooth * 9.0);
                float3 specCol = lerp(float3(0.04, 0.04, 0.04), albedo, metal);
                float spec = pow(saturate(dot(n, h)), specPow) * (specPow + 8.0) / 25.0 * smooth * smooth;
                col += specCol * spec * _S2D_KeyCol.rgb * _S2D_Params.z;

                // simple sky/ground reflection so metal parts (robots) still read as metal
                float3 r = reflect(-V, n);
                float3 env = lerp(_S2D_Ground.rgb * 0.8, _S2D_Sky.rgb * 1.6, saturate(r.y * 0.5 + 0.5));
                col += env * specCol * metal * (0.35 + 0.65 * smooth) * ao;

                // rim light for a clean silhouette
                float rim = pow(1.0 - saturate(dot(n, V)), _S2D_Params.y) * saturate(dot(n, _S2D_RimDir.xyz) * 0.6 + 0.4);
                col += _S2D_RimCol.rgb * rim * (0.45 + 0.55 * albedo);

                col += tex2D(_EmissionTex, i.uv).rgb * _EmissionColor.rgb;

                col = Shoulder(max(col, 0));
                float lum = dot(col, float3(0.2126, 0.7152, 0.0722));
                col = max(lerp(lum.xxx, col, _S2D_Params.w), 0);

                float outA = lerp(1.0, alpha, _Blend01);
                return float4(col * outA, outA);
            }
            ENDCG
        }

        // Pass 1: flat colour / facing test (calibration)
        Pass
        {
            Cull [_Cull]
            ZTest [_ZTest]
            ZWrite [_ZWrite]
            Blend One Zero

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            float4 _Color; float _Mode;

            struct v2f { float4 pos : SV_POSITION; };

            v2f vert (float4 vertex : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                return o;
            }

            float4 frag (v2f i, float facing : VFACE) : SV_Target
            {
                if (_Mode > 0.5) return facing > 0 ? float4(1, 0, 0, 1) : float4(0, 1, 0, 1);
                return float4(_Color.rgb * _Color.a, _Color.a);
            }
            ENDCG
        }

        // Pass 2: box downsample (supersampling resolve), premultiplied alpha
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            Blend One Zero

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            sampler2D _MainTex; float4 _MainTex_TexelSize; float _SS;

            float4 frag (v2f_img i) : SV_Target
            {
                int ss = (int)round(_SS);
                float2 texel = _MainTex_TexelSize.xy;
                float2 uv0 = i.uv - texel * (ss * 0.5 - 0.5);
                float4 sum = 0;
                [loop] for (int y = 0; y < ss; y++)
                {
                    [loop] for (int x = 0; x < ss; x++)
                        sum += tex2Dlod(_MainTex, float4(uv0 + texel * float2(x, y), 0, 0));
                }
                return sum / (float)(ss * ss);
            }
            ENDCG
        }
    }
    Fallback Off
}
