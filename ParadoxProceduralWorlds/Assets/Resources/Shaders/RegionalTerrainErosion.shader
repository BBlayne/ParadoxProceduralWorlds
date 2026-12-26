Shader "Unlit/RegionalTerrainErosion"
{
    Properties
    {
        _HeightTex ("Base Heightmap (R=Height, G=SmoothHeight)", 2D) = "gray" {}
        _BiomeTex ("Regional Unlit Albedo Color", 2D) = "white" {}
        _AuxTex ("Aux Data (R=RiverMask, G=Moisture, B=Snow, A=Temp)", 2D) = "black" {}

        _Is3DMode ("3D Relief Mode (0=Flat 2D, 1=3D Eroded)", Float) = 1.0
        _HeightScale ("Vertical Exaggeration", Range(0.2, 6.0)) = 2.3
        _SeaFloorScale ("Bathymetry Depth Scale", Range(0.1, 2.5)) = 0.55
        _MeshSize ("Terrain World Size", Float) = 24.0

        // Runevision "Fast & Gorgeous Erosion Filter" (Phacelle Noise + Stacked Fading) parameters
        _ErosionStrength ("Erosion Strength", Range(0.0, 1.2)) = 0.58
        _GullyScale ("Gully Scale", Range(3.0, 32.0)) = 11.0
        _ErosionDetail ("Erosion Detail (CombiMask Power)", Range(0.2, 3.0)) = 1.25
        _RidgeRounding ("Ridge / Crease Rounding", Range(0.0, 1.0)) = 0.25
        _SlopeThreshold ("Min Physical Slope For Gullies", Range(0.01, 0.4)) = 0.08
        _GullyNormalization ("Phacelle Normalization", Range(0.0, 1.0)) = 0.72
        _SeedOffset ("World Seed UV Offset", Vector) = (0, 0, 0, 0)

        // Studio lighting & atmosphere
        _SunDir ("Sun Direction", Vector) = (0.55, 0.58, -0.60, 0)
        _WaterColorShallow ("Shallow Water Color", Color) = (0.15, 0.45, 0.58, 1.0)
        _WaterColorDeep ("Deep Water Color", Color) = (0.04, 0.13, 0.28, 1.0)
        _CliffColor ("Exposed Rock Color", Color) = (0.37, 0.34, 0.31, 1.0)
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
            };

            // ------------------------------------------------------------------------------------
            // Runevision "Fast & Gorgeous Erosion Filter" (Phacelle Noise + Stacked Fading)
            // Smooth isotropic radial kernel + C-infinity harmonic ridge/gully shaping (zero kinks)
            // ------------------------------------------------------------------------------------
            float2 Hash22(float2 x)
            {
                const float2 k = float2(0.3183099, 0.3678794);
                x = x * k + k.yx;
                return -1.0 + 2.0 * frac(16.0 * k * frac(x.x * x.y * (x.x + x.y)));
            }

            // Isotropic Phacelle Noise: phase-normalized directional stripes perpendicular to normDir.
            // Returns float4(cosPhase, sinPhase, rawLen, weightSum).
            // cosPhase = wave value, -sinPhase = exact smooth analytical cross-slope derivative.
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
                        float2 vFromPt = pFract - cellOffset - (0.5 + 0.36 * rnd);

                        // Radially isotropic quintic window (eliminates square grid lines on diagonal slopes!)
                        float d = saturate(1.0 - length(vFromPt) * 0.68);
                        float w = d * d * d * (d * (d * 6.0 - 15.0) + 10.0);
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

            void SampleMacroHeightAndGrad(float2 uv, out float hRaw, out float hSmooth, out float2 gradUV)
            {
                float2 texel = _HeightTex_TexelSize.xy;
                float2 hC = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv, 0).rg;
                hRaw = hC.r;
                hSmooth = hC.g;

                float hL = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv - float2(texel.x, 0), 0).g;
                float hR = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv + float2(texel.x, 0), 0).g;
                float hD = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv - float2(0, texel.y), 0).g;
                float hU = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv + float2(0, texel.y), 0).g;

                // Derivative in UV units: (dh/du, dh/dv)
                gradUV = float2(hR - hL, hU - hD) / max(2.0 * texel.x, 1e-4);
            }

            // Evaluates multi-octave Stacked-Fading Erosion Filter on top of the regional heightfield.
            void EvaluateRunevisionErosion(
                float2 uv,
                int numOctaves,
                out float erodedHeight,
                out float2 erodedGradUV,
                out float drainageMask)
            {
                float hRaw, hSmooth;
                float2 macroGradUV;
                SampleMacroHeightAndGrad(uv, hRaw, hSmooth, macroGradUV);

                // Carve gullies smoothly on emergent terrain & mountain flanks; keep coasts & oceans clean
                float landWeight = smoothstep(0.025, 0.16, hRaw);
                float strength = _ErosionStrength * landWeight;

                if (strength <= 1e-4 || numOctaves <= 0)
                {
                    erodedHeight = hRaw;
                    erodedGradUV = macroGradUV;
                    drainageMask = 0.0;
                    return;
                }

                float worldSlopeScale = max(_HeightScale, 0.5) / max(_MeshSize, 1.0);
                float fadeTarget = saturate((hSmooth - 0.05) / 0.72) * 2.0 - 1.0;
                float combiMask = 1.0;

                float heightAccum = 0.0;
                float2 gradAccumUV = macroGradUV;
                float gullyCrease = 0.0;

                float freq = _GullyScale;
                float amp = 0.052 * strength;
                float2 posBase = uv + _SeedOffset.xy;

                // Smooth harmonic sharpness factor (0 = pure sine, 0.24 = crisp ridges + concave U/V gullies, C-infinity smooth!)
                float ridgeSharp = (1.0 - _RidgeRounding) * 0.24;

                for (int i = 0; i < numOctaves; i++)
                {
                    float gradLenUV = length(gradAccumUV);
                    float physicalSlope = gradLenUV * worldSlopeScale;
                    float2 normDir = gradLenUV > 1e-4 ? (gradAccumUV / gradLenUV) : float2(1.0, 0.0);

                    // True physical slope mask: 0 on flat plains/summit caps, active on hills & mountain flanks
                    float slopeMask = smoothstep(_SlopeThreshold * 0.5, _SlopeThreshold * 2.8, physicalSlope);

                    // Phacelle gullies aligned down cumulative slope (smaller octaves branch perpendicularly off larger walls!)
                    float4 ph = PhacelleNoise(posBase * freq + float2(i * 17.31, i * 9.73), normDir, 1.0, 0.25, _GullyNormalization);

                    // C-infinity smooth ridge-sharpening harmonic: cos(u) + k * cos(2u) -> crisp peaks, concave gullies, ZERO kinks!
                    float c = ph.x;
                    float s = ph.y;
                    float shaped = (c + ridgeSharp * (2.0 * c * c - 1.0)) / (1.0 + ridgeSharp);
                    float dShaped = (-s * (1.0 + 4.0 * ridgeSharp * c)) / (1.0 + ridgeSharp);
                    float2 sideVec = float2(-normDir.y, normDir.x);

                    // Stacked Fading: blend raw gully toward previous octave's fadeTarget using cumulative combiMask
                    float activeMask = combiMask * slopeMask;
                    float fadedGully = lerp(fadeTarget, shaped, activeMask);

                    heightAccum += fadedGully * amp;

                    // Accumulate exact analytical derivative (dh/du, dh/dv) so normals & subsequent branching octaves stay crisp
                    gradAccumUV += sideVec * (dShaped * amp * freq * TAU * activeMask * 0.42);

                    // Track deep gully drainage creases (fadedGully < 0) for scree/snow couloirs & crevice AO
                    gullyCrease += saturate(-fadedGully) * activeMask * (0.50 / (1.0 + i * 0.65));

                    // Stacked fading handover & combi-mask update
                    fadeTarget = fadedGully;
                    float nextMask = pow(saturate(1.0 - abs(shaped) * 0.40), _ErosionDetail) * slopeMask;
                    combiMask = saturate(combiMask * lerp(0.50, 1.0, nextMask));

                    freq *= 2.02;
                    amp *= 0.48;
                }

                erodedHeight = hRaw + heightAccum * landWeight;
                erodedGradUV = gradAccumUV;
                drainageMask = saturate(gullyCrease);
            }

            half3 ComputeBathymetryColor(float hOcean)
            {
                // Smooth 5-stop bathymetric gradient matching our global ocean atlas palette
                half3 abyssal = half3(0.035, 0.115, 0.255);
                half3 bathyal = half3(0.065, 0.195, 0.375);
                half3 slopeC  = half3(0.095, 0.285, 0.475);
                half3 shelfC  = half3(0.145, 0.395, 0.565);
                half3 shoreC  = half3(0.220, 0.515, 0.645);

                float d = saturate(-hOcean);
                if (d < 0.08) return lerp(shoreC, shelfC, d / 0.08);
                if (d < 0.24) return lerp(shelfC, slopeC, (d - 0.08) / 0.16);
                if (d < 0.52) return lerp(slopeC, bathyal, (d - 0.24) / 0.28);
                return lerp(bathyal, abyssal, saturate((d - 0.52) / 0.40));
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posOS = IN.positionOS.xyz;

                if (_Is3DMode > 0.5)
                {
                    float hEroded;
                    float2 gUnused;
                    float dUnused;
                    EvaluateRunevisionErosion(IN.uv, 2, hEroded, gUnused, dUnused);

                    float disp = hEroded >= 0.0
                        ? (hEroded * _HeightScale)
                        : (hEroded * _SeaFloorScale);

                    // Keep water surface cleanly flat at y = 0 in 3D preview
                    posOS.y = max(0.0, disp);
                }
                else
                {
                    posOS.y = 0.0;
                }

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 albedoTex = SAMPLE_TEXTURE2D(_BiomeTex, sampler_BiomeTex, IN.uv);
                half4 aux = SAMPLE_TEXTURE2D(_AuxTex, sampler_AuxTex, IN.uv);
                float riverMask = aux.r;
                float moisture = aux.g;
                float snowMask = aux.b;

                float gradScale = max(_HeightScale, 0.5) / max(_MeshSize, 1.0);

                // ------------------------------------------------------------------
                // Mode A: Flat 2D Distortion-Free Regional Map (Lambert Azimuthal)
                // ------------------------------------------------------------------
                if (_Is3DMode <= 0.5)
                {
                    float hEroded;
                    float2 g2UV;
                    float d2;
                    EvaluateRunevisionErosion(IN.uv, 3, hEroded, g2UV, d2);

                    float3 sun = normalize(_SunDir.xyz);
                    float3 n2 = normalize(float3(-g2UV.x * gradScale * 0.85, 1.0, -g2UV.y * gradScale * 0.85));

                    if (hEroded <= 0.0)
                    {
                        half3 seaCol = ComputeBathymetryColor(hEroded);
                        // Gentle bathymetric relief + crisp coastal ink edge
                        float seaShade = 0.88 + 0.16 * saturate(dot(n2, sun));
                        seaCol *= seaShade;
                        float coastInk = smoothstep(-0.014, 0.0, hEroded);
                        seaCol = lerp(seaCol, half3(0.08, 0.22, 0.34), coastInk * 0.45);
                        return half4(seaCol, 1.0);
                    }

                    // Crisp atlas relief shading + gully AO + rivers
                    float ndl = saturate(dot(n2, sun));
                    float hill = 0.70 + 0.38 * ndl;
                    half3 col = albedoTex.rgb * hill * (1.0 - d2 * 0.22);

                    // Subtle alpine rock / snow clarity on steep eroded mountain ridges
                    float steep2 = 1.0 - saturate(n2.y);
                    float rock2 = smoothstep(0.22, 0.55, steep2) * smoothstep(0.18, 0.45, hEroded);
                    col = lerp(col, _CliffColor.rgb * hill, rock2 * 0.45);

                    // Crisp blue regional rivers & lakes
                    half3 riverCol = half3(0.16, 0.54, 0.86);
                    col = lerp(col, riverCol, smoothstep(0.10, 0.55, riverMask));

                    // Crisp 1-px dark shoreline ink right on the beach
                    float shoreInk = 1.0 - smoothstep(0.0, 0.012, hEroded);
                    col = lerp(col, half3(0.12, 0.20, 0.26), shoreInk * 0.38);
                    return half4(col, 1.0);
                }

                // ------------------------------------------------------------------
                // Mode B: 3D Eroded Terrain Preview (4 full Phacelle octaves / pixel)
                // ------------------------------------------------------------------
                float hEroded;
                float2 erodedGradUV;
                float drainage;
                EvaluateRunevisionErosion(IN.uv, 4, hEroded, erodedGradUV, drainage);

                float3 sunDir = normalize(_SunDir.xyz);
                float3 viewDir = normalize(_WorldSpaceCameraPos - IN.positionWS);

                // Ocean / Water surface with bathymetric depth, Fresnel sky reflection & coastal foam
                if (hEroded <= 0.002)
                {
                    half3 waterCol = ComputeBathymetryColor(hEroded);

                    float2 wp = IN.uv * 56.0;
                    float w1 = sin(wp.x + sin(wp.y * 0.7)) * 0.018;
                    float w2 = cos(wp.y * 1.1 + cos(wp.x * 0.8)) * 0.018;
                    float3 wn = normalize(float3(w1, 1.0, w2));

                    float ndl = saturate(dot(wn, sunDir));
                    float3 halfVec = normalize(sunDir + viewDir);
                    float spec = pow(saturate(dot(wn, halfVec)), 84.0) * 0.42;
                    float fresnel = pow(1.0 - saturate(dot(wn, viewDir)), 4.0) * 0.30;

                    float foam = smoothstep(-0.018, 0.0, hEroded);
                    waterCol = waterCol * (0.72 + 0.32 * ndl) + spec.xxx + half3(0.20, 0.36, 0.50) * fresnel;
                    waterCol = lerp(waterCol, half3(0.84, 0.93, 0.96), foam * 0.42);
                    return half4(waterCol, 1.0);
                }

                // Exact world-space analytical surface normal from Runevision eroded gradient
                float3 normalWS = normalize(float3(-erodedGradUV.x * gradScale, 1.0, -erodedGradUV.y * gradScale));
                float slopeSteep = 1.0 - saturate(normalWS.y);

                half3 surfCol = albedoTex.rgb;

                // Exposed granite/cliff rock on steep eroded mountain slopes & gully walls
                float rockFactor = smoothstep(0.14, 0.44, slopeSteep) * smoothstep(0.08, 0.28, hEroded);
                half3 cliffTint = lerp(_CliffColor.rgb, _CliffColor.rgb * half3(1.14, 1.03, 0.88), saturate(1.0 - moisture));
                surfCol = lerp(surfCol, cliffTint, rockFactor * 0.82);

                // Moist alluvial gully floors vs darker talus scree in arid mountains
                half3 valleyTint = lerp(half3(0.26, 0.23, 0.20), half3(0.14, 0.33, 0.14), moisture);
                surfCol = lerp(surfCol, valleyTint, drainage * 0.34 * (1.0 - snowMask));

                // Alpine snow caps + snow-filled couloirs inside shaded high-altitude gullies
                float effectiveSnow = saturate(snowMask + drainage * smoothstep(0.30, 0.56, hEroded) * 0.45 - rockFactor * 0.52);
                surfCol = lerp(surfCol, _SnowColor.rgb, smoothstep(0.28, 0.68, effectiveSnow));

                // Flowing Voronoi rivers & mountain lakes with specular water sheen
                if (riverMask > 0.08)
                {
                    float rm = smoothstep(0.08, 0.55, riverMask);
                    float3 halfVec = normalize(sunDir + viewDir);
                    float riverSpec = pow(saturate(dot(normalWS, halfVec)), 54.0) * 0.32;
                    half3 riverCol = half3(0.12, 0.46, 0.76) + riverSpec.xxx;
                    surfCol = lerp(surfCol, riverCol, rm);
                }

                // Studio directional sunlight + sky hemisphere ambient + gully crevice AO
                float ndl = saturate(dot(normalWS, sunDir));
                float skyHemi = 0.5 + 0.5 * normalWS.y;
                float ao = 1.0 - drainage * 0.36;

                half3 sunLight = half3(1.06, 0.99, 0.89) * ndl;
                half3 skyAmb = lerp(half3(0.24, 0.26, 0.30), half3(0.36, 0.46, 0.60), skyHemi) * 0.68;
                half3 litCol = surfCol * (sunLight + skyAmb) * ao;

                // Gentle aerial perspective haze in the distance
                float dist = length(_WorldSpaceCameraPos - IN.positionWS);
                float fog = saturate((dist - 26.0) / 56.0) * 0.32;
                litCol = lerp(litCol, half3(0.58, 0.72, 0.86), fog);

                return half4(litCol, 1.0);
            }
            ENDHLSL
        }
    }
}
