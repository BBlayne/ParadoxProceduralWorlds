# Procedural World Generator — Project Context

## Project Vision & Target Use Cases

This project generates procedural world maps for multiple target domains:

1. **Paradox Interactive Grand Strategy Modding**: Procedural worlds compatible with mainline Paradox titles — Crusader Kings III, Europa Universalis IV/V, Victoria III, and Hearts of Iron IV (requiring province-scale polygonal regions, clean map-edge wrap-around, and exportable map layers).
2. **Tabletop RPGs (D&D)**: Fully realized fantasy worlds with believable geography, climate, regions, and points of interest for tabletop campaigns.
3. **Fantasy RPG Game Projects (e.g., Project Crow)**: Reusable, rich geographical world data and meshes that can feed downstream game systems.

## Generation Philosophy

- **Hybrid Top-Down + Bottom-Up**: Combine Civilization-style high-level presets and user dials (e.g., "Earth-like", continent distribution modes, land-to-water ratio, tectonic plate counts) with bottom-up emergent, rule-based simulation.
- **Emergent Believability**: Avoid forcing rigid, hand-scripted map outcomes. Prefer generalized geological, hydrological, climatic, and spatial rules that reliably produce interesting, coherent worlds.

## Core Data Model: Barycentric Dual Mesh

The foundational spatial representation is a **barycentric dual mesh** built from distributed 2D sites (Delaunay triangulation + dual Voronoi diagram, with Voronoi vertices optionally relaxed to Delaunay triangle centroids):

- **Delaunay graph**: Sites (vertices), edges connecting neighboring cells, and triangles (dual faces).
- **Voronoi graph**: Polygonal cells (dual of Delaunay vertices), Voronoi vertices (circumcenters or triangle centroids), and half-edges/edges bounding each cell.
- **Map topology**: Support horizontal wrap-around (cylindrical world edge connectivity) so continents, plates, and paths cross the left/right seam seamlessly.
- **Embedded data**: Cells, edges, and vertices carry domain payloads (tectonic plates, elevation, landmass/continent IDs, moisture, temperature, biomes, rivers, political/province regions, etc.).
- **Backend abstraction**: Dual-mesh construction must remain decoupled from any specific triangulation backend (Triangle.NET, Delaunator-style solver, or custom Burst/Jobs implementation) so backends can be benchmarked and swapped without rippling through simulation or rendering code.

## Repository Structure & Tech Stack

- **Engine**: Unity `6000.3.10f1` (Unity 6) project under `ParadoxProceduralWorlds/`.
- **Key Packages**: `com.unity.burst` (1.8.28), `com.unity.inputsystem`, `com.unity.ugui`, `com.unity.test-framework`.
- **Active Pipeline** (`ParadoxProceduralWorlds/Assets/Scripts/ProceduralWorldGen/`):
  - Entry point: `WorldGenerator.GenerateWorld2()`
  - Core flat dual-mesh (`DualMesh/`, `ProceduralWorldGen.DualMesh.asmdef`): `IDelaunayTriangulator`, `DelaunatorTriangulator`, `BurstDelaunatorTriangulator`, `DualMesh`, `DualMeshBuilder` (planar + cylindrical seam welding), `SiteDistributor`, `DualMeshUnityMeshBuilder`
  - World simulation (`Simulation/`, `ProceduralWorldGen.Simulation.asmdef`): `WorldGenerationConfig` (EarthLike, Pangaea, TwinContinents, Archipelago, Custom presets), `WorldMapData` (parallel cell/edge/triangle layers), `TectonicLandmassGenerator` (tectonic plates, convergent/divergent/transform boundary physics, continents, coastlines, orogeny elevation, latitude temperature)
  - Backend adapters (`DualMeshAdapters/`): `TriangleNetDelaunayAdapter` (isolated outside `DualMesh.asmdef` for A/B benchmarking)
  - EditMode tests (`Assets/Tests/Editor/`, `ProceduralWorldGen.DualMesh.Tests.asmdef`): `DualMeshTests`, `TectonicWorldTests`
  - Debug/UI picking: `MapCellDebugHighlight`, `WorldGenUIManager`, `MapUtils`, `TextureGenerator`
- **Legacy / Reference Code** (kept for reference during migration):
  - `PolygonalNodeGraph`, `PolygonalNodeGraphGenerator`, `TNetNodeGraphFactory`, `TriangleNetTriangulator`, `LandmassGenerator` (earlier OOP v2 prototype)
  - `PolygonalMapGenerator.cs` and `WorldGenerator.GenerateWorld()` (v1 direct-TriangleNet pipeline)
  - `OldBlobScripts/` (earlier prototype scripts)
  - `Graph Map Ideas.txt` and `Graph UML.graphml` (early design notes)
- **Geometry Dependencies**:
  - `ParadoxProceduralWorlds/Assets/Scripts/Utilities/Geometry/Triangle-NET-Unity-Port-master/` (C# source port of Triangle.NET currently used by `ProceduralWorldGen`)
  - `ParadoxProceduralWorlds/Assets/GeometryAlgorithms/` (separate third-party wrapper containing its own `TriangleNET.dll` and `MIConvexHull.dll`; largely unused by the v2 pipeline)

## Engineering & Architectural Guidelines

- **Keep domain logic engine-agnostic where practical**: Do not mix debug PNG export, `RenderTexture` rendering, or `UnityEditor` namespaces into core triangulation, dual-mesh construction, or simulation classes.
- **Design for scale**: Paradox-scale and high-detail fantasy worlds need thousands to tens of thousands of cells. Prefer flat, index-based data structures (or half-edge index arrays / Burst-friendly `NativeArray`s) over deep heap-allocated object graphs, avoid `O(N^2)` lookups (like `List.IndexOf` in loops) and avoid per-vertex `Debug.Log` spam in hot loops.
- **Deterministic generation**: Thread explicit seeded RNG instances through site generation, relaxation, and flood-fill/simulation steps rather than relying on global `UnityEngine.Random` state.
- **Narrow backend interface**: Triangulation backends should take raw 2D site coordinates and emit a canonical flat dual-mesh topology (or triangle + half-edge index buffers) rather than leaking library-specific types like `TriangleNet.Mesh` or `BoundedVoronoi`.
