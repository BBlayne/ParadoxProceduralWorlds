using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Translucent frosted-backdrop loading card shown while the world generates in live visual stages.
/// Displays a procedurally drawn animated pixel-art beaver munching a wooden stick, current stage
/// title/subtitle, smooth progress bar, and live elapsed timer while the evolving map renders behind it.
/// </summary>
public class BeaverLoadingOverlay : MonoBehaviour
{
    private CanvasGroup _canvasGroup;
    private RawImage _beaverImage;
    private RectTransform _beaverRect;
    private Text _stageTitleText;
    private Text _stageDetailText;
    private Text _percentText;
    private Image _progressFill;

    private Texture2D[] _beaverFrames;
    private float _animTimer;
    private float _elapsedSec;
    private float _targetProgress;
    private float _displayProgress;
    private bool _isVisible;
    private Vector2 _beaverBasePos;

    private void Awake()
    {
        _beaverFrames = BuildBeaverAnimationFrames();
    }

    private void OnDestroy()
    {
        if (_beaverFrames != null)
        {
            for (int i = 0; i < _beaverFrames.Length; i++)
            {
                if (_beaverFrames[i] != null)
                    Destroy(_beaverFrames[i]);
            }
        }
    }

    public void BuildUI(Transform canvasRoot, Font font)
    {
        // Full-screen subtle frosted vignette so the live evolving map stays clearly visible behind!
        var rootGo = new GameObject("BeaverLoadingBackdrop");
        rootGo.transform.SetParent(canvasRoot, false);
        var rootRt = rootGo.AddComponent<RectTransform>();
        rootRt.anchorMin = Vector2.zero;
        rootRt.anchorMax = Vector2.one;
        rootRt.offsetMin = Vector2.zero;
        rootRt.offsetMax = Vector2.zero;

        var backdropImg = rootGo.AddComponent<Image>();
        backdropImg.color = new Color(0.04f, 0.06f, 0.11f, 0.36f);
        backdropImg.raycastTarget = false; // Keep camera/UI non-blocking

        _canvasGroup = rootGo.AddComponent<CanvasGroup>();
        _canvasGroup.alpha = 0f;
        _canvasGroup.blocksRaycasts = false;
        _canvasGroup.interactable = false;

        // Centered frosted glass card
        var cardGo = new GameObject("LoadingCard");
        cardGo.transform.SetParent(rootGo.transform, false);
        var cardRt = cardGo.AddComponent<RectTransform>();
        cardRt.anchorMin = new Vector2(0.5f, 0.08f);
        cardRt.anchorMax = new Vector2(0.5f, 0.08f);
        cardRt.pivot = new Vector2(0.5f, 0f);
        cardRt.anchoredPosition = Vector2.zero;
        cardRt.sizeDelta = new Vector2(460f, 118f);

        var cardBg = cardGo.AddComponent<Image>();
        cardBg.color = new Color(0.08f, 0.11f, 0.17f, 0.90f);

        // Crisp subtle border outline
        var outline = cardGo.AddComponent<Outline>();
        outline.effectColor = new Color(0.32f, 0.62f, 0.92f, 0.55f);
        outline.effectDistance = new Vector2(1.5f, -1.5f);

        // Left: Animated Beaver sprite box
        var beaverBox = new GameObject("BeaverSprite");
        beaverBox.transform.SetParent(cardGo.transform, false);
        _beaverRect = beaverBox.AddComponent<RectTransform>();
        _beaverRect.anchorMin = new Vector2(0f, 0.5f);
        _beaverRect.anchorMax = new Vector2(0f, 0.5f);
        _beaverRect.pivot = new Vector2(0.5f, 0.5f);
        _beaverBasePos = new Vector2(64f, 2f);
        _beaverRect.anchoredPosition = _beaverBasePos;
        _beaverRect.sizeDelta = new Vector2(96f, 72f);

        _beaverImage = beaverBox.AddComponent<RawImage>();
        _beaverImage.texture = _beaverFrames != null && _beaverFrames.Length > 0 ? _beaverFrames[0] : null;
        _beaverImage.color = Color.white;

        // Right column: Stage title, subtitle, progress bar
        var textCol = new GameObject("TextColumn");
        textCol.transform.SetParent(cardGo.transform, false);
        var colRt = textCol.AddComponent<RectTransform>();
        colRt.anchorMin = new Vector2(0f, 0f);
        colRt.anchorMax = new Vector2(1f, 1f);
        colRt.offsetMin = new Vector2(124f, 14f);
        colRt.offsetMax = new Vector2(-16f, -12f);

        _stageTitleText = CreateText(textCol.transform, font, "Generating World...", 16, FontStyle.Bold, new Color(0.95f, 0.97f, 1f));
        SetAnchors(_stageTitleText.rectTransform, new Vector2(0f, 0.66f), new Vector2(0.76f, 1f));

        _percentText = CreateText(textCol.transform, font, "0%", 13, FontStyle.Bold, new Color(0.45f, 0.82f, 1f));
        _percentText.alignment = TextAnchor.MiddleRight;
        SetAnchors(_percentText.rectTransform, new Vector2(0.76f, 0.66f), new Vector2(1f, 1f));

        _stageDetailText = CreateText(textCol.transform, font, "Preparing geological simulation...", 12, FontStyle.Italic, new Color(0.74f, 0.80f, 0.88f));
        SetAnchors(_stageDetailText.rectTransform, new Vector2(0f, 0.34f), new Vector2(1f, 0.66f));

        // Progress bar background
        var barBgGo = new GameObject("ProgressBg");
        barBgGo.transform.SetParent(textCol.transform, false);
        var barBgRt = barBgGo.AddComponent<RectTransform>();
        SetAnchors(barBgRt, new Vector2(0f, 0.04f), new Vector2(1f, 0.24f));
        var barBgImg = barBgGo.AddComponent<Image>();
        barBgImg.color = new Color(0.16f, 0.21f, 0.30f, 1f);

        var barFillGo = new GameObject("ProgressFill");
        barFillGo.transform.SetParent(barBgGo.transform, false);
        var barFillRt = barFillGo.AddComponent<RectTransform>();
        barFillRt.anchorMin = Vector2.zero;
        barFillRt.anchorMax = Vector2.one;
        barFillRt.offsetMin = new Vector2(2f, 2f);
        barFillRt.offsetMax = new Vector2(-2f, -2f);
        _progressFill = barFillGo.AddComponent<Image>();
        _progressFill.color = new Color(0.24f, 0.66f, 0.96f, 1f);
        _progressFill.type = Image.Type.Filled;
        _progressFill.fillMethod = Image.FillMethod.Horizontal;
        _progressFill.fillAmount = 0f;

        rootGo.SetActive(false);
    }

    public void Show(string stageTitle, string stageDetail, float progress01)
    {
        if (_canvasGroup == null) return;
        if (!_isVisible)
        {
            _isVisible = true;
            _elapsedSec = 0f;
            _displayProgress = 0.02f;
            _canvasGroup.gameObject.SetActive(true);
        }
        UpdateProgress(progress01, stageTitle, stageDetail);
    }

    public void UpdateProgress(float progress01, string stageTitle, string stageDetail)
    {
        if (_canvasGroup == null) return;
        _targetProgress = Mathf.Clamp01(progress01);
        if (!string.IsNullOrEmpty(stageTitle)) _stageTitleText.text = stageTitle;
        if (!string.IsNullOrEmpty(stageDetail)) _stageDetailText.text = stageDetail;
    }

    public void Hide()
    {
        _isVisible = false;
    }

    private void Update()
    {
        if (_canvasGroup == null) return;

        float dt = Time.unscaledDeltaTime;

        if (_isVisible)
        {
            _elapsedSec += dt;
            _canvasGroup.alpha = Mathf.MoveTowards(_canvasGroup.alpha, 1f, dt * 8f);
            _displayProgress = Mathf.MoveTowards(_displayProgress, _targetProgress, dt * 2.2f);
            if (_progressFill != null) _progressFill.fillAmount = _displayProgress;
            if (_percentText != null) _percentText.text = $"{Mathf.RoundToInt(_displayProgress * 100f)}%  ({_elapsedSec:F1}s)";

            // Animate wood-munching beaver at ~7.5 FPS + subtle bouncy chomp bob
            _animTimer += dt;
            if (_beaverFrames != null && _beaverFrames.Length > 0 && _beaverImage != null)
            {
                int frame = Mathf.FloorToInt(_animTimer * 7.5f) % _beaverFrames.Length;
                _beaverImage.texture = _beaverFrames[frame];
                float bob = Mathf.Sin(_animTimer * 15f) * 2.2f;
                _beaverRect.anchoredPosition = _beaverBasePos + new Vector2(0f, bob);
            }
        }
        else if (_canvasGroup.gameObject.activeSelf)
        {
            _canvasGroup.alpha = Mathf.MoveTowards(_canvasGroup.alpha, 0f, dt * 5.5f);
            if (_canvasGroup.alpha <= 0.01f)
            {
                _canvasGroup.alpha = 0f;
                _canvasGroup.gameObject.SetActive(false);
            }
        }
    }

    private static Text CreateText(Transform parent, Font font, string content, int size, FontStyle style, Color color)
    {
        var go = new GameObject("Text");
        go.transform.SetParent(parent, false);
        var txt = go.AddComponent<Text>();
        txt.font = font;
        txt.fontSize = size;
        txt.fontStyle = style;
        txt.color = color;
        txt.text = content;
        txt.alignment = TextAnchor.MiddleLeft;
        txt.raycastTarget = false;
        return txt;
    }

    private static void SetAnchors(RectTransform rt, Vector2 min, Vector2 max)
    {
        rt.anchorMin = min;
        rt.anchorMax = max;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    #region Procedural Pixel-Art Beaver Munching a Wood Stick (4 Crisp Frames)

    private static Texture2D[] BuildBeaverAnimationFrames()
    {
        var frames = new Texture2D[4];
        for (int f = 0; f < 4; f++)
        {
            frames[f] = CreateBeaverFrame(f);
        }
        return frames;
    }

    private static Texture2D CreateBeaverFrame(int frame)
    {
        const int w = 32;
        const int h = 24;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        var pixels = new Color32[w * h];

        Color32 furDark = new Color32(82, 46, 22, 255);
        Color32 furMid = new Color32(128, 74, 36, 255);
        Color32 furLight = new Color32(168, 108, 60, 255);
        Color32 belly = new Color32(198, 152, 104, 255);
        Color32 tailCol = new Color32(58, 44, 42, 255);
        Color32 tailGrid = new Color32(84, 68, 66, 255);
        Color32 nose = new Color32(34, 22, 20, 255);
        Color32 eye = new Color32(20, 16, 18, 255);
        Color32 tooth = new Color32(252, 248, 232, 255);
        Color32 stickBark = new Color32(138, 86, 40, 255);
        Color32 stickCore = new Color32(226, 186, 118, 255);
        Color32 chipCol = new Color32(246, 212, 138, 255);

        void SetPx(int x, int y, Color32 c)
        {
            if (x >= 0 && x < w && y >= 0 && y < h)
                pixels[y * w + x] = c;
        }

        void FillRect(int x0, int y0, int rw, int rh, Color32 c)
        {
            for (int y = y0; y < y0 + rh; y++)
                for (int x = x0; x < x0 + rw; x++)
                    SetPx(x, y, c);
        }

        // Flat cross-hatched beaver tail on the left (wags slightly on frames 1 & 3)
        int tailY = (frame == 1 || frame == 3) ? 5 : 4;
        FillRect(2, tailY, 8, 4, tailCol);
        FillRect(1, tailY + 1, 2, 2, tailCol);
        SetPx(4, tailY + 1, tailGrid); SetPx(6, tailY + 2, tailGrid); SetPx(8, tailY + 1, tailGrid);

        // Chubby beaver body
        FillRect(9, 4, 11, 9, furMid);
        FillRect(10, 3, 9, 11, furMid);
        FillRect(13, 5, 6, 6, belly); // light belly
        FillRect(9, 3, 10, 1, furDark); // bottom shadow

        // Feet
        FillRect(11, 2, 3, 2, furDark);
        FillRect(16, 2, 3, 2, furDark);

        // Round head (nods down 1px during chomp frames 1 & 2)
        int headDy = (frame == 1 || frame == 2) ? -1 : 0;
        FillRect(12, 12 + headDy, 10, 8, furMid);
        FillRect(13, 13 + headDy, 8, 7, furMid);
        FillRect(14, 18 + headDy, 5, 2, furLight); // forehead highlight

        // Round ears
        FillRect(12, 19 + headDy, 3, 3, furDark);
        SetPx(13, 20 + headDy, furLight);
        FillRect(17, 19 + headDy, 3, 2, furDark);

        // Snout & dark button nose
        FillRect(20, 13 + headDy, 4, 4, furLight);
        FillRect(23, 15 + headDy, 2, 2, nose);

        // Expressive eye (happy squint on munch frame 2!)
        if (frame == 2)
        {
            SetPx(19, 17 + headDy, eye);
            SetPx(20, 17 + headDy, eye);
        }
        else
        {
            FillRect(19, 16 + headDy, 2, 2, eye);
            SetPx(19, 17 + headDy, Color.white);
        }

        // Cute paws holding the wooden stick
        int stickY = (frame == 1) ? 10 : 11;
        FillRect(19, 8, 4, 3, furDark);

        // Wooden stick being munched on the right!
        FillRect(21, stickY, 10, 3, stickBark);
        FillRect(22, stickY + 1, 8, 1, stickCore);
        // Chewed notch where beaver's buck teeth bite!
        if (frame >= 1)
        {
            SetPx(22, stickY + 2, new Color32(0, 0, 0, 0));
            SetPx(23, stickY + 2, stickCore);
        }
        if (frame >= 2)
        {
            SetPx(23, stickY + 2, new Color32(0, 0, 0, 0));
            SetPx(22, stickY + 1, stickCore);
        }

        // Iconic white buck teeth chomping!
        if (frame == 0 || frame == 3)
        {
            // Teeth visible above stick ready to chomp
            FillRect(21, 12 + headDy, 2, 2, tooth);
        }
        else
        {
            // Chomp down right into the stick!
            FillRect(21, 11 + headDy, 2, 3, tooth);
        }

        // Flying woodchips during chomp & munch frames!
        if (frame == 1)
        {
            SetPx(25, 15, chipCol);
            SetPx(27, 14, chipCol);
            SetPx(24, 9, chipCol);
        }
        else if (frame == 2)
        {
            SetPx(27, 17, chipCol);
            SetPx(29, 15, chipCol);
            SetPx(26, 8, chipCol);
            SetPx(28, 10, stickCore);
        }
        else if (frame == 3)
        {
            SetPx(29, 18, chipCol);
            SetPx(30, 12, chipCol);
        }

        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        return tex;
    }

    #endregion
}
