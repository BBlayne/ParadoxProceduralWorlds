using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Zoom-responsive cartographic atlas labels projected cleanly onto the Screen Space Overlay canvas
/// across all 4 projection modes (Equirectangular, Equal Earth, Goode Homolosine, and 3D Interactive Globe).
///
/// Tiered decluttering by zoom level:
/// - Zoomed out (0.00+): Sovereign Realms (with crisp subtle outline/shadow)
/// - Mid-zoom   (0.18+): Realm Capitals (★), Regions, and Strategic Maritime Straits
/// - Zoomed in  (0.45+): Major Provinces (decluttered by minimum screen-space distance so labels never stack)
/// On the 3D Globe, back-hemisphere labels are automatically hidden smoothly at the horizon.
/// </summary>
public class WorldMapLabelManager : MonoBehaviour
{
    private enum LabelTier : byte
    {
        Realm = 0,
        Capital = 1,
        Strait = 2,
        Region = 3,
        Province = 4
    }

    private struct LabelEntry
    {
        public string Text;
        public Point2D MapPos;
        public LabelTier Tier;
        public Color Color;
        public int FontSize;
        public FontStyle Style;
        public float Priority;
    }

    private RectTransform _container;
    private Font _font;
    private Camera _camera;
    private readonly List<LabelEntry> _entries = new List<LabelEntry>(512);
    private readonly List<Text> _pool = new List<Text>(128);
    private readonly List<Vector2> _placedScreenPositions = new List<Vector2>(128);
    private bool _visible = true;

    public void Initialize(Transform parentCanvas, Font font)
    {
        _font = font;
        _camera = Camera.main;

        if (_container == null)
        {
            var go = new GameObject("AtlasMapLabels");
            go.transform.SetParent(parentCanvas, false);
            // Place behind HUD panels so labels never overlap UI controls!
            go.transform.SetAsFirstSibling();

            _container = go.AddComponent<RectTransform>();
            _container.anchorMin = Vector2.zero;
            _container.anchorMax = Vector2.one;
            _container.offsetMin = Vector2.zero;
            _container.offsetMax = Vector2.zero;
        }
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        if (_container != null)
            _container.gameObject.SetActive(visible);
    }

    public void RebuildFromWorld(WorldMapData data)
    {
        _entries.Clear();
        if (data == null || data.Mesh == null) return;

        // 1. Sovereign Realms (largest, highest priority, visible even zoomed out!)
        if (data.Realms != null)
        {
            for (int r = 0; r < data.Realms.Length; r++)
            {
                RealmInfo realm = data.Realms[r];
                Color realmTint = Color.Lerp(WorldMapOverlayRenderer.GetRealmColor(realm.Id, data.Config.Seed), Color.white, 0.65f);
                _entries.Add(new LabelEntry
                {
                    Text = realm.Name.ToUpperInvariant(),
                    MapPos = realm.CapitalPos,
                    Tier = LabelTier.Realm,
                    Color = realmTint,
                    FontSize = 15,
                    Style = FontStyle.Bold,
                    Priority = 1000f + realm.TotalDevelopment
                });

                // Capital star marker label
                if (realm.CapitalProvinceId > 0 && realm.CapitalProvinceId <= data.NumProvinces)
                {
                    ProvinceInfo capProv = data.Provinces[realm.CapitalProvinceId - 1];
                    _entries.Add(new LabelEntry
                    {
                        Text = $"★ {capProv.Name}",
                        MapPos = new Point2D(realm.CapitalPos.X, realm.CapitalPos.Y - data.Mesh.WorldHeight * 0.011),
                        Tier = LabelTier.Capital,
                        Color = new Color(1.0f, 0.93f, 0.58f, 1.0f),
                        FontSize = 12,
                        Style = FontStyle.Bold,
                        Priority = 800f + capProv.Development
                    });
                }
            }
        }

        // 2. Strategic Maritime Straits (italic warm coral/gold tags)
        if (data.Straits != null)
        {
            double halfW = data.Mesh.WorldWidth * 0.5;
            for (int s = 0; s < data.Straits.Length; s++)
            {
                MaritimeStrait st = data.Straits[s];
                double dx = st.PosB.X - st.PosA.X;
                if (data.Mesh.IsCylindrical)
                {
                    if (dx > halfW) dx -= data.Mesh.WorldWidth;
                    else if (dx < -halfW) dx += data.Mesh.WorldWidth;
                }
                double mx = st.PosA.X + dx * 0.5;
                if (data.Mesh.IsCylindrical)
                {
                    mx %= data.Mesh.WorldWidth;
                    if (mx < 0.0) mx += data.Mesh.WorldWidth;
                }
                double my = (st.PosA.Y + st.PosB.Y) * 0.5;

                _entries.Add(new LabelEntry
                {
                    Text = st.Name,
                    MapPos = new Point2D(mx, my),
                    Tier = LabelTier.Strait,
                    Color = new Color(1.0f, 0.72f, 0.66f, 0.96f),
                    FontSize = 11,
                    Style = FontStyle.Italic,
                    Priority = 650f - s
                });
            }
        }

        // 3. Super-Regions (muted parchment atlas titles)
        if (data.Regions != null)
        {
            for (int i = 0; i < data.Regions.Length; i++)
            {
                RegionInfo reg = data.Regions[i];
                if (reg.CellCount < 40) continue;
                _entries.Add(new LabelEntry
                {
                    Text = reg.Name,
                    MapPos = reg.CapitalPos,
                    Tier = LabelTier.Region,
                    Color = new Color(0.88f, 0.92f, 0.98f, 0.88f),
                    FontSize = 13,
                    Style = FontStyle.Italic,
                    Priority = 450f + reg.CellCount * 0.1f
                });
            }
        }

        // 4. Habitable Land Provinces (surfaced when zoomed in!)
        if (data.Provinces != null)
        {
            for (int i = 0; i < data.Provinces.Length; i++)
            {
                ProvinceInfo p = data.Provinces[i];
                if (p.IsSeaZone || p.IsLake || p.IsImpassable || p.CellCount < 6) continue;
                _entries.Add(new LabelEntry
                {
                    Text = p.Name,
                    MapPos = p.CapitalPos,
                    Tier = LabelTier.Province,
                    Color = new Color(0.95f, 0.96f, 0.98f, 0.90f),
                    FontSize = 11,
                    Style = FontStyle.Normal,
                    Priority = 100f + p.Development
                });
            }
        }

        _entries.Sort((a, b) => b.Priority.CompareTo(a.Priority));
    }

    private void LateUpdate()
    {
        if (!_visible || _container == null || _entries.Count == 0)
        {
            HideUnusedPool(0);
            return;
        }

        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null || wg.VectorRenderer == null || wg.CurrentWorld == null || wg.CurrentWorld.worldData == null)
        {
            HideUnusedPool(0);
            return;
        }

        if (_camera == null)
            _camera = Camera.main;
        if (_camera == null) return;

        var pc = FindAnyObjectByType<PlayerController>();
        float zoom01 = pc != null ? pc.NormalizedZoom01 : 0f;
        bool isGlobe = wg.ProjectionMode == MapProjectionMode.Globe3D;
        Vector3 camPos = _camera.transform.position;

        // Tier visibility: strictly gate political/realm labels to political map modes (or when borders are explicitly enabled),
        // keeping physical geography modes clean (showing only geographic features like Strategic Straits).
        bool inPoliticalView = wg.MapViewMode == EMapViewMode.Realms ||
                               wg.MapViewMode == EMapViewMode.Provinces ||
                               wg.MapViewMode == EMapViewMode.States ||
                               wg.MapViewMode == EMapViewMode.Regions ||
                               wg.OverlayOptions.ShowPoliticalBorders;

        bool showRealms = (wg.MapViewMode == EMapViewMode.Realms || wg.OverlayOptions.ShowPoliticalBorders) &&
                          wg.CurrentWorld.worldData.NumRealms > 0;
        bool showCapitals = showRealms && zoom01 >= 0.14f;
        bool showStraits = wg.OverlayOptions.ShowStraits && zoom01 >= 0.12f;
        bool showRegions = inPoliticalView && zoom01 >= 0.24f && zoom01 <= 0.65f;
        bool showProvinces = (wg.MapViewMode == EMapViewMode.Provinces || wg.OverlayOptions.ShowPoliticalBorders) && zoom01 >= 0.42f;

        float screenW = Screen.width;
        float screenH = Screen.height;
        float marginX = 32f;
        float marginY = 20f;
        // Keep left HUD column cleaner when zoomed out
        float leftSafeX = zoom01 < 0.25f ? 385f : 24f;

        _placedScreenPositions.Clear();
        int usedCount = 0;
        const int maxVisibleLabels = 75;

        for (int i = 0; i < _entries.Count && usedCount < maxVisibleLabels; i++)
        {
            LabelEntry e = _entries[i];
            float alpha = 1f;
            float minSepPx = 88f;

            switch (e.Tier)
            {
                case LabelTier.Realm:
                    if (!showRealms) continue;
                    alpha = zoom01 > 0.72f ? Mathf.Lerp(1f, 0.35f, (zoom01 - 0.72f) / 0.28f) : 1f;
                    minSepPx = 95f;
                    break;
                case LabelTier.Capital:
                    if (!showCapitals) continue;
                    alpha = Mathf.Clamp01((zoom01 - 0.14f) / 0.15f);
                    minSepPx = 74f;
                    break;
                case LabelTier.Strait:
                    if (!showStraits) continue;
                    alpha = Mathf.Clamp01((zoom01 - 0.12f) / 0.18f);
                    minSepPx = 72f;
                    break;
                case LabelTier.Region:
                    if (!showRegions) continue;
                    alpha = Mathf.Clamp01(Mathf.Min((zoom01 - 0.24f) / 0.12f, (0.65f - zoom01) / 0.14f));
                    minSepPx = 110f;
                    break;
                case LabelTier.Province:
                    if (!showProvinces) continue;
                    alpha = Mathf.Clamp01((zoom01 - 0.42f) / 0.18f);
                    minSepPx = 82f;
                    break;
            }

            Vector3 worldPos = wg.VectorRenderer.MapToWorldPosition(e.MapPos, extraGlobeLift: 0.14f);

            // On the 3D Globe, smoothly hide labels on the far hemisphere!
            if (isGlobe)
            {
                Vector3 outward = worldPos.normalized;
                Vector3 toCam = (camPos - worldPos).normalized;
                float facing = Vector3.Dot(outward, toCam);
                if (facing < 0.18f) continue;
                alpha *= Mathf.Clamp01((facing - 0.18f) / 0.25f);
            }

            Vector3 sp = _camera.WorldToScreenPoint(worldPos);
            if (sp.z <= 0f) continue;
            if (sp.x < leftSafeX || sp.x > screenW - marginX || sp.y < marginY || sp.y > screenH - marginY)
                continue;

            // Screen-space declutter check so labels never pile up on top of each other
            Vector2 sp2 = new Vector2(sp.x, sp.y);
            bool overlaps = false;
            float minSepSq = minSepPx * minSepPx;
            for (int p = 0; p < _placedScreenPositions.Count; p++)
            {
                Vector2 d = _placedScreenPositions[p] - sp2;
                // Slightly flatter ellipse (wider horizontally than vertically for text!)
                if (d.x * d.x + (d.y * 2.1f) * (d.y * 2.1f) < minSepSq)
                {
                    overlaps = true;
                    break;
                }
            }
            if (overlaps) continue;

            _placedScreenPositions.Add(sp2);

            Text label = GetOrCreatePooledLabel(usedCount++);
            label.gameObject.SetActive(true);
            label.text = e.Text;
            label.fontSize = e.FontSize;
            label.fontStyle = e.Style;
            Color c = e.Color;
            c.a *= alpha;
            label.color = c;

            // Convert screen point into canvas local coordinates cleanly regardless of CanvasScaler
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_container, sp2, null, out Vector2 localPt))
            {
                label.rectTransform.anchoredPosition = localPt;
            }
        }

        HideUnusedPool(usedCount);
    }

    private Text GetOrCreatePooledLabel(int index)
    {
        while (_pool.Count <= index)
        {
            var go = new GameObject($"MapLabel_{_pool.Count}");
            go.transform.SetParent(_container, false);

            var txt = go.AddComponent<Text>();
            txt.font = _font;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0.03f, 0.05f, 0.09f, 0.92f);
            outline.effectDistance = new Vector2(1.25f, -1.25f);

            var rt = txt.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(180f, 22f);

            go.SetActive(false);
            _pool.Add(txt);
        }
        return _pool[index];
    }

    private void HideUnusedPool(int startIdx)
    {
        for (int i = startIdx; i < _pool.Count; i++)
        {
            if (_pool[i] != null && _pool[i].gameObject.activeSelf)
                _pool[i].gameObject.SetActive(false);
        }
    }
}
