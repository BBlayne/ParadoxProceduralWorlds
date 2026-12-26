using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    /// <summary>
    /// Fast, engine-agnostic, GZip-compressed binary serializer for <see cref="WorldMapData"/> + <see cref="DualMesh"/>
    /// (<c>.pworld</c> format). Preserves exact mesh topology, 3D spherical coordinates, all simulation layers,
    /// manual sculpting/biome edits, metadata, and political/geological records across sessions.
    /// </summary>
    public static class WorldMapSerializer
    {
        private const uint MagicHeader = 0x44525750; // "PWRD"
        private const int FormatVersion = 1;

        public static void SaveToFile(string filePath, WorldMapData data, string seedLabel = "")
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path must not be empty.", nameof(filePath));
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                SaveToStream(fs, data, seedLabel);
            }
        }

        public static WorldMapData LoadFromFile(string filePath, out string seedLabel)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException("Saved world file not found.", filePath);

            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                return LoadFromStream(fs, out seedLabel);
            }
        }

        public static void SaveToStream(Stream stream, WorldMapData data, string seedLabel = "")
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (data == null) throw new ArgumentNullException(nameof(data));

            using (var gzip = new GZipStream(stream, CompressionLevel.Fastest, leaveOpen: true))
            using (var bw = new BinaryWriter(gzip, Encoding.UTF8, leaveOpen: true))
            {
                bw.Write(MagicHeader);
                bw.Write(FormatVersion);
                bw.Write(seedLabel ?? string.Empty);

                WriteConfig(bw, data.Config);
                WriteDualMesh(bw, data.Mesh);
                WriteWorldData(bw, data);
                bw.Flush();
            }
        }

        public static WorldMapData LoadFromStream(Stream stream, out string seedLabel)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));

            using (var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true))
            using (var br = new BinaryReader(gzip, Encoding.UTF8, leaveOpen: true))
            {
                uint magic = br.ReadUInt32();
                if (magic != MagicHeader)
                    throw new InvalidDataException($"Invalid .pworld header (0x{magic:X8}).");

                int version = br.ReadInt32();
                if (version != FormatVersion)
                    throw new InvalidDataException($"Unsupported .pworld format version {version} (expected {FormatVersion}).");

                seedLabel = br.ReadString();
                WorldGenerationConfig config = ReadConfig(br);
                DualMesh.DualMesh mesh = ReadDualMesh(br);
                var data = new WorldMapData(mesh, config);
                ReadWorldData(br, data);
                return data;
            }
        }

        private static void WriteConfig(BinaryWriter bw, WorldGenerationConfig cfg)
        {
            bw.Write(cfg.Seed);
            bw.Write((int)cfg.Preset);
            bw.Write(cfg.WorldWidth);
            bw.Write(cfg.WorldHeight);
            bw.Write(cfg.TargetNumCells);
            bw.Write(cfg.CylindricalWrapX);
            bw.Write(cfg.SphericalGlobe);
            bw.Write(cfg.ConsolidatePolarCaps);
            bw.Write(cfg.PolarCordonLatitude);
            bw.Write((int)cfg.SiteLayout);
            bw.Write(cfg.SiteJitter);
            bw.Write(cfg.LloydRelaxationIterations);
            bw.Write(cfg.NumTectonicPlates);
            bw.Write(cfg.ContinentalPlateRatio);
            bw.Write(cfg.PlateSizeVariance);
            bw.Write(cfg.NumContinents);
            bw.Write(cfg.LandToWaterRatio);
            bw.Write((int)cfg.ContinentDistribution);
            bw.Write(cfg.PlateBoundaryMountainStrength);
            bw.Write(cfg.IslandArcStrength);
            bw.Write(cfg.CoastlineRoughness);
            bw.Write(cfg.AncientOrogenyStrength);
            bw.Write(cfg.AncientOrogenyEpochs);
            bw.Write(cfg.NumHotspots);
            bw.Write(cfg.ElevationNoiseAmplitude);
            bw.Write(cfg.PlateCohesionBias);
            bw.Write(cfg.RainfallIntensity);
            bw.Write(cfg.FluvialErosionStrength);
            bw.Write(cfg.GlaciationIntensity);
            bw.Write(cfg.ArchipelagoDensity);
            bw.Write(cfg.ImpactCraterFrequency);
            bw.Write(cfg.IncludeFantasyResources);
            bw.Write(cfg.TargetLandProvinces);
            bw.Write(cfg.NumCivilizations);
        }

        private static WorldGenerationConfig ReadConfig(BinaryReader br)
        {
            return new WorldGenerationConfig
            {
                Seed = br.ReadInt32(),
                Preset = (WorldPreset)br.ReadInt32(),
                WorldWidth = br.ReadDouble(),
                WorldHeight = br.ReadDouble(),
                TargetNumCells = br.ReadInt32(),
                CylindricalWrapX = br.ReadBoolean(),
                SphericalGlobe = br.ReadBoolean(),
                ConsolidatePolarCaps = br.ReadBoolean(),
                PolarCordonLatitude = br.ReadSingle(),
                SiteLayout = (SiteLayoutMode)br.ReadInt32(),
                SiteJitter = br.ReadDouble(),
                LloydRelaxationIterations = br.ReadInt32(),
                NumTectonicPlates = br.ReadInt32(),
                ContinentalPlateRatio = br.ReadSingle(),
                PlateSizeVariance = br.ReadSingle(),
                NumContinents = br.ReadInt32(),
                LandToWaterRatio = br.ReadSingle(),
                ContinentDistribution = (ContinentDistributionMode)br.ReadInt32(),
                PlateBoundaryMountainStrength = br.ReadSingle(),
                IslandArcStrength = br.ReadSingle(),
                CoastlineRoughness = br.ReadSingle(),
                AncientOrogenyStrength = br.ReadSingle(),
                AncientOrogenyEpochs = br.ReadInt32(),
                NumHotspots = br.ReadInt32(),
                ElevationNoiseAmplitude = br.ReadSingle(),
                PlateCohesionBias = br.ReadSingle(),
                RainfallIntensity = br.ReadSingle(),
                FluvialErosionStrength = br.ReadSingle(),
                GlaciationIntensity = br.ReadSingle(),
                ArchipelagoDensity = br.ReadSingle(),
                ImpactCraterFrequency = br.ReadSingle(),
                IncludeFantasyResources = br.ReadBoolean(),
                TargetLandProvinces = br.ReadInt32(),
                NumCivilizations = br.ReadInt32()
            };
        }

        private static void WriteDualMesh(BinaryWriter bw, DualMesh.DualMesh mesh)
        {
            bw.Write(mesh.WorldWidth);
            bw.Write(mesh.WorldHeight);
            bw.Write(mesh.IsCylindrical);
            bw.Write(mesh.IsSpherical);
            bw.Write(mesh.NumCells);
            bw.Write(mesh.NumTriangles);

            WritePoint2DArray(bw, mesh.CellSites);
            WriteIntArray(bw, mesh.Triangles);
            WriteIntArray(bw, mesh.HalfEdges);
            WriteSByteArray(bw, mesh.HalfEdgeWrapX);
            WritePoint2DArray(bw, mesh.TriangleCentroids);

            if (mesh.IsSpherical)
            {
                WritePoint3DArray(bw, mesh.CellSites3D);
                WritePoint3DArray(bw, mesh.TriangleCentroids3D);
            }
        }

        private static DualMesh.DualMesh ReadDualMesh(BinaryReader br)
        {
            double worldW = br.ReadDouble();
            double worldH = br.ReadDouble();
            bool isCyl = br.ReadBoolean();
            bool isSph = br.ReadBoolean();
            int numCells = br.ReadInt32();
            int numTris = br.ReadInt32();

            Point2D[] cellSites = ReadPoint2DArray(br, numCells);
            int[] triangles = ReadIntArray(br, numTris * 3);
            int[] halfEdges = ReadIntArray(br, numTris * 3);
            sbyte[] wrapX = ReadSByteArray(br, numTris * 3);
            Point2D[] triCentroids = ReadPoint2DArray(br, numTris);

            Point3D[] sites3D = isSph ? ReadPoint3DArray(br, numCells) : null;
            Point3D[] centroids3D = isSph ? ReadPoint3DArray(br, numTris) : null;

            return DualMesh.DualMesh.FromSerializedTopology(
                worldW, worldH, isCyl,
                cellSites, triangles, halfEdges, wrapX, triCentroids,
                sites3D, centroids3D);
        }

        private static void WriteWorldData(BinaryWriter bw, WorldMapData d)
        {
            // Global scalars
            bw.Write(d.NumContinents);
            bw.Write(d.NumMajorIslands);
            bw.Write(d.NumSmallIslands);
            bw.Write(d.NumLakes);
            bw.Write(d.NumWatersheds);
            bw.Write(d.NumRiverEdges);
            bw.Write(d.NumMajorRiverEdges);
            bw.Write(d.NumMinorRiverEdges);
            bw.Write(d.NumDeltaMouths);
            bw.Write(d.NumWetlandCells);
            bw.Write(d.NumLandProvinces);
            bw.Write(d.NumSeaZones);
            bw.Write(d.MaxRiverFlux);
            bw.Write(d.MajorContinentId);
            bw.Write(d.PolarCordonedCellCount);

            // Per-cell arrays
            WriteIntArray(bw, d.CellPlateId);
            WriteEnumByteArray(bw, d.CellCrustType);
            WriteFloatArray(bw, d.CellPlateVelX);
            WriteFloatArray(bw, d.CellPlateVelY);
            WriteIntArray(bw, d.CellContinentId);
            WriteEnumByteArray(bw, d.CellLandmassCategory);
            WriteBoolArray(bw, d.CellIsLand);
            WriteBoolArray(bw, d.CellIsLake);
            WriteIntArray(bw, d.CellCoastDistance);
            WriteFloatArray(bw, d.CellElevation);
            WriteFloatArray(bw, d.CellErosionDelta);
            WriteFloatArray(bw, d.CellAncientOrogeny);
            WriteFloatArray(bw, d.CellHotspotIntensity);
            WriteFloatArray(bw, d.CellVolcanism);
            WriteFloatArray(bw, d.CellImpactIntensity);
            WriteFloatArray(bw, d.CellSoilFertility);
            WriteFloatArray(bw, d.CellArchipelagoDensity);
            WriteEnumByteArray(bw, d.CellPrimaryResource);
            WriteIntArray(bw, d.CellDepositIndex);
            WriteIntArray(bw, d.CellProvinceId);
            WriteIntArray(bw, d.CellStateId);
            WriteIntArray(bw, d.CellRegionId);
            WriteIntArray(bw, d.CellRealmId);
            WriteBoolArray(bw, d.CellIsPolarCordoned);
            WriteFloatArray(bw, d.CellLatitude);
            WriteFloatArray(bw, d.CellTemperature);
            WriteFloatArray(bw, d.CellWindX);
            WriteFloatArray(bw, d.CellWindY);
            WriteFloatArray(bw, d.CellCurrentX);
            WriteFloatArray(bw, d.CellCurrentY);
            WriteFloatArray(bw, d.CellSeaTempAnomaly);
            WriteFloatArray(bw, d.CellRainfall);
            WriteFloatArray(bw, d.CellMoisture);
            WriteFloatArray(bw, d.CellPaleoIce);
            WriteFloatArray(bw, d.CellModernIce);
            WriteFloatArray(bw, d.CellRiverFlux);
            WriteIntArray(bw, d.CellFlowDownstream);
            WriteIntArray(bw, d.CellWatershedId);
            WriteByteArray(bw, d.CellBiomeId);
            WriteFloatArray(bw, d.CellWetlandIntensity);

            // Per-edge arrays
            WriteEnumByteArray(bw, d.EdgePlateBoundary);
            WriteFloatArray(bw, d.EdgeBoundaryStress);
            WriteIntArray(bw, d.EdgeOverridingCell);
            WriteBoolArray(bw, d.EdgeIsAncientSuture);
            WriteBoolArray(bw, d.EdgeIsCoastline);
            WriteFloatArray(bw, d.EdgeRiverFlux);
            WriteByteArray(bw, d.EdgeRiverOrder);

            // Per-triangle arrays
            WriteFloatArray(bw, d.TriangleElevation);

            // Structured tables
            bw.Write(d.NumPlates);
            for (int i = 0; i < d.NumPlates; i++)
            {
                var p = d.Plates[i];
                bw.Write(p.Id);
                bw.Write((byte)p.SizeTier);
                bw.Write((byte)p.DominantCrust);
                bw.Write(p.SeedCell);
                bw.Write(p.CellCount);
                bw.Write(p.ContinentalCellFraction);
                bw.Write(p.EulerPoleX);
                bw.Write(p.EulerPoleY);
                bw.Write(p.EulerPoleZ);
                bw.Write(p.AngularVelocity);
                bw.Write(p.DriftX);
                bw.Write(p.DriftY);
                bw.Write(p.Speed);
                bw.Write(p.BaseElevation);
            }

            bw.Write(d.NumHotspots);
            for (int i = 0; i < d.NumHotspots; i++)
            {
                var h = d.Hotspots[i];
                bw.Write(h.Id);
                bw.Write(h.PlumeCell);
                bw.Write(h.PlumePosition.X);
                bw.Write(h.PlumePosition.Y);
                bw.Write(h.PlateId);
                bw.Write(h.IsOceanic);
                int tc = h.TrackCells != null ? h.TrackCells.Length : 0;
                bw.Write(tc);
                for (int k = 0; k < tc; k++) bw.Write(h.TrackCells[k]);
                int tp = h.TrackPositions != null ? h.TrackPositions.Length : 0;
                bw.Write(tp);
                for (int k = 0; k < tp; k++)
                {
                    bw.Write(h.TrackPositions[k].X);
                    bw.Write(h.TrackPositions[k].Y);
                }
            }

            bw.Write(d.NumLandmasses);
            for (int i = 0; i < d.NumLandmasses; i++)
            {
                var lm = d.Landmasses[i];
                bw.Write(lm.Id);
                bw.Write((byte)lm.Category);
                bw.Write(lm.CellCount);
                bw.Write(lm.ShareOfTotalLand);
                bw.Write(lm.SeedCell);
                bw.Write(lm.IsMajorContinent);
            }

            bw.Write(d.NumImpactCraters);
            for (int i = 0; i < d.NumImpactCraters; i++)
            {
                var c = d.ImpactCraters[i];
                bw.Write(c.Id);
                bw.Write(c.CenterCell);
                bw.Write(c.Position.X);
                bw.Write(c.Position.Y);
                bw.Write(c.RadiusWorld);
                bw.Write((byte)c.AgeTier);
                bw.Write(c.IsOceanic);
                bw.Write(c.MineralEnrichment);
            }

            bw.Write(d.NumVolcanoes);
            for (int i = 0; i < d.NumVolcanoes; i++)
            {
                var v = d.Volcanoes[i];
                bw.Write(v.Id);
                bw.Write(v.CellId);
                bw.Write(v.Position.X);
                bw.Write(v.Position.Y);
                bw.Write((byte)v.Type);
                bw.Write(v.Activity);
            }

            bw.Write(d.NumResourceDeposits);
            for (int i = 0; i < d.NumResourceDeposits; i++)
            {
                var r = d.ResourceDeposits[i];
                bw.Write(r.Id);
                bw.Write(r.CellId);
                bw.Write(r.Position.X);
                bw.Write(r.Position.Y);
                bw.Write((byte)r.Type);
                bw.Write((byte)r.Category);
                bw.Write(r.Richness);
                bw.Write(r.Origin ?? string.Empty);
            }

            bw.Write(d.NumMicroIslands);
            for (int i = 0; i < d.NumMicroIslands; i++)
            {
                var mi = d.MicroIslands[i];
                bw.Write(mi.CellId);
                bw.Write(mi.Center.X);
                bw.Write(mi.Center.Y);
                bw.Write(mi.RadiusX);
                bw.Write(mi.RadiusY);
                bw.Write(mi.AngleRad);
                bw.Write(mi.Elevation);
                bw.Write(mi.Archetype);
            }

            bw.Write(d.NumProvinces);
            for (int i = 0; i < d.NumProvinces; i++)
            {
                var p = d.Provinces[i];
                bw.Write(p.Id);
                bw.Write(p.Name ?? string.Empty);
                bw.Write(p.IsSeaZone);
                bw.Write(p.IsLake);
                bw.Write(p.IsImpassable);
                bw.Write(p.IsPolarCap);
                bw.Write(p.LandmassId);
                bw.Write(p.StateId);
                bw.Write(p.RegionId);
                bw.Write(p.RealmId);
                bw.Write(p.CapitalCell);
                bw.Write(p.CapitalPos.X);
                bw.Write(p.CapitalPos.Y);
                bw.Write(p.CellCount);
                bw.Write(p.AvgFertility);
                bw.Write(p.AvgElevation);
                bw.Write(p.Development);
                bw.Write(p.CradleScore);
                bw.Write((byte)p.DominantBiome);
                bw.Write((byte)p.TradeGood);
                bw.Write(p.HasRiver);
                bw.Write(p.HasCoast);
                int nc = p.NeighborProvinceIds != null ? p.NeighborProvinceIds.Length : 0;
                bw.Write(nc);
                for (int k = 0; k < nc; k++) bw.Write(p.NeighborProvinceIds[k]);
            }

            bw.Write(d.NumStates);
            for (int i = 0; i < d.NumStates; i++)
            {
                var s = d.States[i];
                bw.Write(s.Id);
                bw.Write(s.Name ?? string.Empty);
                bw.Write(s.RegionId);
                bw.Write(s.CapitalProvinceId);
                bw.Write(s.CapitalPos.X);
                bw.Write(s.CapitalPos.Y);
                bw.Write(s.ProvinceCount);
                bw.Write(s.CellCount);
                bw.Write(s.TotalDevelopment);
            }

            bw.Write(d.NumRegions);
            for (int i = 0; i < d.NumRegions; i++)
            {
                var r = d.Regions[i];
                bw.Write(r.Id);
                bw.Write(r.Name ?? string.Empty);
                bw.Write(r.LandmassId);
                bw.Write(r.CapitalStateId);
                bw.Write(r.CapitalPos.X);
                bw.Write(r.CapitalPos.Y);
                bw.Write(r.StateCount);
                bw.Write(r.ProvinceCount);
                bw.Write(r.CellCount);
            }

            bw.Write(d.NumRealms);
            for (int i = 0; i < d.NumRealms; i++)
            {
                var r = d.Realms[i];
                bw.Write(r.Id);
                bw.Write(r.Name ?? string.Empty);
                bw.Write(r.CapitalProvinceId);
                bw.Write(r.CapitalCell);
                bw.Write(r.CapitalPos.X);
                bw.Write(r.CapitalPos.Y);
                bw.Write(r.ProvinceCount);
                bw.Write(r.CellCount);
                bw.Write(r.TotalDevelopment);
                bw.Write(r.GgsPowerScore);
                bw.Write(r.CradleSummary ?? string.Empty);
            }

            bw.Write(d.NumStraits);
            for (int i = 0; i < d.NumStraits; i++)
            {
                var s = d.Straits[i];
                bw.Write(s.Id);
                bw.Write(s.Name ?? string.Empty);
                bw.Write(s.CellA);
                bw.Write(s.CellB);
                bw.Write(s.PosA.X);
                bw.Write(s.PosA.Y);
                bw.Write(s.PosB.X);
                bw.Write(s.PosB.Y);
                bw.Write(s.ProvinceA);
                bw.Write(s.ProvinceB);
                bw.Write(s.LandmassA);
                bw.Write(s.LandmassB);
                bw.Write(s.WaterCellsWide);
            }
        }

        private static void ReadWorldData(BinaryReader br, WorldMapData d)
        {
            d.NumContinents = br.ReadInt32();
            d.NumMajorIslands = br.ReadInt32();
            d.NumSmallIslands = br.ReadInt32();
            d.NumLakes = br.ReadInt32();
            d.NumWatersheds = br.ReadInt32();
            d.NumRiverEdges = br.ReadInt32();
            d.NumMajorRiverEdges = br.ReadInt32();
            d.NumMinorRiverEdges = br.ReadInt32();
            d.NumDeltaMouths = br.ReadInt32();
            d.NumWetlandCells = br.ReadInt32();
            d.NumLandProvinces = br.ReadInt32();
            d.NumSeaZones = br.ReadInt32();
            d.MaxRiverFlux = br.ReadSingle();
            d.MajorContinentId = br.ReadInt32();
            d.PolarCordonedCellCount = br.ReadInt32();

            ReadIntArrayInto(br, d.CellPlateId);
            ReadEnumByteArrayInto(br, d.CellCrustType);
            ReadFloatArrayInto(br, d.CellPlateVelX);
            ReadFloatArrayInto(br, d.CellPlateVelY);
            ReadIntArrayInto(br, d.CellContinentId);
            ReadEnumByteArrayInto(br, d.CellLandmassCategory);
            ReadBoolArrayInto(br, d.CellIsLand);
            ReadBoolArrayInto(br, d.CellIsLake);
            ReadIntArrayInto(br, d.CellCoastDistance);
            ReadFloatArrayInto(br, d.CellElevation);
            ReadFloatArrayInto(br, d.CellErosionDelta);
            ReadFloatArrayInto(br, d.CellAncientOrogeny);
            ReadFloatArrayInto(br, d.CellHotspotIntensity);
            ReadFloatArrayInto(br, d.CellVolcanism);
            ReadFloatArrayInto(br, d.CellImpactIntensity);
            ReadFloatArrayInto(br, d.CellSoilFertility);
            ReadFloatArrayInto(br, d.CellArchipelagoDensity);
            ReadEnumByteArrayInto(br, d.CellPrimaryResource);
            ReadIntArrayInto(br, d.CellDepositIndex);
            ReadIntArrayInto(br, d.CellProvinceId);
            ReadIntArrayInto(br, d.CellStateId);
            ReadIntArrayInto(br, d.CellRegionId);
            ReadIntArrayInto(br, d.CellRealmId);
            ReadBoolArrayInto(br, d.CellIsPolarCordoned);
            ReadFloatArrayInto(br, d.CellLatitude);
            ReadFloatArrayInto(br, d.CellTemperature);
            ReadFloatArrayInto(br, d.CellWindX);
            ReadFloatArrayInto(br, d.CellWindY);
            ReadFloatArrayInto(br, d.CellCurrentX);
            ReadFloatArrayInto(br, d.CellCurrentY);
            ReadFloatArrayInto(br, d.CellSeaTempAnomaly);
            ReadFloatArrayInto(br, d.CellRainfall);
            ReadFloatArrayInto(br, d.CellMoisture);
            ReadFloatArrayInto(br, d.CellPaleoIce);
            ReadFloatArrayInto(br, d.CellModernIce);
            ReadFloatArrayInto(br, d.CellRiverFlux);
            ReadIntArrayInto(br, d.CellFlowDownstream);
            ReadIntArrayInto(br, d.CellWatershedId);
            ReadByteArrayInto(br, d.CellBiomeId);
            ReadFloatArrayInto(br, d.CellWetlandIntensity);

            ReadEnumByteArrayInto(br, d.EdgePlateBoundary);
            ReadFloatArrayInto(br, d.EdgeBoundaryStress);
            ReadIntArrayInto(br, d.EdgeOverridingCell);
            ReadBoolArrayInto(br, d.EdgeIsAncientSuture);
            ReadBoolArrayInto(br, d.EdgeIsCoastline);
            ReadFloatArrayInto(br, d.EdgeRiverFlux);
            ReadByteArrayInto(br, d.EdgeRiverOrder);

            ReadFloatArrayInto(br, d.TriangleElevation);

            int numPlates = br.ReadInt32();
            var plates = new TectonicPlate[numPlates];
            for (int i = 0; i < numPlates; i++)
            {
                plates[i] = new TectonicPlate
                {
                    Id = br.ReadInt32(),
                    SizeTier = (PlateSizeTier)br.ReadByte(),
                    DominantCrust = (CrustType)br.ReadByte(),
                    SeedCell = br.ReadInt32(),
                    CellCount = br.ReadInt32(),
                    ContinentalCellFraction = br.ReadSingle(),
                    EulerPoleX = br.ReadDouble(),
                    EulerPoleY = br.ReadDouble(),
                    EulerPoleZ = br.ReadDouble(),
                    AngularVelocity = br.ReadDouble(),
                    DriftX = br.ReadDouble(),
                    DriftY = br.ReadDouble(),
                    Speed = br.ReadSingle(),
                    BaseElevation = br.ReadSingle()
                };
            }
            d.Plates = plates;

            int numHotspots = br.ReadInt32();
            var hotspots = new HotspotTrack[numHotspots];
            for (int i = 0; i < numHotspots; i++)
            {
                var h = new HotspotTrack
                {
                    Id = br.ReadInt32(),
                    PlumeCell = br.ReadInt32(),
                    PlumePosition = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    PlateId = br.ReadInt32(),
                    IsOceanic = br.ReadBoolean()
                };
                int tc = br.ReadInt32();
                h.TrackCells = ReadIntArray(br, tc);
                int tp = br.ReadInt32();
                h.TrackPositions = ReadPoint2DArray(br, tp);
                hotspots[i] = h;
            }
            d.Hotspots = hotspots;

            int numLandmasses = br.ReadInt32();
            var landmasses = new LandmassInfo[numLandmasses];
            for (int i = 0; i < numLandmasses; i++)
            {
                landmasses[i] = new LandmassInfo
                {
                    Id = br.ReadInt32(),
                    Category = (LandmassCategory)br.ReadByte(),
                    CellCount = br.ReadInt32(),
                    ShareOfTotalLand = br.ReadSingle(),
                    SeedCell = br.ReadInt32(),
                    IsMajorContinent = br.ReadBoolean()
                };
            }
            d.Landmasses = landmasses;

            int numCraters = br.ReadInt32();
            var craters = new ImpactCrater[numCraters];
            for (int i = 0; i < numCraters; i++)
            {
                craters[i] = new ImpactCrater
                {
                    Id = br.ReadInt32(),
                    CenterCell = br.ReadInt32(),
                    Position = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    RadiusWorld = br.ReadSingle(),
                    AgeTier = (CraterAgeTier)br.ReadByte(),
                    IsOceanic = br.ReadBoolean(),
                    MineralEnrichment = br.ReadSingle()
                };
            }
            d.ImpactCraters = craters;

            int numVolc = br.ReadInt32();
            var volcanoes = new VolcanoSite[numVolc];
            for (int i = 0; i < numVolc; i++)
            {
                volcanoes[i] = new VolcanoSite
                {
                    Id = br.ReadInt32(),
                    CellId = br.ReadInt32(),
                    Position = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    Type = (VolcanoType)br.ReadByte(),
                    Activity = br.ReadSingle()
                };
            }
            d.Volcanoes = volcanoes;

            int numRes = br.ReadInt32();
            var deposits = new ResourceDeposit[numRes];
            for (int i = 0; i < numRes; i++)
            {
                deposits[i] = new ResourceDeposit
                {
                    Id = br.ReadInt32(),
                    CellId = br.ReadInt32(),
                    Position = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    Type = (ResourceType)br.ReadByte(),
                    Category = (ResourceCategory)br.ReadByte(),
                    Richness = br.ReadByte(),
                    Origin = br.ReadString()
                };
            }
            d.ResourceDeposits = deposits;

            int numMicro = br.ReadInt32();
            var micro = new MicroIsland[numMicro];
            for (int i = 0; i < numMicro; i++)
            {
                micro[i] = new MicroIsland
                {
                    CellId = br.ReadInt32(),
                    Center = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    RadiusX = br.ReadSingle(),
                    RadiusY = br.ReadSingle(),
                    AngleRad = br.ReadSingle(),
                    Elevation = br.ReadSingle(),
                    Archetype = br.ReadByte()
                };
            }
            d.MicroIslands = micro;

            int numProv = br.ReadInt32();
            var provs = new ProvinceInfo[numProv];
            for (int i = 0; i < numProv; i++)
            {
                var p = new ProvinceInfo
                {
                    Id = br.ReadInt32(),
                    Name = br.ReadString(),
                    IsSeaZone = br.ReadBoolean(),
                    IsLake = br.ReadBoolean(),
                    IsImpassable = br.ReadBoolean(),
                    IsPolarCap = br.ReadBoolean(),
                    LandmassId = br.ReadInt32(),
                    StateId = br.ReadInt32(),
                    RegionId = br.ReadInt32(),
                    RealmId = br.ReadInt32(),
                    CapitalCell = br.ReadInt32(),
                    CapitalPos = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    CellCount = br.ReadInt32(),
                    AvgFertility = br.ReadSingle(),
                    AvgElevation = br.ReadSingle(),
                    Development = br.ReadSingle(),
                    CradleScore = br.ReadSingle(),
                    DominantBiome = (BiomeType)br.ReadByte(),
                    TradeGood = (ResourceType)br.ReadByte(),
                    HasRiver = br.ReadBoolean(),
                    HasCoast = br.ReadBoolean()
                };
                int nc = br.ReadInt32();
                p.NeighborProvinceIds = ReadIntArray(br, nc);
                provs[i] = p;
            }
            d.Provinces = provs;

            int numStates = br.ReadInt32();
            var states = new StateInfo[numStates];
            for (int i = 0; i < numStates; i++)
            {
                states[i] = new StateInfo
                {
                    Id = br.ReadInt32(),
                    Name = br.ReadString(),
                    RegionId = br.ReadInt32(),
                    CapitalProvinceId = br.ReadInt32(),
                    CapitalPos = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    ProvinceCount = br.ReadInt32(),
                    CellCount = br.ReadInt32(),
                    TotalDevelopment = br.ReadSingle()
                };
            }
            d.States = states;

            int numRegions = br.ReadInt32();
            var regions = new RegionInfo[numRegions];
            for (int i = 0; i < numRegions; i++)
            {
                regions[i] = new RegionInfo
                {
                    Id = br.ReadInt32(),
                    Name = br.ReadString(),
                    LandmassId = br.ReadInt32(),
                    CapitalStateId = br.ReadInt32(),
                    CapitalPos = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    StateCount = br.ReadInt32(),
                    ProvinceCount = br.ReadInt32(),
                    CellCount = br.ReadInt32()
                };
            }
            d.Regions = regions;

            int numRealms = br.ReadInt32();
            var realms = new RealmInfo[numRealms];
            for (int i = 0; i < numRealms; i++)
            {
                realms[i] = new RealmInfo
                {
                    Id = br.ReadInt32(),
                    Name = br.ReadString(),
                    CapitalProvinceId = br.ReadInt32(),
                    CapitalCell = br.ReadInt32(),
                    CapitalPos = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    ProvinceCount = br.ReadInt32(),
                    CellCount = br.ReadInt32(),
                    TotalDevelopment = br.ReadSingle(),
                    GgsPowerScore = br.ReadSingle(),
                    CradleSummary = br.ReadString()
                };
            }
            d.Realms = realms;

            int numStraits = br.ReadInt32();
            var straits = new MaritimeStrait[numStraits];
            for (int i = 0; i < numStraits; i++)
            {
                straits[i] = new MaritimeStrait
                {
                    Id = br.ReadInt32(),
                    Name = br.ReadString(),
                    CellA = br.ReadInt32(),
                    CellB = br.ReadInt32(),
                    PosA = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    PosB = new Point2D(br.ReadDouble(), br.ReadDouble()),
                    ProvinceA = br.ReadInt32(),
                    ProvinceB = br.ReadInt32(),
                    LandmassA = br.ReadInt32(),
                    LandmassB = br.ReadInt32(),
                    WaterCellsWide = br.ReadByte()
                };
            }
            d.Straits = straits;
        }

        #region Fast Bulk Array Helpers

        private static void WriteIntArray(BinaryWriter bw, int[] arr)
        {
            var bytes = new byte[arr.Length * sizeof(int)];
            Buffer.BlockCopy(arr, 0, bytes, 0, bytes.Length);
            bw.Write(bytes);
        }

        private static int[] ReadIntArray(BinaryReader br, int count)
        {
            var arr = new int[count];
            ReadIntArrayInto(br, arr);
            return arr;
        }

        private static void ReadIntArrayInto(BinaryReader br, int[] arr)
        {
            if (arr.Length == 0) return;
            byte[] bytes = br.ReadBytes(arr.Length * sizeof(int));
            Buffer.BlockCopy(bytes, 0, arr, 0, bytes.Length);
        }

        private static void WriteFloatArray(BinaryWriter bw, float[] arr)
        {
            var bytes = new byte[arr.Length * sizeof(float)];
            Buffer.BlockCopy(arr, 0, bytes, 0, bytes.Length);
            bw.Write(bytes);
        }

        private static void ReadFloatArrayInto(BinaryReader br, float[] arr)
        {
            if (arr.Length == 0) return;
            byte[] bytes = br.ReadBytes(arr.Length * sizeof(float));
            Buffer.BlockCopy(bytes, 0, arr, 0, bytes.Length);
        }

        private static void WriteByteArray(BinaryWriter bw, byte[] arr) => bw.Write(arr);

        private static void ReadByteArrayInto(BinaryReader br, byte[] arr)
        {
            if (arr.Length == 0) return;
            byte[] bytes = br.ReadBytes(arr.Length);
            Buffer.BlockCopy(bytes, 0, arr, 0, bytes.Length);
        }

        private static void WriteSByteArray(BinaryWriter bw, sbyte[] arr)
        {
            var bytes = new byte[arr.Length];
            Buffer.BlockCopy(arr, 0, bytes, 0, bytes.Length);
            bw.Write(bytes);
        }

        private static sbyte[] ReadSByteArray(BinaryReader br, int count)
        {
            var arr = new sbyte[count];
            if (count == 0) return arr;
            byte[] bytes = br.ReadBytes(count);
            Buffer.BlockCopy(bytes, 0, arr, 0, bytes.Length);
            return arr;
        }

        private static void WriteBoolArray(BinaryWriter bw, bool[] arr)
        {
            var bytes = new byte[arr.Length];
            for (int i = 0; i < arr.Length; i++) bytes[i] = arr[i] ? (byte)1 : (byte)0;
            bw.Write(bytes);
        }

        private static void ReadBoolArrayInto(BinaryReader br, bool[] arr)
        {
            if (arr.Length == 0) return;
            byte[] bytes = br.ReadBytes(arr.Length);
            for (int i = 0; i < arr.Length; i++) arr[i] = bytes[i] != 0;
        }

        private static void WriteEnumByteArray<T>(BinaryWriter bw, T[] arr) where T : unmanaged
        {
            var bytes = new byte[arr.Length];
            Buffer.BlockCopy(arr, 0, bytes, 0, bytes.Length);
            bw.Write(bytes);
        }

        private static void ReadEnumByteArrayInto<T>(BinaryReader br, T[] arr) where T : unmanaged
        {
            if (arr.Length == 0) return;
            byte[] bytes = br.ReadBytes(arr.Length);
            Buffer.BlockCopy(bytes, 0, arr, 0, bytes.Length);
        }

        private static void WritePoint2DArray(BinaryWriter bw, Point2D[] arr)
        {
            for (int i = 0; i < arr.Length; i++)
            {
                bw.Write(arr[i].X);
                bw.Write(arr[i].Y);
            }
        }

        private static Point2D[] ReadPoint2DArray(BinaryReader br, int count)
        {
            var arr = new Point2D[count];
            for (int i = 0; i < count; i++)
                arr[i] = new Point2D(br.ReadDouble(), br.ReadDouble());
            return arr;
        }

        private static void WritePoint3DArray(BinaryWriter bw, Point3D[] arr)
        {
            for (int i = 0; i < arr.Length; i++)
            {
                bw.Write(arr[i].X);
                bw.Write(arr[i].Y);
                bw.Write(arr[i].Z);
            }
        }

        private static Point3D[] ReadPoint3DArray(BinaryReader br, int count)
        {
            var arr = new Point3D[count];
            for (int i = 0; i < count; i++)
                arr[i] = new Point3D(br.ReadDouble(), br.ReadDouble(), br.ReadDouble());
            return arr;
        }

        #endregion
    }
}
