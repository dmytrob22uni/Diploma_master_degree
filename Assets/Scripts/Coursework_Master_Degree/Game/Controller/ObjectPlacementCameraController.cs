using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Unity.Cinemachine;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Game.Controller
{
    /// <summary>
    /// Dedicated Cinemachine camera for bed placement. The orbit target is the
    /// centre of the printer's usable build volume, derived from the bed anchor
    /// and PrinterMotionBase.BuildVolume so it adapts to future printers.
    /// </summary>
    public sealed class ObjectPlacementCameraController : MonoBehaviour
    {
        private const int ActivePriority = 200;
        private const int InactivePriority = -1;
        private const string FocusProfileResourcePath =
            "PostProcessing/PostProcessFocusProfile";

        private static VolumeProfile cachedFocusProfileAsset;

        [Header("Framing")]
        [Range(20.0f, 80.0f)]
        public float FieldOfView = 50.0f;

        [Range(0.5f, 2.0f)]
        public float FitPadding = 1.15f;

        [Header("Orbit")]
        public float OrbitSensitivity = 0.3f;

        [Range(5.0f, 45.0f)]
        public float MinPitch = 15.0f;

        [Range(45.0f, 89.0f)]
        public float MaxPitch = 75.0f;

        public float InitialPitch = 35.0f;

        [Header("Zoom")]
        public float ZoomSensitivity = 0.0004f;

        [Min(0.0f)]
        [Tooltip("Minimum zoom distance as a fraction of the build-volume radius.")]
        public float MinZoomDistanceFactor = 0.55f;

        [Min(0.0f)]
        [Tooltip("Maximum zoom distance as a fraction of the build-volume radius.")]
        public float MaxZoomDistanceFactor = 5.0f;

        [Header("Focus")]
        public bool EnableDepthOfField = true;

        [Tooltip(
            "Optional authored depth-of-field profile. The Resources fallback " +
            "is what keeps the post-process shader variants in player builds.")]
        public VolumeProfile FocusProfile;

        [Tooltip(
            "Extra depth around the build volume kept inside the focus range.")]
        [Min(0.0f)]
        public float FocusPaddingMeters = 0.08f;

        [Range(10.0f, 100.0f)]
        public float FocalLength = 50.0f;

        [Range(1.0f, 32.0f)]
        [Tooltip("Widest aperture used for the strongest background blur.")]
        public float MinAperture = 1.4f;

        [Range(1.0f, 32.0f)]
        [Tooltip(
            "Smallest aperture the focus solver may use to keep the subject " +
            "sharp.")]
        public float MaxAperture = 16.0f;

        [Range(0.5f, 6.0f)]
        [Tooltip(
            "Allowed blur at the subject's near/far edges, in screen pixels.")]
        public float SubjectBlurPixels = 2.0f;

        [Tooltip("Seconds used to blend the background blur in and out.")]
        [Min(0.0f)]
        public float BlurTransitionDuration = 0.35f;

        private CinemachineCamera camera;
        private CinemachineBrain brain;
        private DeviceFocusController focusController;
        private Coroutine endRoutine;
        private Coroutine focusFadeRoutine;
        private GameObject focusVolumeObject;
        private Volume focusVolume;
        private VolumeProfile focusProfile;
        private DepthOfField depthOfField;

        private Vector3 center;
        private Vector3 up;
        private Vector3 forward;
        private float yaw;
        private float pitch;
        private float distance;
        private float minDistance;
        private float maxDistance;
        private float focusRadius;
        private bool isActive;

        public Camera EventCamera =>
            brain != null ? brain.OutputCamera : null;

        public Vector3 OrbitCenter => center;

        public void Begin(Printer printer, PrintBedAnchor anchor, Vector3 volume)
        {
            // A new placement always starts clean; an in-flight return blend
            // belongs to the previous placement and must not keep the old
            // camera around.
            StopEndRoutine();
            DestroyCamera();

            if (printer == null || anchor == null)
            {
                return;
            }

            focusController = FindFocusController();
            brain = focusController != null
                ? focusController.Brain
                : null;

            if (brain == null)
            {
                brain = FindAnyObjectByType<CinemachineBrain>();
            }

            CreateCamera();
            CreateFocusVolume();
            StartFocusFade(1.0f);

            up = anchor.transform.up.sqrMagnitude > 0.0001f
                ? anchor.transform.up.normalized
                : Vector3.up;
            forward = Vector3.ProjectOnPlane(
                anchor.transform.forward,
                up);

            if (forward.sqrMagnitude <= 0.0001f)
            {
                forward = Vector3.ProjectOnPlane(
                    anchor.transform.right,
                    up);
            }

            forward = forward.sqrMagnitude > 0.0001f
                ? forward.normalized
                : Vector3.forward;

            Vector3 usableVolume = volume;
            if (usableVolume.x <= 0.0f ||
                usableVolume.y <= 0.0f ||
                usableVolume.z <= 0.0f)
            {
                usableVolume = new Vector3(
                    anchor.PlateSize.x,
                    0.21f,
                    anchor.PlateSize.y);
            }

            // Centre of the allowed build-volume box: bed centre plus half the
            // usable height. Width/depth are centred on the bed by convention.
            center = anchor.SurfacePosition +
                up * (usableVolume.y * 0.5f);

            float radius = 0.5f * Mathf.Sqrt(
                usableVolume.x * usableVolume.x +
                usableVolume.y * usableVolume.y +
                usableVolume.z * usableVolume.z);
            focusRadius = radius;

            float tanHalfFov = Mathf.Tan(
                FieldOfView * 0.5f * Mathf.Deg2Rad);
            float fitDistance = radius /
                Mathf.Max(0.1f, tanHalfFov) * FitPadding;

            minDistance = Mathf.Max(
                0.05f,
                radius * Mathf.Max(0.0f, MinZoomDistanceFactor));

            maxDistance = Mathf.Max(
                minDistance + 0.01f,
                radius * Mathf.Max(
                    MinZoomDistanceFactor + 0.01f,
                    MaxZoomDistanceFactor));

            distance = Mathf.Clamp(fitDistance, minDistance, maxDistance);

            yaw = 0.0f;
            pitch = Mathf.Clamp(InitialPitch, MinPitch, MaxPitch);

            Apply();
            camera.Priority = ActivePriority;
            isActive = true;
        }

        public void Orbit(Vector2 delta)
        {
            if (!isActive)
            {
                return;
            }

            yaw += delta.x * OrbitSensitivity;
            pitch = Mathf.Clamp(
                pitch - delta.y * OrbitSensitivity,
                MinPitch,
                MaxPitch);

            Apply();
        }

        public void Zoom(float delta)
        {
            if (!isActive)
            {
                return;
            }

            distance = Mathf.Clamp(
                distance - delta * ZoomSensitivity,
                minDistance,
                maxDistance);

            Apply();
        }

        public void End()
        {
            isActive = false;

            if (camera == null)
            {
                return;
            }

            // Return the blend source to Cinemachine, but keep the camera
            // alive until the brain has finished blending back to the console
            // or player camera. Destroying it immediately would cut straight
            // to the destination and skip the transition.
            camera.Priority = InactivePriority;

            if (brain == null || !isActiveAndEnabled)
            {
                DestroyCamera();
                return;
            }

            StartFocusFade(0.0f);
            StopEndRoutine();
            endRoutine = StartCoroutine(DestroyWhenBlendEnds());
        }

        private void OnDisable()
        {
            isActive = false;
            StopEndRoutine();
            DestroyCamera();
        }

        private IEnumerator DestroyWhenBlendEnds()
        {
            // Let the brain evaluate the priority change before testing.
            yield return null;

            float startDeadline = Time.unscaledTime + 0.5f;

            while (brain != null &&
                   !brain.IsBlending &&
                   Time.unscaledTime < startDeadline)
            {
                yield return null;
            }

            float maxWait = focusController != null
                ? focusController.MaxBlendWait
                : 3.0f;
            float deadline = Time.unscaledTime + maxWait;

            while (brain != null &&
                   brain.IsBlending &&
                   Time.unscaledTime < deadline)
            {
                yield return null;
            }

            if (focusFadeRoutine != null)
            {
                yield return focusFadeRoutine;
            }

            endRoutine = null;
            DestroyCamera();
        }

        private void StopEndRoutine()
        {
            if (endRoutine == null)
            {
                return;
            }

            StopCoroutine(endRoutine);
            endRoutine = null;
        }

        private void DestroyCamera()
        {
            DestroyFocusVolume();
            focusRadius = 0.0f;

            if (camera == null)
            {
                return;
            }

            camera.Priority = InactivePriority;
            Destroy(camera.gameObject);
            camera = null;
        }

        private void CreateCamera()
        {
            GameObject cameraObject = new GameObject("object_place_camera");
            cameraObject.transform.SetParent(transform, false);

            camera = cameraObject.AddComponent<CinemachineCamera>();
            camera.Priority = InactivePriority;
            camera.Lens.FieldOfView = FieldOfView;
        }

        private void CreateFocusVolume()
        {
            if (!EnableDepthOfField)
            {
                return;
            }

            focusVolumeObject = new GameObject("object_place_focus_volume");
            focusVolumeObject.transform.SetParent(transform, false);

            focusVolume = focusVolumeObject.AddComponent<Volume>();
            focusVolume.isGlobal = true;
            focusVolume.priority = 100.0f;
            focusVolume.weight = 0.0f;

            VolumeProfile authoredProfile = ResolveFocusProfileAsset();
            focusProfile = authoredProfile != null
                ? Instantiate(authoredProfile)
                : ScriptableObject.CreateInstance<VolumeProfile>();

            if (!focusProfile.TryGet(out depthOfField))
            {
                depthOfField = focusProfile.Add<DepthOfField>(true);
            }

            depthOfField.active = true;
            depthOfField.mode.Override(DepthOfFieldMode.Bokeh);
            depthOfField.focusDistance.Override(0.5f);
            depthOfField.aperture.Override(Mathf.Max(1.0f, MinAperture));
            depthOfField.focalLength.Override(FocalLength);
            depthOfField.bladeCount.Override(5);

            focusVolume.sharedProfile = focusProfile;
        }

        private VolumeProfile ResolveFocusProfileAsset()
        {
            if (FocusProfile != null)
            {
                return FocusProfile;
            }

            if (cachedFocusProfileAsset == null)
            {
                cachedFocusProfileAsset = Resources.Load<VolumeProfile>(
                    FocusProfileResourcePath);
            }

            return cachedFocusProfileAsset;
        }

        private void StartFocusFade(float targetWeight)
        {
            if (focusVolume == null)
            {
                return;
            }

            StopFocusFade();

            if (BlurTransitionDuration <= 0.0f)
            {
                focusVolume.weight = targetWeight;
                return;
            }

            focusFadeRoutine = StartCoroutine(
                FadeFocusVolume(targetWeight));
        }

        private IEnumerator FadeFocusVolume(float targetWeight)
        {
            float startWeight = focusVolume != null
                ? focusVolume.weight
                : 0.0f;
            float elapsed = 0.0f;
            float duration = Mathf.Max(0.0001f, BlurTransitionDuration);

            while (elapsed < duration && focusVolume != null)
            {
                elapsed += Time.unscaledDeltaTime;
                focusVolume.weight = Mathf.Lerp(
                    startWeight,
                    targetWeight,
                    Mathf.Clamp01(elapsed / duration));
                yield return null;
            }

            if (focusVolume != null)
            {
                focusVolume.weight = targetWeight;
            }

            focusFadeRoutine = null;
        }

        private void StopFocusFade()
        {
            if (focusFadeRoutine == null)
            {
                return;
            }

            StopCoroutine(focusFadeRoutine);
            focusFadeRoutine = null;
        }

        private void DestroyFocusVolume()
        {
            StopFocusFade();

            if (focusVolumeObject != null)
            {
                Destroy(focusVolumeObject);
                focusVolumeObject = null;
            }

            if (focusProfile != null)
            {
                Destroy(focusProfile);
                focusProfile = null;
            }

            focusVolume = null;
            depthOfField = null;
        }

        private static DeviceFocusController FindFocusController()
        {
            GameStateManager manager = GameStateManager.Instance;

            return manager != null && manager.DeviceController != null
                ? manager.DeviceController.FocusController
                : null;
        }

        private void Apply()
        {
            if (camera == null)
            {
                return;
            }

            float pitchRadians = pitch * Mathf.Deg2Rad;
            Vector3 horizontalDirection =
                Quaternion.AngleAxis(yaw, up) * forward;

            Vector3 position = center +
                horizontalDirection * (distance * Mathf.Cos(pitchRadians)) +
                up * (distance * Mathf.Sin(pitchRadians));

            camera.transform.SetPositionAndRotation(
                position,
                Quaternion.LookRotation(center - position, up));

            UpdateFocusRange();
        }

        private void UpdateFocusRange()
        {
            if (depthOfField == null || camera == null)
            {
                return;
            }

            float radius = Mathf.Max(
                0.0f,
                focusRadius +
                Mathf.Max(0.0f, FocusPaddingMeters));
            float nearDepth = Mathf.Max(0.05f, distance - radius);
            float farDepth = Mathf.Max(
                nearDepth + 0.01f,
                distance + radius);
            float focusDistance = Mathf.Clamp(
                distance,
                nearDepth,
                farDepth);
            float depthBalance = (farDepth - nearDepth) /
                (farDepth + nearDepth);
            float focalLength = Mathf.Clamp(FocalLength, 10.0f, 100.0f);
            float focalMeters = focalLength / 1000.0f;
            float sensorHeight = 0.024f;
            float screenHeight = Mathf.Max(1.0f, Screen.height);
            float subjectCoc = Mathf.Max(
                0.000001f,
                SubjectBlurPixels / screenHeight * sensorHeight);
            float maxCoc = depthBalance > 0.0001f
                ? subjectCoc / depthBalance
                : float.MaxValue;
            float aperture = maxCoc < float.MaxValue
                ? focalMeters * focalMeters /
                    (maxCoc * Mathf.Max(
                        0.0001f,
                        focusDistance - focalMeters))
                : MinAperture;

            depthOfField.mode.Override(DepthOfFieldMode.Bokeh);
            depthOfField.focusDistance.Override(focusDistance);
            depthOfField.aperture.Override(Mathf.Clamp(
                aperture,
                Mathf.Max(1.0f, MinAperture),
                Mathf.Max(
                    Mathf.Max(1.0f, MinAperture),
                    MaxAperture)));
            depthOfField.focalLength.Override(focalLength);
        }
    }
}
