Shader "Unlit/RegionalTerrainErosion"
{
    Properties
    {
        _HeightTex ("Base Heightmap (R=Height, G=SmoothHeight)", 2D) = "gray" {}
        _BiomeTex ("Regional Albedo / Biome Color", 2D) = "white" {}
        _AuxTex ("Aux Data (R=RiverMask, G=Moisture, B=Snow, A=Temp)", 2D) = "black" {}

        _Is3DMode ("3D Relief Mode (0=Flat 2D, 1=3D Eroded)", Float) = 1.0
        _HeightScale ("Vertical Exaggeration", Range(0.2, 6.0)) = 2.2
        _SeaFloorScale ("Bathymetry Depth Scale", Range(0.1, 2.5)) = 0.65
        _MeshSize ("Terrain World Size", Float) = 24.0

        // Runevision "Fast & Gorgeous Erosion Filter" (Phacelle Noise + Stacked Fading) parameters
        _ErosionStrength ("Erosion Strength", Range(0.0, 1.2)) = 0.55
        _GullyScale ("Gully Scale", Range(3.0, 32.0)) = 11.0
        _ErosionDetail ("Erosion Detail (CombiMask Power)", Range(0.2, 3.0)) = 1.25
        _RidgeRounding ("Ridge / Crease Rounding", Range(0.0, 1.0)) = 0.25
        _SlopeThreshold ("Min Slope For Gullies", Range(0.02, 0.6)) = 0.14
        _GullyNormalization ("Phacelle Normalization", Range(0.0, 1.0)) = 0.72
        _SeedOffset ("World Seed UV Offset", Vector) = (0, 0, 0, 0)

        // Studio lighting & atmosphere
        _SunDir ("Sun Direction", Vector) = (0.55, 0.58, -0.60, 0)
        _WaterColorShallow ("Shallow Water Color", Color) = (0.14, 0.44, 0.56, 1.0)
        _WaterColorDeep ("Deep Water Color", Color) = (0.04, 0.14, 0.30, 1.0)
        _CliffColor ("Exposed Rock Color", Color) = (0.34, 0.32, 0.30, 1.0)
        _SnowColor ("Alpine Snow Color", Color) = (0.94, 0.96, 0.99, 1.0)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
            "RenderType" = "Opaque"
            "IgnoreProjector" = "True"
        }
        Cull Back
        ZWrite On
        ZTest LEqual

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_HeightTex);
            SAMPLER(sampler_HeightTex);
            TEXTURE2D(_BiomeTex);
            SAMPLER(sampler_BiomeTex);
            TEXTURE2D(_AuxTex);
            SAMPLER(sampler_AuxTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _HeightTex_TexelSize;
                float _Is3DMode;
                float _HeightScale;
                float _SeaFloorScale;
                float _MeshSize;

                float _ErosionStrength;
                float _GullyScale;
                float _ErosionDetail;
                float _RidgeRounding;
                float _SlopeThreshold;
                float _GullyNormalization;
                float4 _SeedOffset;

                float4 _SunDir;
                half4 _WaterColorShallow;
                half4 _WaterColorDeep;
                half4 _CliffColor;
                half4 _SnowColor;
            CBUFFER_END

            static const float TAU = 6.28318530718;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float baseH : TEXCOORD2;
            };

            // ------------------------------------------------------------------------------------
            // Runevision "Fast & Gorgeous Erosion Filter" (Phacelle Noise + Stacked Fading)
            // Ref: blog.runevision.com/2026/03/fast-and-gorgeous-erosion-filter.html (wXcfWn)
            // ------------------------------------------------------------------------------------
            float2 Hash22(float2 x)
            {
                const float2 k = float2(0.3183099, 0.3678794);
                x = x * k + k.yx;
                return -1.0 + 2.0 * frac(16.0 * k * frac(x.x * x.y * (x.x + x.y)));
            }

            // Phacelle Noise: phase-normalized directional stripes aligned perpendicular to normDir.
            // Returns float4(cosPhase, sinPhase, rawLen, weightSum).
            // cosPhase gives gully/ridge wave; sinPhase gives exact analytical cross-slope derivative!
            float4 PhacelleNoise(float2 p, float2 normDir, float freq, float offset, float normalization)
            {
                float2 sideDir = float2(-normDir.y, normDir.x) * (freq * TAU);
                offset *= TAU;

                float2 phaseDir = float2(0.0, 0.0);
                float weightSum = 0.0;

                float2 pInt = floor(p);
                float2 pFract = frac(p);

                [unroll]
                for (int y = -1; y <= 2; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 2; x++)
                    {
                        float2 cellOffset = float2((float)x, (float)y);
                        float2 cellCoords = pInt + cellOffset;

                        float2 rnd = Hash22(cellCoords);
                        float2 vFromPt = pFract - cellOffset - (0.5 + 0.38 * rnd);

                        // Quintic smoothstep radial-box window
                        float2 t = saturate(1.0 - abs(vFromPt));
                        float wx = t.x * t.x * t.x * (t.x * (t.x * 6.0 - 15.0) + 10.0);
                        float wy = t.y * t.y * t.y * (t.y * (t.y * 6.0 - 15.0) + 10.0);
                        float w = wx * wy;
                        weightSum += w;

                        float waveIn = dot(vFromPt, sideDir) + offset;
                        phaseDir += float2(cos(waveIn), sin(waveIn)) * w;
                    }
                }

                float invW = 1.0 / max(weightSum, 1e-5);
                phaseDir *= invW;
                float len = length(phaseDir);
                float targetLen = lerp(len, 1.0, normalization);
                float2 normPhase = phaseDir * (targetLen / max(len, 1e-5));
                return float4(normPhase.x, normPhase.y, len, weightSum);
            }

            // Samples macro height & finite-difference gradient from _HeightTex
            void SampleMacroHeightAndGrad(float2 uv, out float hRaw, out float hSmooth, out float2 grad)
            {
                float2 texel = _HeightTex_TexelSize.xy;
                float2 hC = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv, 0).rg;
                hRaw = hC.r;
                hSmooth = hC.g;

                float hL = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv - float2(texel.x, 0), 0).g;
                float hR = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv + float2(texel.x, 0), 0).g;
                float hD = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv - float2(0, texel.y), 0).g;
                float hU = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv + float2(0, texel.y), 0).g;

                // World-normalized gradient (dz/du, dz/dv)
                grad = float2(hR - hL, hU - hD) / max(2.0 * texel.x, 1e-4);
            }

            // Evaluates multi-octave Stacked-Fading Erosion Filter on top of the regional heightfield.
            // Outputs:
            //   erodedHeight: height in [-1..+1] with branching mountain gullies & sharp ridges
            //   erodedGrad:   analytical gradient (dh/du, dh/dv) for razor-sharp per-pixel normals
            //   drainageMask: [0..1] gully crease depth (used for scree/couloir AO & snow accumulation)
            void EvaluateRunevisionErosion(
                float2 uv,
                int numOctaves,
                out float erodedHeight,
                out float2 erodedGrad,
                out float drainageMask)
            {
                float hRaw, hSmooth;
                float2 macroGrad;
                SampleMacroHeightAndGrad(uv, hRaw, hSmooth, macroGrad);

                // Keep sea floor gently smooth; carve crisp gullies only on emergent land & mountains
                float landWeight = smoothstep(0.015, 0.14, hRaw);
                float strength = _ErosionStrength * landWeight;

                if (strength <= 1e-4 || numOctaves <= 0)
                {
                    erodedHeight = hRaw;
                    erodedGrad = macroGrad;
                    drainageMask = 0.0;
                    return;
                }

                // Fade target maps altitude smoothly into [-1..+1] so peaks stay pointed & lowlands stay flat
                float fadeTarget = saturate((hSmooth - 0.04) / 0.72) * 2.0 - 1.0;
                float combiMask = 1.0;

                float heightAccum = 0.0;
                float2 gradAccum = macroGrad;
                float gullyCrease = 0.0;

                float freq = _GullyScale;
                float amp = 0.068 * strength;
                float2 posBase = uv + _SeedOffset.xy;

                for (int i = 0; i < numOctaves; i++)
                {
                    float slope = length(gradAccum);
                    float2 normDir = slope > 1e-4 ? (gradAccum / slope) : float2(1.0, 0.0);

                    // Slope mask: active on hillsides & mountain walls, smoothly 0 on flat plains/summit caps
                    float slopeMask = smoothstep(_SlopeThreshold * 0.45, _SlopeThreshold * 2.4, slope);

                    // Evaluate Phacelle gullies aligned down the cumulative slope (causes realistic perpendicular branching!)
                    float4 ph = PhacelleNoise(posBase * freq + float2(i * 17.31, i * 9.73), normDir, 1.0, 0.25, _GullyNormalization);

                    // Shape cosine wave into crisp ridges + concave gullies (controlled by _RidgeRounding)
                    // ph.x in [-1..+1], ph.y = d(ph.x)/d(side)
                    float rawWave = ph.x;
                    float sharpRidge = 1.0 - abs(rawWave); // triangular ridges (0 in gully crease, 1 on crest)
                    float smoothWave = 0.5 + 0.5 * rawWave;
                    float shaped = lerp(sharpRidge, smoothWave, _RidgeRounding) * 2.0 - 1.0;

                    // Analytical cross-slope derivative of shaped wave
                    float dShaped = lerp(-sign(rawWave) * ph.y, 0.5 * ph.y, _RidgeRounding) * 2.0;
                    float2 sideVec = float2(-normDir.y, normDir.x);

                    // Stacked Fading: blend raw gully toward previous octave's fadeTarget using cumulative combiMask!
                    float activeMask = combiMask * slopeMask;
                    float fadedGully = lerp(fadeTarget, shaped, activeMask);

                    heightAccum += fadedGully * amp;

                    // Accumulate analytical slope derivative so subsequent octaves branch off these new gully walls!
                    gradAccum += sideVec * (dShaped * amp * freq * TAU * activeMask * 0.32);

                    // Track deep gully drainage creases (where fadedGully < 0) for scree/snow couloirs & AO
                    gullyCrease += saturate(-fadedGully) * activeMask * (0.55 / (1.0 + i * 0.7));

                    // Stacked fading handover: next octave nests cleanly inside this octave's structures
                    fadeTarget = fadedGully;
                    float nextMask = pow(saturate(1.0 - abs(shaped) * 0.45), _ErosionDetail) * slopeMask;
                    combiMask = saturate(combiMask * lerp(0.55, 1.0, nextMask));

                    freq *= 2.05;
                    amp *= 0.48;
                }

                // Preserve sea level cleanly at coasts so erosion never tears ocean shoreline holes
                erodedHeight = hRaw + heightAccum * smoothstep(0.02, 0.16, hRaw);
                erodedGrad = gradAccum;
                drainageMask = saturate(gullyCrease);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posOS = IN.positionOS.xyz;

                if (_Is3DMode > 0.5)
                {
                    // 2 macro octaves in vertex shader give genuine 3D silhouette ridges & gullies!
                    float hEroded;
                    float2 gUnused;
                    float dUnused;
                    EvaluateRunevisionErosion(IN.uv, 2, hEroded, gUnused, dUnused);

                    float disp = hEroded >= 0.0
                        ? (hEroded * _HeightScale)
                        : (hEroded * _SeaFloorScale);

                    // Keep water surface flat at y = 0 in 3D preview while shading submerged bathymetry below
                    posOS.y = max(0.0, disp);
                    OUT.baseH = hEroded;
                }
                else
                {
                    posOS.y = 0.0;
                    OUT.baseH = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, IN.uv, 0).r;
                }

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 biomeCol = SAMPLE_TEXTURE2D(_BiomeTex, sampler_BiomeTex, IN.uv);
                half4 aux = SAMPLE_TEXTURE2D(_AuxTex, sampler_AuxTex, IN.uv);
                float riverMask = aux.r;
                float moisture = aux.g;
                float snowMask = aux.b;

                // Flat 2D Distortion-Free Regional Map Mode (clean atlas look + subtle hillshade + rivers)
                if (_Is3DMode <= 0.5)
                {
                    float hEroded;
                    float2 g2;
                    float d2;
                    EvaluateRunevisionErosion(IN.uv, 3, hEroded, g2, d2);

                    float3 n2 = normalize(float3(-g2.x * 0.35, 1.0, -g2.y * 0.35));
                    float3 sun = normalize(_SunDir.xyz);
                    float hill = 0.78 + 0.28 * saturate(dot(n2, sun));

                    half3 col = biomeCol.rgb;
                    if (hEroded > 0.0)
                    {
                        col *= hill;
                        col *= (1.0 - d2 * 0.16);
                        // Crisp regional rivers & lakes
                        half3 riverCol = half3(0.16, 0.52, 0.86);
                        col = lerp(col, riverCol, saturate(riverMask * 1.15));
                    }
                    else
                    {
                        // Subtle shoreline contour
                        float coastLine = smoothstep(-0.025, 0.0, hEroded);
                        col = lerp(col, half3(0.10, 0.26, 0.38), coastLine * 0.35);
                    }
                    return half4(col, 1.0);
                }

                // 3D Eroded Terrain Preview Mode (4 full Phacelle octaves per pixel for razor-sharp gullies!)
                float hEroded;
                float2 erodedGrad;
                float drainage;
                EvaluateRunevisionErosion(IN.uv, 4, hEroded, erodedGrad, drainage);

                float3 sunDir = normalize(_SunDir.xyz);
                float3 viewDir = normalize(_WorldSpaceCameraPos - IN.positionWS);

                // Ocean / Water shading (flat water plane with bathymetric color, specular glint & shoreline foam)
                if (hEroded <= 0.002)
                {
                    float depth01 = saturate(-hEroded / 0.55);
                    half3 waterCol = lerp(_WaterColorShallow.rgb, _WaterColorDeep.rgb, pow(depth01, 0.65));

                    // Subtle animated-feel procedural wave normal
                    float2 wp = IN.uv * 48.0;
                    float w1 = sin(wp.x + sin(wp.y * 0.7)) * 0.025;
                    float w2 = cos(wp.y * 1.1 + cos(wp.x * 0.8)) * 0.025;
                    float3 wn = normalize(float3(w1, 1.0, w2));

                    float ndl = saturate(dot(wn, sunDir));
                    float3 halfVec = normalize(sunDir + viewDir);
                    float spec = pow(saturate(dot(wn, halfVec)), 72.0) * 0.45;
                    float fresnel = pow(1.0 - saturate(dot(wn, viewDir)), 4.0) * 0.35;

                    // Crisp turquoise shoreline foam right along coast
                    float foam = smoothstep(-0.022, 0.0, hEroded);
                    waterCol = waterCol * (0.68 + 0.32 * ndl) + spec.xxx + half3(0.18, 0.34, 0.48) * fresnel;
                    waterCol = lerp(waterCol, half3(0.82, 0.92, 0.96), foam * 0.48);
                    return half4(waterCol, 1.0);
                }

                // Compute true 3D surface normal from analytical eroded height gradient
                float gradScale = _HeightScale / max(_MeshSize, 1.0);
                float3 normalWS = normalize(float3(-erodedGrad.x * gradScale, 1.0, -erodedGrad.y * gradScale));

                float slopeSteep = 1.0 - saturate(normalWS.y); // 0 = flat, ~0.7+ = sheer cliff

                // Start from biome albedo and modulate naturally by Runevision eroded slope & drainage creases!
                half3 surfCol = biomeCol.rgb;

                // Exposed rock/granite on steep eroded mountain ridges & gully walls
                float rockFactor = smoothstep(0.16, 0.48, slopeSteep) * smoothstep(0.08, 0.32, hEroded);
                half3 cliffTint = lerp(_CliffColor.rgb, _CliffColor.rgb * half3(1.12, 1.02, 0.90), saturate(1.0 - moisture));
                surfCol = lerp(surfCol, cliffTint, rockFactor * 0.82);

                // Lush alluvial / gully-floor vegetation in moist valleys, or darker scree in arid gullies
                half3 valleyTint = lerp(half3(0.24, 0.22, 0.19), half3(0.14, 0.32, 0.13), moisture);
                surfCol = lerp(surfCol, valleyTint, drainage * 0.36 * (1.0 - snowMask));

                // Alpine snow accumulates on high peaks AND nestles inside shaded gully couloirs!
                float effectiveSnow = saturate(snowMask + drainage * smoothstep(0.32, 0.58, hEroded) * 0.45 - rockFactor * 0.55);
                surfCol = lerp(surfCol, _SnowColor.rgb, smoothstep(0.25, 0.65, effectiveSnow));

                // Flowing rivers & mountain lakes with subtle specular water sheen
                if (riverMask > 0.08)
                {
                    float rm = smoothstep(0.08, 0.55, riverMask);
                    float3 halfVec = normalize(sunDir + viewDir);
                    float riverSpec = pow(saturate(dot(normalWS, halfVec)), 48.0) * 0.35;
                    half3 riverCol = half3(0.10, 0.42, 0.72) + riverSpec.xxx;
                    surfCol = lerp(surfCol, riverCol, rm);
                }

                // Crisp studio directional sunlight + sky hemisphere ambient + gully crevice AO
                float ndl = saturate(dot(normalWS, sunDir));
                float skyHemi = 0.5 + 0.5 * normalWS.y;
                float ao = 1.0 - drainage * 0.38;

                half3 sunLight = half3(1.05, 0.98, 0.88) * ndl;
                half3 skyAmb = lerp(half3(0.22, 0.24, 0.28), half3(0.34, 0.44, 0.58), skyHemi) * 0.65;
                half3 litCol = surfCol * (sunLight + skyAmb) * ao;

                // Soft atmospheric aerial perspective haze at distance
                float dist = length(_WorldSpaceCameraPos - IN.positionWS);
                float fog = saturate((dist - 24.0) / 55.0) * 0.38;
                litCol = lerp(litCol, half3(0.58, 0.72, 0.86), fog);

                return half4(litCol, 1.0);
            }
            ENDHLSL
        }
    }
}
