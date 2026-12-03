using UnityEngine;
using Unity.Cinemachine;
using NaughtyAttributes;
using Coursework_Master_Degree.Game.StateMachine.State.ItemPlace;

namespace Coursework_Master_Degree.Game.Logic
{
    public class Look : MonoBehaviour
    {
        private bool NotEnabled => false;
        private bool Enabled => true;

        [Header("Components")]
        [Required] public Transform Eyes;
        [Required] public CinemachineCamera PlayerCamera;
        [Required] public Movement Movement;

        [Header("Look")]
        [Min(0.01f)] public float LookSpeed;
        [Range(0.01f, 90.0f)] public float UpLimitLookAngle;
        [Range(0.01f, 90.0f)] public float DownLimitLookAngle;

        [Header("Standalone build sensitivity")]
        [Tooltip(
            "Measured ratio between the editor and a standalone build. " +
            "The built player was observed responding at roughly twice the " +
            "editor rate, so 0.5 keeps the same physical mouse feel.")]
        [Range(0.1f, 1.0f)]
        [SerializeField] private float buildSensitivityScale = 0.5f;

        [Tooltip(
            "Read-only LookSpeed used by standalone builds. It is derived " +
            "from LookSpeed and the measured build scale above.")]
        [SerializeField, ReadOnly] private float buildLookSpeed;

        [EnableIf("NotEnabled")]
        public float Yaw;
        [EnableIf("NotEnabled")]
        public float Pitch;

        [Header("Zoom")]
        [Min(0.01f)] public float ZoomLookFOV;
        [EnableIf("NotEnabled")]
        [Min(0.01f)] public float ZoomLookSpeed;
        [Min(0.01f)] public float ZoomLookTransitionDuration;

        // TODO: ...
        public Influence Influence { get; set; }

        private float _currentLookSpeed;
        public float CurrentLookSpeed => _currentLookSpeed;

        private bool _isZooming;
        private bool _isZoomLookTransition;
        private float _zoomLookTimePassed;

        private float _regularLookFOV;
        private float _zoomLookFOVFrom;
        private float _zoomLookFOVTo;
        private float _zoomLookSpeedFrom;
        private float _zoomLookSpeedTo;

        private float EffectiveLookSpeed => Application.isEditor
            ? LookSpeed
            : buildLookSpeed;

        private void OnValidate()
        {
            RefreshBuildLookSpeed();

            if (PlayerCamera == null)
            {
                return;
            }

            ZoomLookSpeed = CalculateZoomLookSpeed();
        }

        private void RefreshBuildLookSpeed()
        {
            buildLookSpeed = Mathf.Max(0.01f, LookSpeed) *
                Mathf.Clamp(buildSensitivityScale, 0.1f, 1.0f);
        }

        private float CalculateZoomLookSpeed()
        {
            return EffectiveLookSpeed * ZoomLookFOV /
                PlayerCamera.Lens.FieldOfView;
        }

        private void Awake()
        {
            RefreshBuildLookSpeed();
            ZoomLookSpeed = CalculateZoomLookSpeed();

            _currentLookSpeed = EffectiveLookSpeed;
            _regularLookFOV = PlayerCamera.Lens.FieldOfView;
        }

        private void Update()
        {
            Yaw = Movement.Yaw;
            CalculateZoomLookState();
        }

        // TODO: extract zoom look calculation in separate script
        // if new changed state does not allow zooming
        // zoom out to default FOV and disable itself
        // otherwise keep enabled and do not touch zoom FOV
        private void CalculateZoomLookState()
        {
            if (_isZoomLookTransition)
            {
                _zoomLookTimePassed += Time.deltaTime / ZoomLookTransitionDuration;
                _zoomLookTimePassed = Mathf.Clamp01(_zoomLookTimePassed);

                PlayerCamera.Lens.FieldOfView = Mathf.Lerp(
                    _zoomLookFOVFrom,
                    _zoomLookFOVTo,
                    _zoomLookTimePassed);

                _currentLookSpeed = Mathf.Lerp(
                    _zoomLookSpeedFrom,
                    _zoomLookSpeedTo,
                    _zoomLookTimePassed);

                if (Mathf.Approximately(
                    PlayerCamera.Lens.FieldOfView,
                    _zoomLookFOVTo))
                {
                    PlayerCamera.Lens.FieldOfView = _zoomLookFOVTo;
                    _currentLookSpeed = _zoomLookSpeedTo;

                    _isZoomLookTransition = default;
                    _zoomLookTimePassed = default;
                }
            }
        }

        private void ClearState()
        {
            //
        }

        private void OnDisable()
        {
            ClearState();
        }

        // === Player Controller invoked ===

        public void ApplyLookPitch(Vector2 lookValue)
        {
            Pitch -= lookValue.y * _currentLookSpeed * Time.deltaTime;
            Pitch = Mathf.Clamp(Pitch, -UpLimitLookAngle, DownLimitLookAngle);

            Eyes.localRotation = Quaternion.Euler(Pitch, 0f, 0f);
        }

        public void ApplyToggleZoom()
        {
            if (!_isZoomLookTransition)
            {
                _isZooming = !_isZooming;
                _isZoomLookTransition = true;

                if (_isZooming)
                {
                    _zoomLookSpeedFrom = EffectiveLookSpeed;
                    _zoomLookSpeedTo = ZoomLookSpeed;

                    _zoomLookFOVFrom = _regularLookFOV;
                    _zoomLookFOVTo = ZoomLookFOV;
                }
                else
                {
                    _zoomLookSpeedFrom = ZoomLookSpeed;
                    _zoomLookSpeedTo = EffectiveLookSpeed;

                    _zoomLookFOVFrom = ZoomLookFOV;
                    _zoomLookFOVTo = _regularLookFOV;
                }
            }
        }
    }
}
