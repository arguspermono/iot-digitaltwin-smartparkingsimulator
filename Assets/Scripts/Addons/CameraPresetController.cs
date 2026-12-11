using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SmartParking.Addons
{
    /// <summary>
    /// Smoothly transitions the Main Camera between predefined preset viewpoints and runs a
    /// cinematic Auto Tour:
    ///   1. Spectate Orbit - a smooth 360 degree orbit around the centre of the parking lot.
    ///   2. Gate In -> Area Parkir -> Gate Out -> Overview, each held for autoTourInterval seconds.
    ///   3. Repeat.
    /// Clicking any preset button stops the tour immediately so the camera is never contested.
    /// Also highlights the active camera button (selected preset and/or Auto Tour).
    /// </summary>
    public class CameraPresetController : MonoBehaviour
    {
        [Header("Camera Presets")]
        [SerializeField] private Transform camPosDefault;
        [SerializeField] private Transform camPosOverview;
        [SerializeField] private Transform camPosGateIn;
        [SerializeField] private Transform camPosParking;
        [SerializeField] private Transform camPosGateOut;

        [Header("Transition Settings")]
        [SerializeField] private float moveSpeed = 5f;
        [SerializeField] private float rotateSpeed = 5f;

        [Header("Auto Tour Settings")]
        [SerializeField] private bool isAutoTourActive = false;
        [Tooltip("Seconds the camera holds on each preset during the tour")]
        [SerializeField] private float autoTourInterval = 3.5f;
        [SerializeField] private Image autoTourButtonImage;
        [SerializeField] private TMP_Text autoTourButtonLabel;
        [SerializeField] private Color activeTourColor = new Color(0.133f, 0.773f, 0.369f, 1f);
        [SerializeField] private Color inactiveTourColor = new Color(0.141f, 0.153f, 0.180f, 1f);

        [Header("Spectate Orbit (Auto Tour phase 1)")]
        [Tooltip("Optional orbit pivot. Empty = centre of all ParkingSlot objects")]
        [SerializeField] private Transform orbitCenter;
        [SerializeField] private float orbitDuration = 8f;
        [Tooltip("Degrees travelled during one orbit phase")]
        [SerializeField] private float orbitDegrees = 360f;
        [Tooltip("0 = automatic (based on parking lot size)")]
        [SerializeField] private float orbitRadius = 0f;
        [SerializeField] private float orbitHeight = 13f;
        [Tooltip("Height offset of the look-at point above the centre")]
        [SerializeField] private float orbitLookHeight = 0.5f;
        [Tooltip("Seconds to ease from the current view onto the orbit path")]
        [SerializeField] private float orbitBlendIn = 1.2f;

        [Header("Active Button Highlight")]
        [SerializeField] private Image btnOverviewImage;
        [SerializeField] private Image btnGateInImage;
        [SerializeField] private Image btnParkingImage;
        [SerializeField] private Image btnGateOutImage;
        [SerializeField] private Color activePresetColor = new Color(0.18f, 0.55f, 0.95f, 1f);

        [Header("Button Label Colors")]
        [SerializeField] private Color activeLabelColor = Color.white;
        [SerializeField] private Color inactiveLabelColor = Color.white;
        [SerializeField] private Color tourActiveLabelColor = Color.white;

        private Transform _currentTarget;
        private Coroutine _tourCoroutine;
        private Camera _mainCamera;

        private bool _orbiting;
        private float _orbitAngle;      // degrees
        private float _orbitSpeed;      // degrees / second
        private float _orbitBlend;      // 0..1 ease-in weight
        private Vector3 _center;
        private float _radius;

        public bool IsOrbiting { get { return _orbiting; } }
        public bool IsAutoTourActive { get { return isAutoTourActive; } }

        private void Start()
        {
            _mainCamera = Camera.main;
            _currentTarget = null; // Keep initial Main Camera angle until user selects a preset
            ComputeOrbitPivot();
            if (isAutoTourActive)
            {
                isAutoTourActive = false;
                ToggleAutoTour();
            }
            UpdateAutoTourVisuals();
            UpdateButtonHighlights();
        }

        private void Update()
        {
            if (_mainCamera == null)
            {
                _mainCamera = Camera.main;
                if (_mainCamera == null) return;
            }

            Transform cam = _mainCamera.transform;
            float dt = Time.deltaTime;

            if (_orbiting)
            {
                _orbitAngle += _orbitSpeed * dt;
                _orbitBlend = Mathf.MoveTowards(_orbitBlend, 1f, dt / Mathf.Max(0.01f, orbitBlendIn));

                float rad = _orbitAngle * Mathf.Deg2Rad;
                Vector3 desired = _center + new Vector3(Mathf.Cos(rad) * _radius, orbitHeight, Mathf.Sin(rad) * _radius);
                Vector3 look = _center + Vector3.up * orbitLookHeight;

                // Ease in: start following loosely, then lock onto the circular path.
                float follow = Mathf.Lerp(moveSpeed * 0.4f, moveSpeed * 2f, _orbitBlend);
                cam.position = Vector3.Lerp(cam.position, desired, 1f - Mathf.Exp(-follow * dt));

                Vector3 dir = look - cam.position;
                if (dir.sqrMagnitude > 0.0001f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(dir.normalized, Vector3.up);
                    float turn = Mathf.Lerp(rotateSpeed * 0.5f, rotateSpeed * 3f, _orbitBlend);
                    cam.rotation = Quaternion.Slerp(cam.rotation, targetRot, 1f - Mathf.Exp(-turn * dt));
                }
                return;
            }

            if (_currentTarget != null)
            {
                cam.position = Vector3.Lerp(cam.position, _currentTarget.position, dt * moveSpeed);
                cam.rotation = Quaternion.Slerp(cam.rotation, _currentTarget.rotation, dt * rotateSpeed);
            }
        }

        // ------------------------------------------------------------------ presets

        public void SelectPreset(Transform target)
        {
            StopAutoTour(); // manual input always wins over the tour
            _currentTarget = target;
            UpdateButtonHighlights();
        }

        public void SelectDefault() => SelectPreset(camPosDefault);
        public void SelectOverview() => SelectPreset(camPosOverview);
        public void SelectGateIn() => SelectPreset(camPosGateIn);
        public void SelectParking() => SelectPreset(camPosParking);
        public void SelectGateOut() => SelectPreset(camPosGateOut);

        // ------------------------------------------------------------------ auto tour

        public void ToggleAutoTour()
        {
            if (isAutoTourActive)
            {
                StopAutoTour();
                return;
            }

            isAutoTourActive = true;
            if (_tourCoroutine != null) StopCoroutine(_tourCoroutine);
            _tourCoroutine = StartCoroutine(AutoTourRoutine());
            UpdateAutoTourVisuals();
        }

        private void StopAutoTour()
        {
            isAutoTourActive = false;
            _orbiting = false;
            if (_tourCoroutine != null)
            {
                StopCoroutine(_tourCoroutine);
                _tourCoroutine = null;
            }
            UpdateAutoTourVisuals();
        }

        private IEnumerator AutoTourRoutine()
        {
            Transform[] stops = { camPosGateIn, camPosParking, camPosGateOut, camPosOverview };

            while (isAutoTourActive)
            {
                // Phase 1: spectate orbit around the lot
                BeginOrbit();
                yield return new WaitForSeconds(orbitDuration);
                _orbiting = false;

                // Phase 2: important viewpoints
                for (int i = 0; i < stops.Length && isAutoTourActive; i++)
                {
                    if (stops[i] == null) continue;
                    _currentTarget = stops[i];
                    UpdateButtonHighlights();
                    UpdateAutoTourVisuals();
                    yield return new WaitForSeconds(autoTourInterval);
                }
            }
        }

        private void BeginOrbit()
        {
            ComputeOrbitPivot();
            _currentTarget = null;
            _orbitSpeed = orbitDegrees / Mathf.Max(0.5f, orbitDuration);
            _orbitBlend = 0f;

            // Start the orbit at the camera's current bearing so there is no jump.
            if (_mainCamera != null)
            {
                Vector3 off = _mainCamera.transform.position - _center;
                _orbitAngle = Mathf.Atan2(off.z, off.x) * Mathf.Rad2Deg;
            }

            _orbiting = true;
            UpdateButtonHighlights();
            UpdateAutoTourVisuals();
        }

        private void ComputeOrbitPivot()
        {
            if (orbitCenter != null)
            {
                _center = orbitCenter.position;
                _radius = orbitRadius > 0f ? orbitRadius : 18f;
                return;
            }

            ParkingSlot[] slots = FindObjectsOfType<ParkingSlot>();
            if (slots.Length == 0)
            {
                _center = Vector3.zero;
                _radius = orbitRadius > 0f ? orbitRadius : 18f;
                return;
            }

            Bounds b = new Bounds(SlotPos(slots[0]), Vector3.zero);
            for (int i = 1; i < slots.Length; i++) b.Encapsulate(SlotPos(slots[i]));
            _center = new Vector3(b.center.x, 0f, b.center.z);

            float half = Mathf.Max(b.extents.x, b.extents.z);
            _radius = orbitRadius > 0f ? orbitRadius : half + 10f;
        }

        private static Vector3 SlotPos(ParkingSlot s)
        {
            return s.slotIndicatorRenderer != null ? s.slotIndicatorRenderer.bounds.center : s.transform.position;
        }

        // ------------------------------------------------------------------ visuals

        private void UpdateAutoTourVisuals()
        {
            if (autoTourButtonImage != null)
            {
                autoTourButtonImage.color = isAutoTourActive ? activeTourColor : inactiveTourColor;
            }

            if (autoTourButtonLabel != null)
            {
                string label = !isAutoTourActive ? "Auto Tour" : (_orbiting ? "Tour: Orbit" : "Tour: ON");
                if (autoTourButtonLabel.text != label) autoTourButtonLabel.text = label;
                autoTourButtonLabel.fontStyle = isAutoTourActive ? FontStyles.Bold : FontStyles.Normal;
                autoTourButtonLabel.color = isAutoTourActive ? tourActiveLabelColor : inactiveLabelColor;
            }
        }

        // Highlights the button whose preset is the current camera target.
        private void UpdateButtonHighlights()
        {
            StyleButton(btnOverviewImage, camPosOverview);
            StyleButton(btnGateInImage, camPosGateIn);
            StyleButton(btnParkingImage, camPosParking);
            StyleButton(btnGateOutImage, camPosGateOut);
        }

        private void StyleButton(Image img, Transform preset)
        {
            if (img == null) return;
            bool active = !_orbiting && preset != null && _currentTarget == preset;
            img.color = active ? activePresetColor : inactiveTourColor;

            TMP_Text label = img.GetComponentInChildren<TMP_Text>();
            if (label != null)
            {
                label.fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
                label.color = active ? activeLabelColor : inactiveLabelColor;
            }
        }
    }
}
