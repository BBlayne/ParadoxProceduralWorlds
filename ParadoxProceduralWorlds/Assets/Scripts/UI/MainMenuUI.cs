using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Clean, self-contained Main Menu UI for the Procedural World Generator.
/// Provides the primary "Generate Procedural Worlds" entry point into MapGenScene.
/// </summary>
public class MainMenuUI : MonoBehaviour
{
    public const string MapGenSceneName = "MapGenScene";

    private Font _font;
    private Canvas _canvas;
    private Texture2D _gridTexture;

    private static readonly Color BgDark = new Color(0.055f, 0.078f, 0.125f, 1f);
    private static readonly Color CardBg = new Color(0.085f, 0.115f, 0.175f, 0.94f);
    private static readonly Color AccentBtn = new Color(0.18f, 0.50f, 0.80f, 1f);
    private static readonly Color AccentHover = new Color(0.24f, 0.60f, 0.92f, 1f);
    private static readonly Color SecondaryBtn = new Color(0.18f, 0.22f, 0.30f, 1f);
    private static readonly Color TextLight = new Color(0.95f, 0.97f, 1f, 1f);
    private static readonly Color TextMuted = new Color(0.66f, 0.74f, 0.85f, 1f);

    private void Start()
    {
        EnsureEventSystem();
        _font = LoadUIFont();
        BuildMenuCanvas();
    }

    private void OnDestroy()
    {
        if (_gridTexture != null)
            Destroy(_gridTexture);
    }

    private static void EnsureEventSystem()
    {
        if (EventSystem.current == null && FindAnyObjectByType<EventSystem>() == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        }
    }

    private static Font LoadUIFont()
    {
        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Font.CreateDynamicFontFromOSFont("Segoe UI", 16);
        if (f == null) f = Font.CreateDynamicFontFromOSFont("Arial", 16);
        return f;
    }

    private void BuildMenuCanvas()
    {
        var canvasGo = new GameObject("MainMenuCanvas");
        canvasGo.transform.SetParent(transform, false);

        _canvas = canvasGo.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 10;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();

        // Full-screen subtle cartographic grid backdrop
        var bgGo = new GameObject("Backdrop");
        bgGo.transform.SetParent(_canvas.transform, false);
        var bgRt = bgGo.AddComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;

        _gridTexture = BuildCartographicGridTexture(256, 256);
        var bgRaw = bgGo.AddComponent<RawImage>();
        bgRaw.texture = _gridTexture;
        bgRaw.uvRect = new Rect(0f, 0f, 8f, 4.5f);
        bgRaw.color = Color.white;
        bgRaw.raycastTarget = false;

        // Centered menu card
        var cardGo = new GameObject("MenuCard");
        cardGo.transform.SetParent(_canvas.transform, false);
        var cardRt = cardGo.AddComponent<RectTransform>();
        cardRt.anchorMin = new Vector2(0.5f, 0.5f);
        cardRt.anchorMax = new Vector2(0.5f, 0.5f);
        cardRt.pivot = new Vector2(0.5f, 0.5f);
        cardRt.anchoredPosition = Vector2.zero;
        cardRt.sizeDelta = new Vector2(560f, 0f);

        var cardImg = cardGo.AddComponent<Image>();
        cardImg.color = CardBg;

        var outline = cardGo.AddComponent<Outline>();
        outline.effectColor = new Color(0.28f, 0.58f, 0.88f, 0.45f);
        outline.effectDistance = new Vector2(1.5f, -1.5f);

        var vlg = cardGo.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(42, 42, 42, 36);
        vlg.spacing = 16f;
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = cardGo.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Top accent bar
        var barGo = new GameObject("AccentBar");
        barGo.transform.SetParent(cardGo.transform, false);
        barGo.AddComponent<Image>().color = AccentBtn;
        var barLe = barGo.AddComponent<LayoutElement>();
        barLe.preferredHeight = 4f;
        barLe.minHeight = 4f;

        // Title & Subtitle
        CreateLabel(cardGo.transform, "PROCEDURAL WORLD GENERATOR", 28, FontStyle.Bold, TextLight, preferredHeight: 40f);
        CreateLabel(
            cardGo.transform,
            "Emergent Tectonics, Hydrology & Dual-Mesh Atlas Studio",
            14, FontStyle.Italic, TextMuted, preferredHeight: 24f);

        // Spacer
        CreateSpacer(cardGo.transform, 10f);

        // Primary Option: Generate Procedural Worlds
        CreateMenuButton(
            cardGo.transform,
            "Generate Procedural Worlds",
            AccentBtn,
            AccentHover,
            height: 54f,
            fontSize: 18,
            onClick: OnGenerateProceduralWorldsClicked);

        // Secondary Option: Quit
        CreateMenuButton(
            cardGo.transform,
            "Quit",
            SecondaryBtn,
            new Color(0.26f, 0.31f, 0.42f, 1f),
            height: 40f,
            fontSize: 14,
            onClick: OnQuitClicked);

        CreateSpacer(cardGo.transform, 6f);
        CreateLabel(
            cardGo.transform,
            "Barycentric Dual-Mesh  •  Plate Tectonics  •  Climate & Biomes  •  4K Atlas Export",
            11, FontStyle.Normal, new Color(0.50f, 0.58f, 0.70f, 1f), preferredHeight: 18f);
    }

    private void OnGenerateProceduralWorldsClicked()
    {
        SceneManager.LoadScene(MapGenSceneName);
    }

    private static void OnQuitClicked()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private Text CreateLabel(Transform parent, string content, int fontSize, FontStyle style, Color color, float preferredHeight)
    {
        var go = new GameObject("Label");
        go.transform.SetParent(parent, false);
        var txt = go.AddComponent<Text>();
        txt.font = _font;
        txt.fontSize = fontSize;
        txt.fontStyle = style;
        txt.color = color;
        txt.text = content;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.raycastTarget = false;

        var le = go.AddComponent<LayoutElement>();
        le.preferredHeight = preferredHeight;
        le.minHeight = preferredHeight;
        return txt;
    }

    private static void CreateSpacer(Transform parent, float height)
    {
        var go = new GameObject("Spacer");
        go.transform.SetParent(parent, false);
        var le = go.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;
    }

    private Button CreateMenuButton(
        Transform parent,
        string label,
        Color normalColor,
        Color highlightColor,
        float height,
        int fontSize,
        UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject("Btn_" + label);
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = Color.white;

        var btn = go.AddComponent<Button>();
        btn.targetGraphic = img;
        ColorBlock cb = btn.colors;
        cb.normalColor = normalColor;
        cb.highlightedColor = highlightColor;
        cb.selectedColor = highlightColor;
        cb.pressedColor = normalColor * 0.82f;
        cb.colorMultiplier = 1f;
        cb.fadeDuration = 0.08f;
        btn.colors = cb;
        btn.onClick.AddListener(onClick);

        var le = go.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;

        var txtGo = new GameObject("Text");
        txtGo.transform.SetParent(go.transform, false);
        var txt = txtGo.AddComponent<Text>();
        txt.font = _font;
        txt.fontSize = fontSize;
        txt.fontStyle = FontStyle.Bold;
        txt.color = TextLight;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.text = label;
        txt.raycastTarget = false;

        var trt = txtGo.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = Vector2.zero;

        return btn;
    }

    private static Texture2D BuildCartographicGridTexture(int width, int height)
    {
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Point;

        Color32 baseCol = BgDark;
        Color32 minorLine = new Color32(22, 34, 54, 255);
        Color32 majorLine = new Color32(34, 56, 86, 255);

        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            bool majY = (y == 0);
            bool minY = (y % 64 == 0);
            for (int x = 0; x < width; x++)
            {
                bool majX = (x == 0);
                bool minX = (x % 64 == 0);
                Color32 c = baseCol;
                if (majX || majY) c = majorLine;
                else if (minX || minY) c = minorLine;
                pixels[y * width + x] = c;
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        return tex;
    }
}
