using System.Collections;
using UnityEngine;
using Unity.Cinemachine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Game.Controller
{
    /// <summary>
    /// Dedicated orbit camera for post-processing. The object is temporarily
    /// staged in front of the player camera, then framed and inspected without
    /// moving the player. Camera controls mirror bed placement (RMB orbit,
    /// wheel zoom).
    /// </summary>
    public sealed class PostProcessCameraController : MonoBehaviour
    {
        private const int ActivePriority = 210;
        private const int InactivePriority = -1;
        private const string FocusProfileResourcePath =
            "PostProcessing/PostProcessFocusProfile";

        private static VolumeProfile cachedFocusProfileAsset;

        [Header("Framing")]
        [Range(20.0f, 80.0f)]
        public float FieldOfView = 45.0f;

        [Range(0.5f, 2.0f)]
        public float FitPadding = 1.25f;

        [Header("Orbit")]
        public float OrbitSensitivity = 0.3f;

        [Range(-80.0f, 45.0f)]
        public float MinPitch = -65.0f;

        [Range(45.0f, 89.0f)]
        public float MaxPitch = 80.0f;

        [Range(5.0f, 60.0f)]
        public float InitialPitch = 20.0f;

        [Header("Zoom")]
        public float ZoomSensitivity = 0.0004f;

        [Min(0.0f)]
        public float MinZoomDistanceFactor = 0.35f;

        [Min(0.0f)]
        public float MaxZoomDistanceFactor = 4.0f;

        [Header("Focus")]
        public bool EnableDepthOfField = true;

        [Tooltip(
            "Optional authored depth-of-field profile. The Resources fallback " +
            "is what keeps the post-process shader variants in player builds.")]
        public VolumeProfile FocusProfile;

        [Range(0.1f, 16.0f)]
        [Tooltip("Lower values blur the background more strongly.")]
        public float Aperture = 1.4f;

        [Range(10.0f, 100.0f)]
        public float FocalLength = 50.0f;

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
        private Vector3 forward;
        private float yaw;
        private float pitch;
        private float distance;
        private float minDistance;
        private float maxDistance;
        private bool isActive;

        public Camera EventCamera =>
            brain != null ? brain.OutputCamera : null;

        public Vector3 OrbitCenter => center;

        public void Begin(
            Transform target,
            Bounds worldBounds,
            Vector3 initialViewPosition)
        {
            StopEndRoutine();
            DestroyCamera();

            if (target == null)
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

            center = worldBounds.size.sqrMagnitude > 0.0000001f
                ? worldBounds.center
                : target.position;

            Vector3 toView = initialViewPosition - center;
            forward = Vector3.ProjectOnPlane(toView, Vector3.up);

            if (forward.sqrMagnitude <= 0.0001f)
            {
                forward = Vector3.ProjectOnPlane(
                    target.forward,
                    Vector3.up);
            }

            forward = forward.sqrMagnitude > 0.0001f
                ? forward.normalized
                : Vector3.forward;

            float radius = worldBounds.extents.magnitude;

            if (radius <= 0.0001f)
            {
                radius = 0.05f;
            }

            float tanHalfFov = Mathf.Tan(
                FieldOfView * 0.5f * Mathf.Deg2Rad);
            float fitDistance = radius /
                Mathf.Max(0.1f, tanHalfFov) * FitPadding;

            minDistance = Mathf.Max(0.03f, radius * MinZoomDistanceFactor);
            maxDistance = Mathf.Max(
                minDistance + 0.01f,
                radius * Mathf.Max(
                    MinZoomDistanceFactor + 0.01f,
                    MaxZoomDistanceFactor));

            float viewDistance = toView.magnitude;
            distance = Mathf.Clamp(
                fitDistance,
                minDistance,
                maxDistance);

            float vertical = toView.y;
            float viewPitch = Mathf.Asin(Mathf.Clamp(
                vertical / Mathf.Max(0.0001f, viewDistance),
                -1.0f,
                1.0f)) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(
                Mathf.Max(viewPitch, InitialPitch),
                MinPitch,
                MaxPitch);

            yaw = 0.0f;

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
            StopFocusFade();
            DestroyCamera();
        }

        private IEnumerator DestroyWhenBlendEnds()
        {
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
            GameObject cameraObject = new GameObject("post_process_camera");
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

            focusVolumeObject = new GameObject("post_process_focus_volume");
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
            depthOfField.aperture.Override(Aperture);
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
                Quaternion.AngleAxis(yaw, Vector3.up) * forward;

            Vector3 position = center +
                horizontalDirection * (distance * Mathf.Cos(pitchRadians)) +
                Vector3.up * (distance * Mathf.Sin(pitchRadians));

            camera.transform.SetPositionAndRotation(
                position,
                Quaternion.LookRotation(center - position, Vector3.up));

            if (depthOfField != null)
            {
                depthOfField.focusDistance.Override(
                    Mathf.Max(0.1f, Vector3.Distance(position, center)));
            }
        }
    }
}
