using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Dual-mode camera controller supporting:
/// 1. 2D Orthographic Map Mode (Equirectangular, Equal Earth, Goode Homolosine):
///    - Fits entire map into view by default (Space / Fit Map)
///    - Scrollwheel zooms smoothly toward mouse cursor
///    - Left-click-and-hold (or middle-click) drag pans cleanly without triggering cell selection
///    - WASD / Arrow keys pan
/// 2. 3D Interactive Globe Mode:
///    - Perspective camera orbiting the planet centered at (0, 0, 0)
///    - Left-click-and-hold (or middle-click) drag orbits smoothly in longitude & latitude
///    - Scrollwheel zooms smoothly between orbital view and coastal close-up
///    - WASD / Arrow keys rotate the globe; Space / Fit Map resets to prime meridian view
/// </summary>
[RequireComponent(typeof(Camera))]
#if UNITY_6000_7_OR_NEWER
[Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
#endif
public partial class PlayerController : MonoBehaviour
{
    public static bool IsDraggingOrDragged { get; private set; }

    [Header("References")]
    [SerializeField] private Camera m_MainCamera;
    [SerializeField] private Canvas m_MainCanvas;
    [SerializeField] private RectTransform m_MainCanvasBounds;

    [Header("Movement")]
    [SerializeField] private float keyboardPanSpeed = 1.5f;
    [SerializeField] private float mousePanSpeed = 1f;
    [SerializeField] private float dragThresholdPixels = 6f;

    [Header("Edge Pan")]
    [SerializeField] private float edgePanSpeed = 1.5f;
    [SerializeField] private float edgePanThreshold = 20f;
    [SerializeField] private bool enableEdgePan = false;

    [Header("Zoom")]
    [SerializeField] private float zoomFactorPerNotch = 0.86f;
    [SerializeField] private float minZoom = 2f;
    [SerializeField] private float maxZoom = 2000f;

    [Header("Bounds")]
    [SerializeField]
    [Range(0f, 2f)]
    private float screenPaddingPercent = 0.15f;

    [Header("Recentering")]
    [SerializeField] private float recenterSpeed = 8f;

    [Header("Hotkeys")]
    [SerializeField] private Key recenterKey = Key.Space;

    // 3D Globe Orbit State
    private bool _isGlobeMode;
    private float _globeYawDeg = 0f;
    private float _globePitchDeg = 12f;
    private float _globeDistance = 30f;
    private float _targetGlobeYawDeg;
    private float _targetGlobePitchDeg = 12f;
    private float _targetGlobeDistance = 30f;
    private const float GlobeMinDist = 14.2f;
    private const float GlobeDefaultDist = 30.0f;
    private const float GlobeMaxDist = 52.0f;

    private bool _isRecentering;
    private Vector3 _recenterTarget;
    private float _targetZoom;
    private bool _hasFittedOnce;

    private bool _isPointerDownOnMap;
    private bool _isDragging;
    private Vector2 _mouseDownPos;
    private Vector2 _lastMousePos;
    private readonly List<RaycastResult> _uiRaycastResults = new List<RaycastResult>(16);

    public bool IsGlobeMode => _isGlobeMode;

    /// <summary>Normalized 0 (fully zoomed out) .. 1 (deeply zoomed in) factor used by atlas map labels.</summary>
    public float NormalizedZoom01
    {
        get
        {
            if (m_MainCamera == null) return 0f;
            if (_isGlobeMode)
            {
                return Mathf.Clamp01(Mathf.InverseLerp(GlobeDefaultDist * 1.15f, GlobeMinDist, _globeDistance));
            }
            float denom = Mathf.Max(0.01f, maxZoom - minZoom);
            // Log-scaled zoom curve feels linear across exponential scroll steps
            float cur = Mathf.Clamp(m_MainCamera.orthographicSize, minZoom, maxZoom);
            float logMax = Mathf.Log(Mathf.Max(0.02f, maxZoom));
            float logMin = Mathf.Log(Mathf.Max(0.01f, minZoom));
            float logCur = Mathf.Log(Mathf.Max(0.01f, cur));
            return Mathf.Clamp01((logMax - logCur) / Mathf.Max(0.01f, logMax - logMin));
        }
    }

    private void Reset()
    {
        m_MainCamera = GetComponent<Camera>();
    }

    private void Awake()
    {
        if (m_MainCamera == null)
            m_MainCamera = GetComponent<Camera>();

        m_MainCamera.orthographic = true;
        enableEdgePan = false;
    }

    private void OnEnable()
    {
        WorldEvents.OnWorldMapGenerationFinished += HandleWorldGenerated;
    }

    private void OnDisable()
    {
        WorldEvents.OnWorldMapGenerationFinished -= HandleWorldGenerated;
    }

    private void Start()
    {
        if (m_MainCamera == null)
            m_MainCamera = GetComponent<Camera>();

        if (m_MainCanvas == null)
            m_MainCanvas = FindAnyObjectByType<Canvas>();

        FitMapToView(instant: true);
    }

    public void SetGlobeMode(bool isGlobe)
    {
        if (_isGlobeMode == isGlobe && m_MainCamera != null)
            return;

        _isGlobeMode = isGlobe;
        _isRecentering = false;

        if (m_MainCamera == null)
            m_MainCamera = GetComponent<Camera>();

        if (_isGlobeMode)
        {
            m_MainCamera.orthographic = false;
            m_MainCamera.fieldOfView = 45f;
            m_MainCamera.nearClipPlane = 0.25f;
            m_MainCamera.farClipPlane = 250f;
            _globeYawDeg = 0f;
            _globePitchDeg = 12f;
            _globeDistance = GlobeDefaultDist;
            ApplyGlobeCameraTransform();
        }
        else
        {
            m_MainCamera.orthographic = true;
            m_MainCamera.nearClipPlane = -100f;
            m_MainCamera.farClipPlane = 1000f;
            transform.rotation = Quaternion.identity;
            Vector3 p = transform.position;
            transform.position = new Vector3(p.x, p.y, -10f);
            FitMapToView(instant: true);
        }
    }

    private void HandleWorldGenerated()
    {
        if (!_hasFittedOnce)
        {
            FitMapToView(instant: true);
            _hasFittedOnce = true;
        }
        else if (!_isGlobeMode)
        {
            UpdateZoomLimitsFromBounds();
        }
    }

    private void Update()
    {
        if (Mouse.current == null)
            return;

        // Yield camera controls when the Local Regional 2D / 3D Eroded Terrain Preview is active
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg != null && wg.RegionalPreview != null && wg.RegionalPreview.IsActive)
            return;

        if (_isGlobeMode)
        {
            HandleGlobeKeyboardOrbit();
            HandleGlobeMouseOrbit();
            HandleGlobeZoom();
            HandleHotkeys();
            HandleGlobeRecentering();
            ApplyGlobeCameraTransform();
            return;
        }

        HandleKeyboardPan();
        HandleMousePan();
        HandleEdgePan();
        HandleZoom();
        HandleHotkeys();
        HandleRecentering();

        ClampToBounds();
    }

    public void FitMapToView(bool instant = true)
    {
        if (_isGlobeMode)
        {
            if (instant)
            {
                _globeYawDeg = 0f;
                _globePitchDeg = 12f;
                _globeDistance = GlobeDefaultDist;
                _isRecentering = false;
                ApplyGlobeCameraTransform();
            }
            else
            {
                _targetGlobeYawDeg = 0f;
                _targetGlobePitchDeg = 12f;
                _targetGlobeDistance = GlobeDefaultDist;
                _isRecentering = true;
            }
            return;
        }

        RectTransform bounds = GetMapBoundsRect();
        if (bounds == null || m_MainCamera == null)
            return;

        Vector3[] corners = new Vector3[4];
        bounds.GetWorldCorners(corners);

        float worldW = Mathf.Abs(corners[2].x - corners[0].x);
        float worldH = Mathf.Abs(corners[2].y - corners[0].y);
        if (worldW < 0.001f || worldH < 0.001f)
            return;

        Vector3 center = (corners[0] + corners[2]) * 0.5f;
        float aspect = Mathf.Max(0.1f, m_MainCamera.aspect);
        float fitSize = Mathf.Max(worldH * 0.5f, (worldW * 0.5f) / aspect) * 1.05f;

        maxZoom = fitSize * 1.35f;
        minZoom = Mathf.Max(0.01f, fitSize * 0.004f);

        Vector3 targetPos = new Vector3(center.x, center.y, -10f);
        if (instant)
        {
            transform.position = targetPos;
            transform.rotation = Quaternion.identity;
            m_MainCamera.orthographicSize = fitSize;
            _isRecentering = false;
        }
        else
        {
            _recenterTarget = targetPos;
            _targetZoom = fitSize;
            _isRecentering = true;
        }
    }

    private void UpdateZoomLimitsFromBounds()
    {
        RectTransform bounds = GetMapBoundsRect();
        if (bounds == null || m_MainCamera == null)
            return;

        Vector3[] corners = new Vector3[4];
        bounds.GetWorldCorners(corners);
        float worldW = Mathf.Abs(corners[2].x - corners[0].x);
        float worldH = Mathf.Abs(corners[2].y - corners[0].y);
        if (worldW < 0.001f || worldH < 0.001f)
            return;

        float aspect = Mathf.Max(0.1f, m_MainCamera.aspect);
        float fitSize = Mathf.Max(worldH * 0.5f, (worldW * 0.5f) / aspect) * 1.05f;
        maxZoom = fitSize * 1.35f;
        minZoom = Mathf.Max(0.01f, fitSize * 0.004f);
    }

    private RectTransform GetMapBoundsRect()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg != null && wg.mapDisplay != null && wg.mapDisplay.MapDisplayImgTarget != null)
        {
            return wg.mapDisplay.MapDisplayImgTarget.rectTransform;
        }
        return m_MainCanvasBounds;
    }

    public void RecenterCameraInstant() => FitMapToView(instant: true);
    public void RecenterCameraLerped() => FitMapToView(instant: false);

    private void HandleHotkeys()
    {
        if (Keyboard.current == null) return;

        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null &&
            EventSystem.current.currentSelectedGameObject.GetComponent<InputField>() != null)
        {
            return;
        }

        if (Keyboard.current[recenterKey].wasPressedThisFrame)
        {
            FitMapToView(instant: false);
        }
    }

    #region 3D Globe Orbit Controls

    private void ApplyGlobeCameraTransform()
    {
        float yawRad = _globeYawDeg * Mathf.Deg2Rad;
        float pitchRad = _globePitchDeg * Mathf.Deg2Rad;
        float cosP = Mathf.Cos(pitchRad);

        // At yaw=0, pitch=0: camera sits at (0, 0, -distance) facing Prime Meridian on -Z
        Vector3 pos = new Vector3(
            _globeDistance * cosP * Mathf.Sin(yawRad),
            _globeDistance * Mathf.Sin(pitchRad),
            -_globeDistance * cosP * Mathf.Cos(yawRad));

        transform.position = pos;
        transform.LookAt(Vector3.zero, Vector3.up);
    }

    private void HandleGlobeKeyboardOrbit()
    {
        if (Keyboard.current == null) return;
        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null &&
            EventSystem.current.currentSelectedGameObject.GetComponent<InputField>() != null)
            return;

        Vector2 input = Vector2.zero;
        if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) input.y += 1f;
        if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) input.y -= 1f;
        if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) input.x -= 1f;
        if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) input.x += 1f;

        if (input.sqrMagnitude > 0f)
        {
            _isRecentering = false;
            float zoomScale = Mathf.Clamp((_globeDistance - VectorWorldMapRenderer.GlobeRadius) / 18f, 0.25f, 1.35f);
            _globeYawDeg += input.x * 55f * zoomScale * Time.deltaTime;
            _globePitchDeg = Mathf.Clamp(_globePitchDeg + input.y * 45f * zoomScale * Time.deltaTime, -82f, 82f);
        }
    }

    private void HandleGlobeMouseOrbit()
    {
        Vector2 mousePos = Mouse.current.position.ReadValue();
        bool sculpting = WorldGenerator.WorldGeneratorInstance != null && WorldGenerator.WorldGeneratorInstance.IsSculptingToolActive;
        bool leftPressed = !sculpting && Mouse.current.leftButton.wasPressedThisFrame;
        bool midPressed = Mouse.current.middleButton.wasPressedThisFrame || (sculpting && Mouse.current.rightButton.wasPressedThisFrame);

        if (leftPressed || midPressed)
        {
            if (!IsPointerOverControlUI(mousePos))
            {
                _isPointerDownOnMap = true;
                _isDragging = midPressed;
                IsDraggingOrDragged = _isDragging;
                _mouseDownPos = mousePos;
                _lastMousePos = mousePos;
            }
            else
            {
                _isPointerDownOnMap = false;
                _isDragging = false;
                IsDraggingOrDragged = false;
            }
        }

        bool buttonHeld = (!sculpting && Mouse.current.leftButton.isPressed) ||
                          Mouse.current.middleButton.isPressed ||
                          (sculpting && Mouse.current.rightButton.isPressed);
        if (_isPointerDownOnMap && buttonHeld)
        {
            if (!_isDragging && Vector2.Distance(mousePos, _mouseDownPos) >= dragThresholdPixels)
            {
                _isDragging = true;
                IsDraggingOrDragged = true;
                _lastMousePos = mousePos;
            }

            if (_isDragging)
            {
                _isRecentering = false;
                Vector2 delta = mousePos - _lastMousePos;
                float sensitivity = Mathf.Clamp((_globeDistance - VectorWorldMapRenderer.GlobeRadius) / 18f, 0.14f, 1.15f) * 0.28f;
                // Dragging right spins the planet right (decreases camera yaw)
                _globeYawDeg -= delta.x * sensitivity;
                _globePitchDeg = Mathf.Clamp(_globePitchDeg - delta.y * sensitivity, -82f, 82f);
                _lastMousePos = mousePos;
            }
        }

        if (!buttonHeld)
        {
            _isPointerDownOnMap = false;
            _isDragging = false;
        }
    }

    private void HandleGlobeZoom()
    {
        float scrollY = Mouse.current.scroll.ReadValue().y;
        if (Mathf.Abs(scrollY) < 0.01f)
            return;

        Vector2 mousePos = Mouse.current.position.ReadValue();
        if (IsPointerOverControlUI(mousePos))
            return;

        _isRecentering = false;
        float notches = Mathf.Clamp(scrollY / 120f, -3f, 3f);
        if (Mathf.Abs(notches) < 0.1f)
            notches = Mathf.Sign(scrollY);

        float alt = _globeDistance - VectorWorldMapRenderer.GlobeRadius;
        float nextAlt = alt * Mathf.Pow(zoomFactorPerNotch, notches);
        _globeDistance = Mathf.Clamp(VectorWorldMapRenderer.GlobeRadius + nextAlt, GlobeMinDist, GlobeMaxDist);
    }

    private void HandleGlobeRecentering()
    {
        if (!_isRecentering) return;

        float t = Mathf.Clamp01(recenterSpeed * Time.deltaTime);
        _globeYawDeg = Mathf.LerpAngle(_globeYawDeg, _targetGlobeYawDeg, t);
        _globePitchDeg = Mathf.Lerp(_globePitchDeg, _targetGlobePitchDeg, t);
        _globeDistance = Mathf.Lerp(_globeDistance, _targetGlobeDistance, t);

        if (Mathf.Abs(Mathf.DeltaAngle(_globeYawDeg, _targetGlobeYawDeg)) < 0.2f &&
            Mathf.Abs(_globePitchDeg - _targetGlobePitchDeg) < 0.2f &&
            Mathf.Abs(_globeDistance - _targetGlobeDistance) < 0.05f)
        {
            _globeYawDeg = _targetGlobeYawDeg;
            _globePitchDeg = _targetGlobePitchDeg;
            _globeDistance = _targetGlobeDistance;
            _isRecentering = false;
        }
    }

    #endregion

    #region 2D Map Controls

    private void HandleRecentering()
    {
        if (!_isRecentering)
            return;

        float t = Mathf.Clamp01(recenterSpeed * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, _recenterTarget, t);
        m_MainCamera.orthographicSize = Mathf.Lerp(m_MainCamera.orthographicSize, _targetZoom, t);

        if (Vector3.Distance(transform.position, _recenterTarget) < 0.05f &&
            Mathf.Abs(m_MainCamera.orthographicSize - _targetZoom) < 0.05f)
        {
            transform.position = _recenterTarget;
            m_MainCamera.orthographicSize = _targetZoom;
            _isRecentering = false;
        }
    }

    private void HandleKeyboardPan()
    {
        if (Keyboard.current == null) return;

        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null &&
            EventSystem.current.currentSelectedGameObject.GetComponent<InputField>() != null)
        {
            return;
        }

        Vector2 input = Vector2.zero;
        if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) input.y += 1f;
        if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) input.y -= 1f;
        if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) input.x -= 1f;
        if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) input.x += 1f;

        if (input.sqrMagnitude > 0f)
        {
            _isRecentering = false;
            Vector3 movement = (Vector3)input.normalized * keyboardPanSpeed * m_MainCamera.orthographicSize * Time.deltaTime;
            transform.position += movement;
        }
    }

    private void HandleMousePan()
    {
        Vector2 mousePos = Mouse.current.position.ReadValue();
        bool sculpting = WorldGenerator.WorldGeneratorInstance != null && WorldGenerator.WorldGeneratorInstance.IsSculptingToolActive;
        bool leftPressed = !sculpting && Mouse.current.leftButton.wasPressedThisFrame;
        bool midPressed = Mouse.current.middleButton.wasPressedThisFrame || (sculpting && Mouse.current.rightButton.wasPressedThisFrame);

        if (leftPressed || midPressed)
        {
            if (!IsPointerOverControlUI(mousePos))
            {
                _isPointerDownOnMap = true;
                _isDragging = midPressed;
                IsDraggingOrDragged = _isDragging;
                _mouseDownPos = mousePos;
                _lastMousePos = mousePos;
            }
            else
            {
                _isPointerDownOnMap = false;
                _isDragging = false;
                IsDraggingOrDragged = false;
            }
        }

        bool buttonHeld = (!sculpting && Mouse.current.leftButton.isPressed) ||
                          Mouse.current.middleButton.isPressed ||
                          (sculpting && Mouse.current.rightButton.isPressed);
        if (_isPointerDownOnMap && buttonHeld)
        {
            if (!_isDragging && Vector2.Distance(mousePos, _mouseDownPos) >= dragThresholdPixels)
            {
                _isDragging = true;
                IsDraggingOrDragged = true;
                _lastMousePos = mousePos;
            }

            if (_isDragging)
            {
                _isRecentering = false;
                Vector3 prevWorld = m_MainCamera.ScreenToWorldPoint(new Vector3(_lastMousePos.x, _lastMousePos.y, 0f));
                Vector3 currWorld = m_MainCamera.ScreenToWorldPoint(new Vector3(mousePos.x, mousePos.y, 0f));
                Vector3 worldDelta = prevWorld - currWorld;
                worldDelta.z = 0f;
                transform.position += worldDelta * mousePanSpeed;
                _lastMousePos = mousePos;
            }
        }

        if (!buttonHeld)
        {
            _isPointerDownOnMap = false;
            _isDragging = false;
        }
    }

    private void HandleEdgePan()
    {
        if (!enableEdgePan)
            return;

        Vector2 mousePos = Mouse.current.position.ReadValue();
        if (IsPointerOverControlUI(mousePos))
            return;

        Vector2 direction = Vector2.zero;
        if (mousePos.x <= edgePanThreshold) direction.x -= 1f;
        if (mousePos.x >= Screen.width - edgePanThreshold) direction.x += 1f;
        if (mousePos.y <= edgePanThreshold) direction.y -= 1f;
        if (mousePos.y >= Screen.height - edgePanThreshold) direction.y += 1f;

        if (direction == Vector2.zero)
            return;

        transform.position += (Vector3)direction.normalized * edgePanSpeed * m_MainCamera.orthographicSize * Time.deltaTime;
    }

    private void HandleZoom()
    {
        float scrollY = Mouse.current.scroll.ReadValue().y;
        if (Mathf.Abs(scrollY) < 0.01f)
            return;

        Vector2 mousePos = Mouse.current.position.ReadValue();
        if (IsPointerOverControlUI(mousePos))
            return;

        _isRecentering = false;

        Vector3 worldBefore = m_MainCamera.ScreenToWorldPoint(new Vector3(mousePos.x, mousePos.y, 0f));

        float notches = Mathf.Clamp(scrollY / 120f, -3f, 3f);
        if (Mathf.Abs(notches) < 0.1f)
            notches = Mathf.Sign(scrollY);

        float nextSize = m_MainCamera.orthographicSize * Mathf.Pow(zoomFactorPerNotch, notches);
        m_MainCamera.orthographicSize = Mathf.Clamp(nextSize, minZoom, maxZoom);

        Vector3 worldAfter = m_MainCamera.ScreenToWorldPoint(new Vector3(mousePos.x, mousePos.y, 0f));
        Vector3 offset = worldBefore - worldAfter;
        offset.z = 0f;
        transform.position += offset;
    }

    private void ClampToBounds()
    {
        RectTransform bounds = GetMapBoundsRect();
        if (bounds == null)
            return;

        Vector3[] corners = new Vector3[4];
        bounds.GetWorldCorners(corners);

        float left = corners[0].x;
        float bottom = corners[0].y;
        float right = corners[2].x;
        float top = corners[2].y;

        float camHeight = m_MainCamera.orthographicSize;
        float camWidth = camHeight * m_MainCamera.aspect;

        float horizontalPadding = camWidth * screenPaddingPercent;
        float verticalPadding = camHeight * screenPaddingPercent;

        Vector3 pos = transform.position;
        pos.x = Mathf.Clamp(pos.x, left - horizontalPadding, right + horizontalPadding);
        pos.y = Mathf.Clamp(pos.y, bottom - verticalPadding, top + verticalPadding);
        transform.position = pos;
    }

    #endregion

    /// <summary>
    /// Returns true when the pointer is over a blocking HUD control (settings/inspector panel),
    /// and false when the pointer is over empty space or the map RawImage itself.
    /// </summary>
    public bool IsPointerOverControlUI(Vector2 screenPos)
    {
        if (EventSystem.current == null)
            return false;

        var data = new PointerEventData(EventSystem.current) { position = screenPos };
        _uiRaycastResults.Clear();
        EventSystem.current.RaycastAll(data, _uiRaycastResults);

        RawImage mapImg = WorldGenerator.WorldGeneratorInstance?.mapDisplay?.MapDisplayImgTarget;
        for (int i = 0; i < _uiRaycastResults.Count; i++)
        {
            GameObject go = _uiRaycastResults[i].gameObject;
            if (go == null) continue;
            if (mapImg != null && go == mapImg.gameObject)
                return false;
            return true;
        }
        return false;
    }
}
