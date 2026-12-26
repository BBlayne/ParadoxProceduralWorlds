using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    public enum MapBrushTool
    {
        None = 0,
        RaiseTerrain = 1,
        LowerTerrain = 2,
        SmoothTerrain = 3,
        PaintLand = 4,
        PaintOcean = 5,
        PaintMountain = 6,
        PaintBiome = 7
    }

    [Serializable]
    public struct MapBrushSettings
    {
        public MapBrushTool Tool;
        /// <summary>Brush radius in canonical map units (e.g. 12..140 on a 2048x1024 globe).</summary>
        public float RadiusWorld;
        /// <summary>Brush intensity per stamp (0.05..1.0).</summary>
        public float Strength;
        /// <summary>Target biome when <see cref="Tool"/> is <see cref="MapBrushTool.PaintBiome"/>.</summary>
        public BiomeType TargetBiome;

        public static MapBrushSettings Default => new MapBrushSettings
        {
            Tool = MapBrushTool.None,
            RadiusWorld = 48f,
            Strength = 0.35f,
            TargetBiome = BiomeType.TemperateForest
        };
    }

    /// <summary>
    /// Engine-agnostic interactive terrain sculpting &amp; biome painting engine operating directly on
    /// <see cref="WorldMapData"/> + <see cref="DualMesh"/>. Features O(brushCells) geodesic/cylindrical
    /// brush queries, stroke-grouped Undo/Redo history, instant coastline/elevation updates during dragging,
    /// and one-click re-simulation of hydrology, rainfall, biomes, straits, and provinces.
    /// </summary>
    public sealed class MapEditEngine
    {
        private struct CellSnapshot
        {
            public int CellId;
            public float Elevation;
            public bool IsLand;
            public bool IsLake;
            public CrustType Crust;
            public byte BiomeId;
            public bool HasManualBiome;
            public byte ManualBiome;
        }

        private sealed class EditStroke
        {
            public readonly Dictionary<int, CellSnapshot> Before = new Dictionary<int, CellSnapshot>(128);
            public readonly Dictionary<int, CellSnapshot> After = new Dictionary<int, CellSnapshot>(128);
        }

        private const int MaxUndoHistory = 64;

        private readonly List<EditStroke> _undoStack = new List<EditStroke>();
        private readonly List<EditStroke> _redoStack = new List<EditStroke>();
        private readonly Dictionary<int, byte> _manualBiomeOverrides = new Dictionary<int, byte>();
        private EditStroke _activeStroke;

        // Scratch buffers for O(brushCells) BFS
        private readonly Queue<int> _bfsQueue = new Queue<int>(256);
        private readonly HashSet<int> _bfsVisited = new HashSet<int>();
        private readonly List<(int CellId, float Weight)> _affected = new List<(int, float)>(256);

        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;
        public int UndoCount => _undoStack.Count;
        public int RedoCount => _redoStack.Count;
        public bool IsDirtySinceResim { get; private set; }

        public void ClearHistory()
        {
            _undoStack.Clear();
            _redoStack.Clear();
            _manualBiomeOverrides.Clear();
            _activeStroke = null;
            IsDirtySinceResim = false;
        }

        public void BeginStroke()
        {
            _activeStroke = new EditStroke();
        }

        public bool EndStroke()
        {
            if (_activeStroke == null) return false;
            bool hadChanges = _activeStroke.Before.Count > 0;
            if (hadChanges)
            {
                _undoStack.Add(_activeStroke);
                if (_undoStack.Count > MaxUndoHistory)
                    _undoStack.RemoveAt(0);
                _redoStack.Clear();
                IsDirtySinceResim = true;
            }
            _activeStroke = null;
            return hadChanges;
        }

        /// <summary>
        /// Applies a single brush stamp centered at <paramref name="centerCell"/>.
        /// Can be called standalone (auto-wraps an undo stroke) or repeatedly between <see cref="BeginStroke"/> and <see cref="EndStroke"/>.
        /// Returns the number of cells modified.
        /// </summary>
        public int ApplyBrush(WorldMapData data, int centerCell, MapBrushSettings settings)
        {
            if (data == null || data.Mesh == null || settings.Tool == MapBrushTool.None)
                return 0;

            DualMesh.DualMesh mesh = data.Mesh;
            if (centerCell < 0 || centerCell >= mesh.NumCells)
                return 0;

            bool autoStroke = _activeStroke == null;
            if (autoStroke) BeginStroke();

            GatherBrushCells(mesh, centerCell, Math.Max(4f, settings.RadiusWorld));
            if (_affected.Count == 0)
            {
                if (autoStroke) EndStroke();
                return 0;
            }

            float strength = Math.Max(0.02f, Math.Min(1.0f, settings.Strength));
            Span<int> neighbors = stackalloc int[64];

            // Precompute smoothed targets for SmoothTerrain so order doesn't bias the brush
            float[] smoothTargets = null;
            if (settings.Tool == MapBrushTool.SmoothTerrain)
            {
                smoothTargets = new float[_affected.Count];
                for (int i = 0; i < _affected.Count; i++)
                {
                    int c = _affected[i].CellId;
                    float sum = data.CellElevation[c] * 2.0f;
                    float wSum = 2.0f;
                    int nc = mesh.GetCellNeighbors(c, neighbors);
                    int lim = Math.Min(nc, neighbors.Length);
                    for (int k = 0; k < lim; k++)
                    {
                        sum += data.CellElevation[neighbors[k]];
                        wSum += 1.0f;
                    }
                    smoothTargets[i] = sum / wSum;
                }
            }

            int modifiedCount = 0;
            for (int i = 0; i < _affected.Count; i++)
            {
                int c = _affected[i].CellId;
                float falloff = _affected[i].Weight;
                float eff = falloff * strength;
                if (eff <= 1e-4f) continue;

                RecordBeforeSnapshot(data, c);

                float oldElev = data.CellElevation[c];
                float newElev = oldElev;
                bool changed = false;

                switch (settings.Tool)
                {
                    case MapBrushTool.RaiseTerrain:
                        newElev = Clamp(oldElev + eff * 0.22f, -1.0f, 1.0f);
                        changed = Math.Abs(newElev - oldElev) > 1e-5f;
                        break;

                    case MapBrushTool.LowerTerrain:
                        newElev = Clamp(oldElev - eff * 0.22f, -1.0f, 1.0f);
                        changed = Math.Abs(newElev - oldElev) > 1e-5f;
                        break;

                    case MapBrushTool.SmoothTerrain:
                        newElev = Clamp(oldElev + (smoothTargets[i] - oldElev) * Math.Min(0.85f, eff * 1.15f), -1.0f, 1.0f);
                        changed = Math.Abs(newElev - oldElev) > 1e-5f;
                        break;

                    case MapBrushTool.PaintLand:
                    {
                        float target = 0.08f + 0.14f * falloff;
                        if (oldElev < target)
                        {
                            newElev = Clamp(oldElev + (target - oldElev) * Math.Min(1.0f, strength * 1.6f + 0.25f), 0.02f, 1.0f);
                            changed = true;
                        }
                        break;
                    }

                    case MapBrushTool.PaintOcean:
                    {
                        float target = -0.10f - 0.28f * falloff;
                        if (oldElev > target)
                        {
                            newElev = Clamp(oldElev + (target - oldElev) * Math.Min(1.0f, strength * 1.6f + 0.25f), -1.0f, -0.02f);
                            changed = true;
                        }
                        break;
                    }

                    case MapBrushTool.PaintMountain:
                    {
                        float target = 0.42f + 0.56f * falloff;
                        if (oldElev < target)
                        {
                            newElev = Clamp(oldElev + (target - oldElev) * Math.Min(1.0f, eff * 1.35f + 0.15f), 0.05f, 1.0f);
                            changed = true;
                        }
                        break;
                    }

                    case MapBrushTool.PaintBiome:
                    {
                        if (data.CellIsLand[c] && !data.CellIsLake[c] && falloff > 0.25f)
                        {
                            byte targetB = (byte)settings.TargetBiome;
                            if (targetB != (byte)BiomeType.Ocean && targetB != (byte)BiomeType.Lake)
                            {
                                data.CellBiomeId[c] = targetB;
                                _manualBiomeOverrides[c] = targetB;
                                changed = true;
                            }
                        }
                        break;
                    }
                }

                if (changed && settings.Tool != MapBrushTool.PaintBiome)
                {
                    ApplyElevationAndQuickClassify(data, c, newElev);
                }

                if (changed)
                {
                    RecordAfterSnapshot(data, c);
                    modifiedCount++;
                }
            }

            if (modifiedCount > 0)
            {
                RefreshLocalEdgesAndTriangles(data, _affected);
            }

            if (autoStroke) EndStroke();
            return modifiedCount;
        }

        public bool Undo(WorldMapData data)
        {
            if (data == null || _undoStack.Count == 0) return false;
            EditStroke stroke = _undoStack[_undoStack.Count - 1];
            _undoStack.RemoveAt(_undoStack.Count - 1);

            ApplySnapshots(data, stroke.Before);
            _redoStack.Add(stroke);
            IsDirtySinceResim = true;
            return true;
        }

        public bool Redo(WorldMapData data)
        {
            if (data == null || _redoStack.Count == 0) return false;
            EditStroke stroke = _redoStack[_redoStack.Count - 1];
            _redoStack.RemoveAt(_redoStack.Count - 1);

            ApplySnapshots(data, stroke.After);
            _undoStack.Add(stroke);
            IsDirtySinceResim = true;
            return true;
        }

        /// <summary>
        /// Re-runs downstream emergent simulation passes after manual sculpting so coastlines, continents,
        /// ocean currents, rainfall/rain-shadows, Priority-Flood lakes, Strahler Voronoi rivers, biomes,
        /// maritime straits, and natural-border provinces stay 100% consistent with the sculpted terrain.
        /// </summary>
        public void RecomputeGeography(WorldMapData data, bool preserveManualBiomes = true)
        {
            if (data == null || data.Mesh == null) return;

            // Keep elevations clean and clamp ocean/land flags consistent before re-simulating
            for (int c = 0; c < data.NumCells; c++)
            {
                bool land = data.CellElevation[c] >= 0f;
                data.CellIsLand[c] = land;
                data.CellIsLake[c] = false;
                if (land)
                {
                    if (data.CellElevation[c] < 0.01f) data.CellElevation[c] = 0.01f;
                    data.CellCrustType[c] = CrustType.Continental;
                }
                else
                {
                    if (data.CellElevation[c] > -0.01f) data.CellElevation[c] = -0.01f;
                }
            }

            TectonicLandmassGenerator.RefreshLandmassesCoastlinesAndClimate(data);
            ClimateAndHydrologySimulator.RunClimateAndRainfall(data);
            ClimateAndHydrologySimulator.RunHydrologyAndBiomes(data);
            PoliticalGeographyGenerator.RunProvincesAndRealmsStage(data);

            if (preserveManualBiomes && _manualBiomeOverrides.Count > 0)
            {
                foreach (var kv in _manualBiomeOverrides)
                {
                    int c = kv.Key;
                    if (c >= 0 && c < data.NumCells && data.CellIsLand[c] && !data.CellIsLake[c])
                        data.CellBiomeId[c] = kv.Value;
                }
            }

            IsDirtySinceResim = false;
        }

        private void ApplyElevationAndQuickClassify(WorldMapData data, int c, float newElev)
        {
            data.CellElevation[c] = newElev;
            bool wasLand = data.CellIsLand[c];
            bool isLand = newElev >= 0f;
            data.CellIsLand[c] = isLand;

            if (isLand)
            {
                data.CellIsLake[c] = false;
                data.CellCrustType[c] = CrustType.Continental;
                if (newElev >= 0.64f)
                {
                    data.CellBiomeId[c] = (byte)BiomeType.AlpineMountain;
                }
                else if (!wasLand || data.CellBiomeId[c] == (byte)BiomeType.Ocean || data.CellBiomeId[c] == (byte)BiomeType.Lake)
                {
                    // Instant plausible biome preview until user runs full Re-Simulate
                    float absLat = Math.Abs(data.CellLatitude[c]);
                    if (absLat > 0.78f) data.CellBiomeId[c] = (byte)BiomeType.Tundra;
                    else if (absLat > 0.60f) data.CellBiomeId[c] = (byte)BiomeType.BorealForest;
                    else if (absLat < 0.25f) data.CellBiomeId[c] = (byte)BiomeType.TropicalRainforest;
                    else data.CellBiomeId[c] = (byte)BiomeType.TemperateForest;
                }
            }
            else
            {
                data.CellIsLake[c] = false;
                data.CellBiomeId[c] = (byte)BiomeType.Ocean;
                if (newElev < -0.35f)
                    data.CellCrustType[c] = CrustType.Oceanic;
            }
        }

        private void RecordBeforeSnapshot(WorldMapData data, int c)
        {
            if (_activeStroke == null || _activeStroke.Before.ContainsKey(c)) return;
            bool hasManual = _manualBiomeOverrides.TryGetValue(c, out byte manualB);
            _activeStroke.Before[c] = new CellSnapshot
            {
                CellId = c,
                Elevation = data.CellElevation[c],
                IsLand = data.CellIsLand[c],
                IsLake = data.CellIsLake[c],
                Crust = data.CellCrustType[c],
                BiomeId = data.CellBiomeId[c],
                HasManualBiome = hasManual,
                ManualBiome = manualB
            };
        }

        private void RecordAfterSnapshot(WorldMapData data, int c)
        {
            if (_activeStroke == null) return;
            bool hasManual = _manualBiomeOverrides.TryGetValue(c, out byte manualB);
            _activeStroke.After[c] = new CellSnapshot
            {
                CellId = c,
                Elevation = data.CellElevation[c],
                IsLand = data.CellIsLand[c],
                IsLake = data.CellIsLake[c],
                Crust = data.CellCrustType[c],
                BiomeId = data.CellBiomeId[c],
                HasManualBiome = hasManual,
                ManualBiome = manualB
            };
        }

        private void ApplySnapshots(WorldMapData data, Dictionary<int, CellSnapshot> snaps)
        {
            var touched = new List<(int, float)>(snaps.Count);
            foreach (var kv in snaps)
            {
                CellSnapshot s = kv.Value;
                int c = s.CellId;
                if (c < 0 || c >= data.NumCells) continue;

                data.CellElevation[c] = s.Elevation;
                data.CellIsLand[c] = s.IsLand;
                data.CellIsLake[c] = s.IsLake;
                data.CellCrustType[c] = s.Crust;
                data.CellBiomeId[c] = s.BiomeId;

                if (s.HasManualBiome) _manualBiomeOverrides[c] = s.ManualBiome;
                else _manualBiomeOverrides.Remove(c);

                touched.Add((c, 1f));
            }
            RefreshLocalEdgesAndTriangles(data, touched);
        }

        private static void RefreshLocalEdgesAndTriangles(WorldMapData data, List<(int CellId, float Weight)> touched)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            Span<int> edges = stackalloc int[64];
            Span<int> tris = stackalloc int[64];

            for (int i = 0; i < touched.Count; i++)
            {
                int c = touched[i].CellId;
                int ec = mesh.GetCellEdges(c, edges);
                int elim = Math.Min(ec, edges.Length);
                for (int k = 0; k < elim; k++)
                {
                    int eId = edges[k];
                    mesh.GetEdgeCells(eId, out int cA, out int cB);
                    data.EdgeIsCoastline[eId] = data.CellIsLand[cA] != data.CellIsLand[cB];
                }

                int tc = mesh.GetCellTriangles(c, tris);
                int tlim = Math.Min(tc, tris.Length);
                for (int k = 0; k < tlim; k++)
                {
                    int t = tris[k];
                    mesh.GetTriangleCells(t, out int a, out int b, out int d);
                    data.TriangleElevation[t] = (data.CellElevation[a] + data.CellElevation[b] + data.CellElevation[d]) / 3.0f;
                }
            }
        }

        private void GatherBrushCells(DualMesh.DualMesh mesh, int centerCell, float radiusWorld)
        {
            _bfsQueue.Clear();
            _bfsVisited.Clear();
            _affected.Clear();

            bool spherical = mesh.IsSpherical && mesh.CellSites3D != null;
            double radiusRad = (radiusWorld / Math.Max(1.0, mesh.WorldHeight)) * Math.PI;
            double minCos = Math.Cos(Math.Min(Math.PI * 0.45, radiusRad));
            double halfW = mesh.WorldWidth * 0.5;
            double r2 = (double)radiusWorld * radiusWorld;

            Point3D c3 = spherical ? mesh.CellSites3D[centerCell] : default;
            Point2D c2 = mesh.CellSites[centerCell];

            _bfsVisited.Add(centerCell);
            _bfsQueue.Enqueue(centerCell);
            Span<int> neighbors = stackalloc int[64];

            while (_bfsQueue.Count > 0)
            {
                int cur = _bfsQueue.Dequeue();
                float normDist;
                if (spherical)
                {
                    Point3D p3 = mesh.CellSites3D[cur];
                    double dot = Math.Max(-1.0, Math.Min(1.0, c3.X * p3.X + c3.Y * p3.Y + c3.Z * p3.Z));
                    if (dot < minCos) continue;
                    double ang = Math.Acos(dot);
                    normDist = (float)(ang / Math.Max(1e-6, radiusRad));
                }
                else
                {
                    Point2D p2 = mesh.CellSites[cur];
                    double dx = p2.X - c2.X;
                    if (mesh.IsCylindrical)
                    {
                        if (dx > halfW) dx -= mesh.WorldWidth;
                        else if (dx < -halfW) dx += mesh.WorldWidth;
                    }
                    double dy = p2.Y - c2.Y;
                    double d2 = dx * dx + dy * dy;
                    if (d2 > r2) continue;
                    normDist = (float)(Math.Sqrt(d2) / radiusWorld);
                }

                // Smooth raised-cosine brush falloff: 1 at center -> 0 at radius edge
                float weight = 0.5f * (1.0f + (float)Math.Cos(Math.Min(1.0f, normDist) * Math.PI));
                _affected.Add((cur, weight));

                int nc = mesh.GetCellNeighbors(cur, neighbors);
                int lim = Math.Min(nc, neighbors.Length);
                for (int i = 0; i < lim; i++)
                {
                    int nb = neighbors[i];
                    if (_bfsVisited.Add(nb))
                        _bfsQueue.Enqueue(nb);
                }
            }
        }

        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    }
}
