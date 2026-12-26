Shader "Unlit/RegionalTerrainErosion"
{
    Properties
    {
        _HeightTex ("Base Heightmap (R=Height, G=SmoothHeight)", 2D) = "gray" {}
        _BiomeTex ("Regional Unlit Albedo Color", 2D) = "white" {}
        _AuxTex ("Aux Data (R=RiverMask, G=Moisture, B=Snow, A=Temp)", 2D) = "black" {}

        _Is3DMode ("3D Relief Mode (0=Flat 2D, 1=3D Eroded)", Float) = 1.0
        _HeightScale ("Vertical Exaggeration", Range(0.2, 8.0)) = 3.4
        _SeaFloorScale ("Bathymetry Depth Scale", Range(0.1, 2.5)) = 0.55
        _MeshSize ("Terrain World Size", Float) = 24.0

        // Runevision "Fast & Gorgeous Erosion Filter" (Phacelle Noise + Stacked Fading) parameters
        _ErosionStrength ("Erosion Strength", Range(0.0, 1.2)) = 0.58
        _GullyScale ("Gully Scale", Range(3.0, 32.0)) = 10.0
        _ErosionDetail ("Erosion Detail (CombiMask Power)", Range(0.2, 3.0)) = 1.25
        _RidgeRounding ("Ridge / Crease Rounding", Range(0.0, 1.0)) = 0.22
        _SlopeThreshold ("Min Physical Slope For Gullies", Range(0.01, 0.4)) = 0.07
        _GullyNormalization ("Phacelle Normalization", Range(0.0, 1.0)) = 0.72
        _SeedOffset ("World Seed UV Offset", Vector) = (0, 0, 0, 0)

        // Studio lighting & atmosphere
        _SunDir ("Sun Direction", Vector) = (0.55, 0.58, -0.60, 0)
        _WaterColorShallow ("Shallow Water Color", Color) = (0.15, 0.45, 0.58, 1.0)
        _WaterColorDeep ("Deep Water Color", Color) = (0.04, 0.13, 0.28, 1.0)
        _CliffColor ("Exposed Rock Color", Color) = (0.39, 0.36, 0.33, 1.0)
        _SnowColor ("Alpine Snow Color", Color) = (0.95, 0.97, 0.99, 1.0)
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
            // Smooth Hash & Analytical Value Noise (for alpine ridge spines on coarse Voronoi peaks)
            // ------------------------------------------------------------------------------------
            float3 Hash32(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yxz + 33.33);
                return frac((p3.xxy + p3.yzz) * p3.zyx);
            }

            float Hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            // Smooth quintic 2D value noise returning float3(val in [0..1], dVal/dx, dVal/dy)
            float3 ValueNoise2DGrad(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
                float2 du = 30.0 * f * f * (f * (f - 2.0) + 1.0);

                float a = Hash12(i + float2(0.0, 0.0));
                float b = Hash12(i + float2(1.0, 0.0));
                float c = Hash12(i + float2(0.0, 1.0));
                float d = Hash12(i + float2(1.0, 1.0));

                float k0 = a;
                float k1 = b - a;
                float k2 = c - a;
                float k3 = a - b - c + d;

                float val = k0 + k1 * u.x + k2 * u.y + k3 * u.x * u.y;
                float2 grad = du * float2(k1 + k3 * u.y, k2 + k3 * u.x);
                return float3(val, grad.x, grad.y);
            }

            // Smooth alpine ridge spine multifractal (adds sharp peaks & arêtes onto broad Voronoi mountains)
            // Returns float3(ridgeHeight in [0..1], dRidge/du, dRidge/dv)
            float3 AlpineRidgeSpine(float2 uv, float baseFreq)
            {
                float sum = 0.0;
                float2 dSum = float2(0.0, 0.0);
                float amp = 0.55;
                float freq = baseFreq;
                float weight = 1.0;

                // Slight rotation matrix per octave eliminates axis alignment
                const float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
                float2x2 curRot = float2x2(1.0, 0.0, 0.0, 1.0);
                float2 p = uv * freq;

                [unroll]
                for (int i = 0; i < 3; i++)
                {
                    float3 n = ValueNoise2DGrad(p);
                    // Smooth C-infinity ridge: 1 - sqrt((2n - 1)^2 + eps^2) -> sharp alpine crest without kinks!
                    float s = n.x * 2.0 - 1.0;
                    float r = sqrt(s * s + 0.025);
                    float ridge = 1.0 - r;
                    float dRidgeDs = -s / r;

                    float ridgeSq = ridge * ridge;
                    float dSqDn = (2.0 * ridge * dRidgeDs) * 2.0;

                    sum += ridgeSq * amp * weight;
                    // Exact rotated chain rule back to UV coordinates
                    float2 dNduv = mul(transpose(curRot), n.yz) * freq;
                    dSum += dNduv * (dSqDn * amp * weight);

                    weight = saturate(ridge * 1.15);
                    p = mul(rot, p) * 2.07 + float2(13.7, 7.3);
                    curRot = mul(rot, curRot);
                    freq *= 2.07;
                    amp *= 0.48;
                }

                return float3(sum, dSum.x, dSum.y);
            }

            // ------------------------------------------------------------------------------------
            // Isotropic Phacelle Noise (Runevision Fast & Gorgeous Erosion Filter)
            // Per-cell uniform random phase breaks lattice-beat moiré -> ZERO diagonal dark streaks!
            // Soft normalization prevents amplitude blowups at Y-bifurcation junctions.
            // ------------------------------------------------------------------------------------
            float4 PhacelleNoise(float2 p, float2 normDir, float freq, float offset, float normalization)
            {
                float2 sideDir = float2(-normDir.y, normDir.x) * (freq * TAU);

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

                        float3 rnd = Hash32(cellCoords);
                        float2 jitter = (rnd.xy - 0.5) * 0.70;
                        float2 vFromPt = pFract - cellOffset - (0.5 + jitter);

                        // Radially isotropic quintic window
                        float d = saturate(1.0 - length(vFromPt) * 0.65);
                        float w = d * d * d * (d * (d * 6.0 - 15.0) + 10.0);
                        weightSum += w;

                        // Per-cell random phase rnd.z eliminates 45-deg diagonal lattice interference completely!
                        float waveIn = dot(vFromPt, sideDir) + (offset + rnd.z) * TAU;
                        phaseDir += float2(cos(waveIn), sin(waveIn)) * w;
                    }
                }

                float invW = 1.0 / max(weightSum, 1e-5);
                phaseDir *= invW;
                float len = length(phaseDir);
                // Soft normalization: preserves crisp full-contrast gullies while smoothly vanishing at Y-forks
                float safeLen = sqrt(len * len + 0.055);
                float scale = lerp(1.0, 1.0 / safeLen, normalization);
                float2 normPhase = phaseDir * scale;
                return float4(normPhase.x, normPhase.y, len, weightSum);
            }

            void SampleMacroHeightAndGrad(float2 uv, out float hRaw, out float hSmooth, out float2 gradUV)
            {
                float2 texel = _HeightTex_TexelSize.xy;
                float2 hC = SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv, 0).rg;
                hRaw = hC.r;
                hSmooth = hC.g;

                // Use raw barycentric height for crisp mountain peaks; slight blend with smooth to avoid grid noise
                float hL = lerp(
                    SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv - float2(texel.x, 0), 0).r,
                    SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv - float2(texel.x, 0), 0).g, 0.45);
                float hR = lerp(
                    SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv + float2(texel.x, 0), 0).r,
                    SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv + float2(texel.x, 0), 0).g, 0.45);
                float hD = lerp(
                    SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv - float2(0, texel.y), 0).r,
                    SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv - float2(0, texel.y), 0).g, 0.45);
                float hU = lerp(
                    SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv + float2(0, texel.y), 0).r,
                    SAMPLE_TEXTURE2D_LOD(_HeightTex, sampler_HeightTex, uv + float2(0, texel.y), 0).g, 0.45);

                gradUV = float2(hR - hL, hU - hD) / max(2.0 * texel.x, 1e-4);
            }

            // Evaluates Alpine Ridge Sharpening + Runevision Stacked-Fading Phacelle Erosion Filter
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

                float landWeight = smoothstep(0.02, 0.14, hRaw);
                float strength = _ErosionStrength * landWeight;

                // Step 1: Alpine Peak & Arête Sharpening on highland / mountain terrain (prevents flat Voronoi summits!)
                float mtnMask = smoothstep(0.16, 0.56, hRaw);
                float2 posBase = uv + _SeedOffset.xy;
                float3 ridge = AlpineRidgeSpine(posBase, _GullyScale * 0.55);
                float ridgeAmp = (0.14 + 0.10 * _ErosionStrength) * mtnMask;
                // Push mountain crests upward into crisp pyramidal ridges while keeping lowlands untouched
                float hBase = hRaw + (ridge.x - 0.25) * ridgeAmp;
                float2 gradAccumUV = macroGradUV + ridge.yz * ridgeAmp;

                if (strength <= 1e-4 || numOctaves <= 0)
                {
                    erodedHeight = hBase;
                    erodedGradUV = gradAccumUV;
                    drainageMask = 0.0;
                    return;
                }

                // Step 2: Runevision Stacked-Fading Multi-Octave Phacelle Erosion Gullies
                float worldSlopeScale = max(_HeightScale, 0.5) / max(_MeshSize, 1.0);
                // Fade target stays near 0 at mid-elevations and rises toward crisp peaks (never flattens summits!)
                float fadeTarget = saturate((hBase - 0.10) / 0.78) * 1.4 - 0.45;
                float combiMask = 1.0;

                float heightAccum = 0.0;
                float gullyCrease = 0.0;

                float freq = _GullyScale;
                float amp = 0.072 * strength;
                float ridgeSharp = (1.0 - _RidgeRounding) * 0.28;

                for (int i = 0; i < numOctaves; i++)
                {
                    float gradLenUV = length(gradAccumUV);
                    float physicalSlope = gradLenUV * worldSlopeScale;
                    float2 normDir = gradLenUV > 1e-4 ? (gradAccumUV / gradLenUV) : float2(1.0, 0.0);

                    // True physical slope mask: smooth on flat plains, active on hills & mountain flanks
                    float slopeMask = smoothstep(_SlopeThreshold * 0.4, _SlopeThreshold * 2.5, physicalSlope);

                    // Isotropic Phacelle gullies aligned downslope (smaller octaves branch off larger gully walls!)
                    float4 ph = PhacelleNoise(posBase * freq + float2(i * 19.37, i * 11.73), normDir, 1.0, 0.25, _GullyNormalization);

                    // C-infinity smooth ridge-sharpening harmonic: crisp ridges + concave gullies, zero discontinuities
                    float c = ph.x;
                    float s = ph.y;
                    float shaped = (c + ridgeSharp * (2.0 * c * c - 1.0)) / (1.0 + ridgeSharp);
                    float dShaped = (-s * (1.0 + 4.0 * ridgeSharp * c)) / (1.0 + ridgeSharp);
                    float2 sideVec = float2(-normDir.y, normDir.x);

                    // Stacked fading: blend raw gully toward previous octave's fadeTarget using combiMask
                    float activeMask = combiMask * slopeMask;
                    float fadedGully = lerp(fadeTarget, shaped, activeMask);

                    heightAccum += fadedGully * amp;

                    // Balanced analytical cross-slope derivative matching displaced 3D gully height 1-to-1
                    gradAccumUV += sideVec * (dShaped * amp * freq * TAU * activeMask * 0.28);

                    // Track deep concave gully creases (only where ph.z coherence is strong -> no random dark blobs)
                    gullyCrease += saturate(-fadedGully) * activeMask * saturate(ph.z * 1.4) * (0.45 / (1.0 + i * 0.7));

                    // Handover for next nested octave
                    fadeTarget = fadedGully;
                    float nextMask = pow(saturate(1.0 - abs(shaped) * 0.35), _ErosionDetail) * slopeMask;
                    combiMask = saturate(combiMask * lerp(0.55, 1.0, nextMask));

                    freq *= 2.02;
                    amp *= 0.48;
                }

                erodedHeight = hBase + heightAccum * landWeight;
                erodedGradUV = gradAccumUV;
                drainageMask = saturate(gullyCrease);
            }

            half3 ComputeBathymetryColor(float hOcean)
            {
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
                    // 3 octaves in vertex shader so 3D mountain silhouettes have sharp ridges & carved gullies
                    float hEroded;
                    float2 gUnused;
                    float dUnused;
                    EvaluateRunevisionErosion(IN.uv, 3, hEroded, gUnused, dUnused);

                    // Subtle convex alpine lift makes tall peaks dramatic without distorting low coastal plains
                    float shapedH = hEroded > 0.0
                        ? (hEroded * (1.0 + 0.35 * smoothstep(0.25, 0.85, hEroded)))
                        : hEroded;

                    float disp = shapedH >= 0.0
                        ? (shapedH * _HeightScale)
                        : (shapedH * _SeaFloorScale);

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
                    float3 n2 = normalize(float3(-g2UV.x * gradScale * 0.72, 1.0, -g2UV.y * gradScale * 0.72));

                    if (hEroded <= 0.0)
                    {
                        half3 seaCol = ComputeBathymetryColor(hEroded);
                        float seaShade = 0.88 + 0.16 * saturate(dot(n2, sun));
                        seaCol *= seaShade;
                        float coastInk = smoothstep(-0.014, 0.0, hEroded);
                        seaCol = lerp(seaCol, half3(0.08, 0.22, 0.34), coastInk * 0.45);
                        return half4(seaCol, 1.0);
                    }

                    float ndl = saturate(dot(n2, sun));
                    float hill = 0.72 + 0.36 * ndl;
                    half3 col = albedoTex.rgb * hill * (1.0 - d2 * 0.14);

                    float steep2 = 1.0 - saturate(n2.y);
                    float rock2 = smoothstep(0.20, 0.52, steep2) * smoothstep(0.18, 0.46, hEroded);
                    col = lerp(col, _CliffColor.rgb * hill, rock2 * 0.42);

                    half3 riverCol = half3(0.16, 0.54, 0.86);
                    col = lerp(col, riverCol, smoothstep(0.10, 0.55, riverMask));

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

                // World-space analytical surface normal matching the 3D alpine height curve
                float alpineDerivBoost = 1.0 + 0.45 * smoothstep(0.25, 0.85, hEroded);
                float3 normalWS = normalize(float3(
                    -erodedGradUV.x * gradScale * alpineDerivBoost,
                    1.0,
                    -erodedGradUV.y * gradScale * alpineDerivBoost));
                float slopeSteep = 1.0 - saturate(normalWS.y);

                half3 surfCol = albedoTex.rgb;

                // Exposed granite/cliff rock on steep eroded mountain slopes & gully walls
                float rockFactor = smoothstep(0.16, 0.46, slopeSteep) * smoothstep(0.10, 0.30, hEroded);
                half3 cliffTint = lerp(_CliffColor.rgb, _CliffColor.rgb * half3(1.12, 1.03, 0.90), saturate(1.0 - moisture));
                surfCol = lerp(surfCol, cliffTint, rockFactor * 0.80);

                // Subtle lush valley floor vegetation or arid scree inside deep gullies
                half3 valleyTint = lerp(half3(0.30, 0.27, 0.23), half3(0.16, 0.36, 0.16), moisture);
                surfCol = lerp(surfCol, valleyTint, drainage * 0.24 * (1.0 - snowMask));

                // Alpine snow caps + snow-filled couloirs inside shaded high-altitude gullies
                float effectiveSnow = saturate(snowMask + smoothstep(0.62, 0.90, hEroded) * 0.65 + drainage * smoothstep(0.34, 0.60, hEroded) * 0.35 - rockFactor * 0.48);
                surfCol = lerp(surfCol, _SnowColor.rgb, smoothstep(0.28, 0.66, effectiveSnow));

                // Flowing Voronoi rivers & mountain lakes
                if (riverMask > 0.08)
                {
                    float rm = smoothstep(0.08, 0.55, riverMask);
                    float3 halfVec = normalize(sunDir + viewDir);
                    float riverSpec = pow(saturate(dot(normalWS, halfVec)), 54.0) * 0.32;
                    half3 riverCol = half3(0.12, 0.46, 0.76) + riverSpec.xxx;
                    surfCol = lerp(surfCol, riverCol, rm);
                }

                // Studio directional sunlight + sky hemisphere ambient + subtle gully crevice AO
                float ndl = saturate(dot(normalWS, sunDir));
                float skyHemi = 0.5 + 0.5 * normalWS.y;
                float ao = 1.0 - drainage * 0.22;

                half3 sunLight = half3(1.06, 0.99, 0.89) * ndl;
                half3 skyAmb = lerp(half3(0.26, 0.28, 0.32), half3(0.38, 0.48, 0.62), skyHemi) * 0.70;
                half3 litCol = surfCol * (sunLight + skyAmb) * ao;

                float dist = length(_WorldSpaceCameraPos - IN.positionWS);
                float fog = saturate((dist - 28.0) / 60.0) * 0.30;
                litCol = lerp(litCol, half3(0.58, 0.72, 0.86), fog);

                return half4(litCol, 1.0);
            }
            ENDHLSL
        }
    }
}
