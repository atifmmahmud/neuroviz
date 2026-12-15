using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace NeuroViz
{
    /// <summary>
    /// Unity Scene-view style camera controls <br/>
    ///     Right mouse (hold): look around <br/>
    ///         + W/A/S/D: move, Q/E: down/up, Shift: faster, Scroll: change fly speed <br/>
    ///     Alt + left mouse drag: orbit around the pivot <br/>
    ///     Alt + right mouse drag: dolly zoom <br/>
    ///     Middle mouse drag: pan <br/>
    ///     Scroll wheel: zoom toward the pivot <br/>
    ///     Arrow keys: move without the mouse <br/>
    ///     F: frame the focused region (<see cref="BrainRegionNavigator"/>), the selected area (<see cref="BrainStateManager"/>) or <see cref="focusTarget"/> <br/>
    /// Works on the camera itself or on another GameObject (uses <see cref="targetCamera"/>, defaulting to Camera.main)
    /// </summary>
    public class CameraController : MonoBehaviour
    {
        /// <summary>
        /// Camera to drive. If empty, uses the Camera on this GameObject, then Camera.main
        /// </summary>
        [Header("Camera")]
        public Camera targetCamera;

        /// <summary>
        /// Base fly speed in units/second. Scroll while holding right mouse to change it
        /// </summary>
        [Header("Fly (hold right mouse)")]
        public float flySpeed = 3f;

        /// <summary>
        /// Lowest fly speed reachable by scrolling
        /// </summary>
        public float minFlySpeed = 0.01f;

        /// <summary>
        /// Highest fly speed reachable by scrolling
        /// </summary>
        public float maxFlySpeed = 100f;

        /// <summary>
        /// Speed multiplier while Shift is held
        /// </summary>
        public float shiftMultiplier = 4f;

        /// <summary>
        /// How quickly movement speeds up while keys are held (like the Scene view)
        /// </summary>
        public float acceleration = 2f;

        /// <summary>
        /// Cap on the held-key speed-up
        /// </summary>
        public float maxAccelerationBoost = 4f;

        /// <summary>
        /// Degrees of rotation per pixel of mouse movement while flying
        /// </summary>
        public float lookSensitivity = 0.1f;

        /// <summary>
        /// Hide and lock the cursor while flying
        /// </summary>
        public bool lockCursorWhileFlying = true;

        /// <summary>
        /// Degrees of rotation per pixel of mouse movement while orbiting
        /// </summary>
        [Header("Orbit / Pan / Zoom")]
        public float orbitSensitivity = 0.15f;

        /// <summary>
        /// 1 = the scene moves exactly with the cursor
        /// </summary>
        public float panSensitivity = 1f;

        /// <summary>
        /// Roughly the fraction of the pivot distance zoomed per scroll notch
        /// </summary>
        public float scrollZoomSensitivity = 0.08f;

        /// <summary>
        /// Zoom per pixel for Alt + right mouse drag
        /// </summary>
        public float dragZoomSensitivity = 0.005f;

        /// <summary>
        /// Closest the camera gets to the pivot; zooming further pushes the pivot forward
        /// </summary>
        public float minDistance = 0.02f;

        /// <summary>
        /// Stop the camera flipping over the top/bottom
        /// </summary>
        public bool clampPitch = true;

        /// <summary>
        /// Framed by F when nothing is focused/selected, and optionally on Start
        /// </summary>
        [Header("Focus (F)")]
        public Transform focusTarget;

        /// <summary>
        /// Frame <see cref="focusTarget"/> when the scene starts
        /// </summary>
        public bool frameFocusTargetOnStart = false;

        /// <summary>
        /// Also frame automatically whenever <see cref="BrainRegionNavigator"/> focuses a new region
        /// </summary>
        public bool frameOnRegionFocus = false;

        /// <summary>
        /// Seconds the framing animation takes
        /// </summary>
        public float focusDuration = 0.25f;

        /// <summary>
        /// Extra room around the framed object (1 = tight fit)
        /// </summary>
        public float framePadding = 1.1f;

        /// <summary>
        /// Ignore mouse presses and scrolling while the pointer is over UI
        /// </summary>
        [Header("Misc")]
        public bool ignoreInputOverUI = true;

        /// <summary>
        /// Briefly show the fly speed when it changes
        /// </summary>
        public bool showSpeedOverlay = true;

        /// <summary>
        /// Where the camera orbits and zooms toward
        /// </summary>
        public Vector3 Pivot => _pivot;

        private enum DragMode { None, Fly, Orbit, Pan, DollyZoom }

        private Camera _cam;
        private Transform _camTransform;
        private DragMode _mode = DragMode.None;
        private int _dragButton = -1;
        private float _yaw, _pitch;
        private Vector3 _pivot;
        private float _distance = 2f;
        private float _boost = 1f;

        /// <summary>
        /// Last pose we applied, used to notice when other code moves the camera (e.g. <see cref="BrainStateManager.ReFocusBrain"/>)
        /// </summary>
        private Vector3 _lastAppliedPosition;
        private Quaternion _lastAppliedRotation;

        private bool _focusing;
        private float _focusT;
        private Vector3 _focusFromPivot, _focusToPivot;
        private float _focusFromDist, _focusToDist;

        private float _speedOverlayUntil;
        private bool _subscribedToNavigator;

        private void Start()
        {
            _cam = targetCamera != null ? targetCamera : GetComponent<Camera>();
            if (_cam == null) _cam = Camera.main;
            if (_cam == null)
            {
                Debug.LogError("[CameraController] No camera found.", this);
                enabled = false;
                return;
            }
            _camTransform = _cam.transform;
            SyncFromTransform();

            if (frameFocusTargetOnStart && focusTarget != null) Frame(focusTarget, true);

            if (BrainRegionNavigator.Instance != null)
            {
                BrainRegionNavigator.Instance.onFocusChanged.AddListener(OnRegionFocusChanged);
                _subscribedToNavigator = true;
            }
        }

        private void OnDestroy()
        {
            if (_subscribedToNavigator && BrainRegionNavigator.Instance != null)
                BrainRegionNavigator.Instance.onFocusChanged.RemoveListener(OnRegionFocusChanged);
        }

        private void OnDisable() => ReleaseCursor();

        private void LateUpdate()
        {
            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            if (mouse == null || _camTransform == null) return;

            // Someone else moved the camera: pick up from where it is now
            if (_camTransform.position != _lastAppliedPosition || _camTransform.rotation != _lastAppliedRotation)
            {
                SyncFromTransform();
                _focusing = false;
            }

            float dt = Time.unscaledDeltaTime;
            Vector2 mouseDelta = mouse.delta.ReadValue();
            float scroll = ScrollNotches(mouse);
            bool alt = keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed);
            bool shift = keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);

            // Begin a drag
            if (_mode == DragMode.None)
            {
                bool overUI = ignoreInputOverUI && PointerOverUI();
                if (!overUI)
                {
                    if (mouse.rightButton.wasPressedThisFrame) BeginDrag(alt ? DragMode.DollyZoom : DragMode.Fly, 1);
                    else if (mouse.middleButton.wasPressedThisFrame) BeginDrag(DragMode.Pan, 2);
                    else if (alt && mouse.leftButton.wasPressedThisFrame) BeginDrag(DragMode.Orbit, 0);
                }
                if (_mode != DragMode.None) mouseDelta = Vector2.zero; // no jump on the first frame
            }
            else if (!ButtonHeld(mouse, _dragButton))
            {
                if (_mode == DragMode.Fly) ReleaseCursor();
                _mode = DragMode.None;
                _dragButton = -1;
            }

            switch (_mode)
            {
                case DragMode.Fly:
                    UpdateFly(keyboard, mouseDelta, scroll, shift, dt);
                    scroll = 0f;
                    break;
                case DragMode.Orbit:
                    _yaw += mouseDelta.x * orbitSensitivity;
                    _pitch -= mouseDelta.y * orbitSensitivity;
                    ClampPitch();
                    break;
                case DragMode.Pan:
                    Pan(mouseDelta);
                    break;
                case DragMode.DollyZoom:
                    Zoom((mouseDelta.x + mouseDelta.y) * dragZoomSensitivity);
                    break;
            }

            // Scroll zoom (when not flying)
            if (Mathf.Abs(scroll) > 0.0001f && !(ignoreInputOverUI && _mode == DragMode.None && PointerOverUI()))
            {
                _focusing = false;
                Zoom(scroll * scrollZoomSensitivity);
            }

            bool typing = BrainRegionSearch.IsTyping; // don't react to keys typed into the search bar
            if (_mode != DragMode.Fly && keyboard != null && !typing) UpdateArrowKeys(keyboard, shift, dt);

            if (keyboard != null && !typing && keyboard.fKey.wasPressedThisFrame && _mode == DragMode.None)
            {
                Transform target = GetFrameTarget();
                if (target != null) Frame(target, false);
            }

            UpdateFocusAnimation(dt);
            ApplyTransform();
        }

        // ------------------------------------------------------------------ modes

        private void BeginDrag(DragMode mode, int button)
        {
            _mode = mode;
            _dragButton = button;
            _focusing = false;
            _boost = 1f;
            if (mode == DragMode.Fly && lockCursorWhileFlying)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        /// <summary>
        /// Mouse look rotates in place (camera position fixed, pivot moves); WASD/QE move both
        /// </summary>
        private void UpdateFly(Keyboard keyboard, Vector2 mouseDelta, float scroll, bool shift, float dt)
        {
            Vector3 camPos = _camTransform.position;
            _yaw += mouseDelta.x * lookSensitivity;
            _pitch -= mouseDelta.y * lookSensitivity;
            ClampPitch();
            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            _pivot = camPos + rot * Vector3.forward * _distance;

            // Scroll while flying changes speed, like the Scene view
            if (Mathf.Abs(scroll) > 0.0001f)
            {
                flySpeed = Mathf.Clamp(flySpeed * Mathf.Pow(1.2f, scroll), minFlySpeed, maxFlySpeed);
                _speedOverlayUntil = Time.unscaledTime + 1f;
            }

            if (keyboard == null) return;
            Vector3 input = Vector3.zero;
            if (keyboard.wKey.isPressed) input += Vector3.forward;
            if (keyboard.sKey.isPressed) input += Vector3.back;
            if (keyboard.dKey.isPressed) input += Vector3.right;
            if (keyboard.aKey.isPressed) input += Vector3.left;
            if (keyboard.eKey.isPressed) input += Vector3.up;
            if (keyboard.qKey.isPressed) input += Vector3.down;

            if (input.sqrMagnitude > 0f)
            {
                _boost = Mathf.Min(_boost + acceleration * dt, maxAccelerationBoost);
                float speed = flySpeed * _boost * (shift ? shiftMultiplier : 1f);
                // Q/E move along world up, like the Scene view
                Vector3 move = rot * new Vector3(input.x, 0f, input.z) + Vector3.up * input.y;
                _pivot += move.normalized * speed * dt;
            }
            else
            {
                _boost = 1f;
            }
        }

        /// <summary>
        /// Arrow keys move on the horizontal plane, like the Scene view
        /// </summary>
        private void UpdateArrowKeys(Keyboard keyboard, bool shift, float dt)
        {
            Vector3 input = Vector3.zero;
            if (keyboard.upArrowKey.isPressed) input += Vector3.forward;
            if (keyboard.downArrowKey.isPressed) input += Vector3.back;
            if (keyboard.rightArrowKey.isPressed) input += Vector3.right;
            if (keyboard.leftArrowKey.isPressed) input += Vector3.left;
            if (input.sqrMagnitude == 0f) return;

            _focusing = false;
            float speed = flySpeed * (shift ? shiftMultiplier : 1f);
            _pivot += Quaternion.Euler(0f, _yaw, 0f) * input.normalized * speed * dt;
        }

        /// <summary>
        /// Moves the pivot so the scene under the cursor follows the mouse
        /// </summary>
        private void Pan(Vector2 mouseDelta)
        {
            float worldPerPixel = _cam.orthographic
                ? 2f * _cam.orthographicSize / Screen.height
                : 2f * _distance * Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;

            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            _pivot -= (rot * Vector3.right * mouseDelta.x + rot * Vector3.up * mouseDelta.y) * worldPerPixel * panSensitivity;
        }

        /// <summary>
        /// Positive amount zooms in. Past <see cref="minDistance"/> the pivot is pushed forward so you can zoom through
        /// </summary>
        private void Zoom(float amount)
        {
            float newDistance = _distance * Mathf.Exp(-amount);
            if (newDistance < minDistance)
            {
                Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
                _pivot += rot * Vector3.forward * (amount * Mathf.Max(flySpeed, 0.1f) * 0.1f);
                newDistance = minDistance;
            }
            _distance = newDistance;
        }

        // ------------------------------------------------------------------ framing

        /// <summary>
        /// What F frames: the navigator's focused region, then the v1 selected area, then <see cref="focusTarget"/>
        /// </summary>
        private Transform GetFrameTarget()
        {
            if (BrainRegionNavigator.Instance != null && BrainRegionNavigator.Instance.CurrentFocus != null)
                return BrainRegionNavigator.Instance.CurrentFocus.transform;
            if (BrainStateManager.Instance != null && BrainStateManager.Instance.currentSelectedArea != null)
                return BrainStateManager.Instance.currentSelectedArea.transform;
            return focusTarget;
        }

        private void OnRegionFocusChanged(BrainRegion region)
        {
            if (frameOnRegionFocus && region != null && _camTransform != null) Frame(region.transform, false);
        }

        /// <summary>
        /// Frames a transform and its child renderers, like pressing F in the editor
        /// </summary>
        /// <param name="target">What to frame</param>
        /// <param name="instant">Skip the animation</param>
        public void Frame(Transform target, bool instant = false)
        {
            if (target == null || _cam == null) return;

            // Include hidden renderers too: a focused mesh with nested parts hides itself
            bool hasBounds = false;
            Bounds bounds = new Bounds(target.position, Vector3.zero);
            foreach (Renderer r in target.GetComponentsInChildren<Renderer>(true))
            {
                Bounds rb = r.bounds;
                if (rb.size == Vector3.zero) continue;
                if (!hasBounds) { bounds = rb; hasBounds = true; }
                else bounds.Encapsulate(rb);
            }
            if (!hasBounds) bounds = new Bounds(target.position, Vector3.one * 0.1f);

            float radius = Mathf.Max(bounds.extents.magnitude, 0.001f) * framePadding;
            float vFov = _cam.fieldOfView * Mathf.Deg2Rad;
            float hFov = 2f * Mathf.Atan(Mathf.Tan(vFov * 0.5f) * _cam.aspect);
            float fov = Mathf.Min(vFov, hFov);
            float targetDistance = _cam.orthographic ? radius * 2f : radius / Mathf.Sin(fov * 0.5f);

            if (instant || focusDuration <= 0f)
            {
                _pivot = bounds.center;
                _distance = targetDistance;
                _focusing = false;
                ApplyTransform();
                return;
            }

            _focusFromPivot = _pivot;
            _focusFromDist = _distance;
            _focusToPivot = bounds.center;
            _focusToDist = targetDistance;
            _focusT = 0f;
            _focusing = true;
        }

        private void UpdateFocusAnimation(float dt)
        {
            if (!_focusing) return;
            _focusT += dt / focusDuration;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_focusT));
            _pivot = Vector3.Lerp(_focusFromPivot, _focusToPivot, t);
            _distance = Mathf.Lerp(_focusFromDist, _focusToDist, t);
            if (_focusT >= 1f) _focusing = false;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// Rebuilds yaw/pitch/pivot from the camera's current pose, keeping the current pivot distance
        /// </summary>
        private void SyncFromTransform()
        {
            Vector3 e = _camTransform.eulerAngles;
            _yaw = e.y;
            _pitch = e.x > 180f ? e.x - 360f : e.x;
            ClampPitch();
            _pivot = _camTransform.position + _camTransform.forward * _distance;
            ApplyTransform();
        }

        private void ApplyTransform()
        {
            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            _camTransform.SetPositionAndRotation(_pivot - rot * Vector3.forward * _distance, rot);
            if (_cam.orthographic)
                _cam.orthographicSize = _distance * Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            _lastAppliedPosition = _camTransform.position;
            _lastAppliedRotation = _camTransform.rotation;
        }

        private void ClampPitch()
        {
            if (clampPitch) _pitch = Mathf.Clamp(_pitch, -89.9f, 89.9f);
        }

        private void ReleaseCursor()
        {
            if (Cursor.lockState != CursorLockMode.Locked) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private static bool ButtonHeld(Mouse mouse, int button) => button switch
        {
            0 => mouse.leftButton.isPressed,
            1 => mouse.rightButton.isPressed,
            2 => mouse.middleButton.isPressed,
            _ => false
        };

        /// <summary>
        /// Scroll in notches. Some Input System versions report 120 per notch on Windows, others about 1
        /// </summary>
        private static float ScrollNotches(Mouse mouse)
        {
            float y = mouse.scroll.ReadValue().y;
            return Mathf.Abs(y) >= 10f ? y / 120f : y;
        }

        private static bool PointerOverUI() =>
            EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

        private void OnGUI()
        {
            if (!showSpeedOverlay || Time.unscaledTime > _speedOverlayUntil) return;
            GUI.Label(new Rect(10, Screen.height - 30, 300, 24), $"Camera speed: {flySpeed:0.##}");
        }
    }
}
