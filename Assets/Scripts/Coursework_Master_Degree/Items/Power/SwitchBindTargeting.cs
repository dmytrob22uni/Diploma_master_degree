using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine.State;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Center-screen targeting used while the player connects or disconnects
    /// lamps on a wall switch. Hover is resolved against cubical highlight
    /// bounds, and a short line-of-sight check keeps walls and other objects
    /// from blocking the selection.
    /// </summary>
    public class SwitchBindTargeting : MonoBehaviour
    {
        [Header("Targeting")]
        public Camera PlayerCamera;

        [Tooltip("Maximum distance from the eye to a lamp")]
        [Min(0.1f)]
        public float MaxDistance = 4.0f;

        [Tooltip("Everything that can block the connection ray")]
        public LayerMask RaycastMask = ~0;

        [Header("Read only")]
        [SerializeField]
        private LightFixture hoveredLamp;

        private WallSwitch sourceSwitch;
        private SwitchConnectMode mode;
        private LightFixture[] lamps = System.Array.Empty<LightFixture>();
        private readonly RaycastHit[] occlusionHits = new RaycastHit[32];
        private bool isActive;

        public LightFixture HoveredLamp => hoveredLamp;

        public void Begin(WallSwitch wallSwitch, SwitchConnectMode connectMode)
        {
            sourceSwitch = wallSwitch;
            mode = connectMode;
            isActive = true;
            hoveredLamp = null;

            CacheLamps();
            RefreshHighlights();

            if (PlayerCamera == null)
            {
                PlayerCamera = Camera.main;
            }

            if (PlayerCamera == null)
            {
                Debug.LogError(
                    "[SwitchBindTargeting] No player camera assigned.",
                    this);
            }
        }

        public void End()
        {
            isActive = false;

            if (hoveredLamp != null)
            {
                SwitchBindHighlight highlight =
                    GetHighlight(hoveredLamp, false);

                if (highlight != null)
                {
                    highlight.SetHovered(false);
                }
            }

            hoveredLamp = null;

            for (int index = 0; index < lamps.Length; index++)
            {
                LightFixture lamp = lamps[index];

                if (lamp == null)
                {
                    continue;
                }

                SwitchBindHighlight highlight = GetHighlight(lamp, false);

                if (highlight != null)
                {
                    highlight.Hide();
                }
            }

            lamps = System.Array.Empty<LightFixture>();
            sourceSwitch = null;
        }

        private void Update()
        {
            if (!isActive || PlayerCamera == null)
            {
                return;
            }

            LightFixture target = FindLampUnderCrosshair();

            if (target == hoveredLamp)
            {
                return;
            }

            if (hoveredLamp != null)
            {
                SwitchBindHighlight previous = GetHighlight(
                    hoveredLamp,
                    false);

                if (previous != null)
                {
                    previous.SetHovered(false);
                }
            }

            hoveredLamp = target;

            if (hoveredLamp != null)
            {
                SwitchBindHighlight current = GetHighlight(
                    hoveredLamp,
                    false);

                if (current != null)
                {
                    current.SetHovered(true);
                }
            }
        }

        private LightFixture FindLampUnderCrosshair()
        {
            Ray ray = PlayerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0.0f));

            Vector3 direction = ray.direction.normalized;
            LightFixture best = null;
            float bestDistance = MaxDistance;

            for (int index = 0; index < lamps.Length; index++)
            {
                LightFixture lamp = lamps[index];

                if (lamp == null ||
                    !IsHighlighted(lamp))
                {
                    continue;
                }

                SwitchBindHighlight highlight = GetHighlight(lamp, false);

                if (highlight == null ||
                    !highlight.TryGetTargetBounds(out Bounds bounds))
                {
                    continue;
                }

                if (!bounds.IntersectRay(ray, out float entry) ||
                    entry > bestDistance)
                {
                    continue;
                }

                if (IsOccluded(ray, entry, lamp))
                {
                    continue;
                }

                best = lamp;
                bestDistance = entry;
            }

            return best;
        }

        private bool IsOccluded(Ray ray, float distance, LightFixture target)
        {
            if (distance <= 0.001f)
            {
                return false;
            }

            int hitCount = Physics.RaycastNonAlloc(
                ray,
                occlusionHits,
                distance,
                RaycastMask,
                QueryTriggerInteraction.Ignore);

            for (int index = 0; index < hitCount; index++)
            {
                Collider hitCollider = occlusionHits[index].collider;

                if (hitCollider == null ||
                    IsOwnedCollider(hitCollider, target))
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        private bool IsOwnedCollider(Collider collider, LightFixture target)
        {
            if (target != null &&
                collider.transform.IsChildOf(target.transform))
            {
                return true;
            }

            return sourceSwitch != null &&
                collider.transform.IsChildOf(sourceSwitch.transform);
        }

        private bool IsHighlighted(LightFixture lamp)
        {
            SwitchBindHighlight highlight = GetHighlight(lamp, false);

            return highlight != null &&
                highlight.State != LightFixtureBindHighlightState.Hidden;
        }

        private static SwitchBindHighlight GetHighlight(
            LightFixture lamp,
            bool create)
        {
            if (lamp == null)
            {
                return null;
            }

            if (lamp.TryGetComponent(out SwitchBindHighlight highlight))
            {
                return highlight;
            }

            return create
                ? lamp.gameObject.AddComponent<SwitchBindHighlight>()
                : null;
        }

        private void CacheLamps()
        {
            lamps = Object.FindObjectsByType<LightFixture>(
                FindObjectsInactive.Exclude);
        }

        private void RefreshHighlights()
        {
            for (int index = 0; index < lamps.Length; index++)
            {
                LightFixture lamp = lamps[index];

                if (lamp == null)
                {
                    continue;
                }

                SwitchBindHighlight highlight = GetHighlight(lamp, true);

                if (highlight == null)
                {
                    continue;
                }

                if (mode == SwitchConnectMode.Disconnect)
                {
                    if (lamp.BoundSwitch == sourceSwitch)
                    {
                        highlight.Show(
                            LightFixtureBindHighlightState.SelectedForUnbind);
                    }
                    else
                    {
                        highlight.Hide();
                    }

                    continue;
                }

                if (lamp.BoundSwitch == null)
                {
                    highlight.Show(
                        LightFixtureBindHighlightState.Bindable);
                }
                else if (lamp.BoundSwitch == sourceSwitch)
                {
                    highlight.Show(
                        LightFixtureBindHighlightState.BoundToThisSwitch);
                }
                else
                {
                    highlight.Show(
                        LightFixtureBindHighlightState.BoundToOtherSwitch);
                }
            }
        }
    }
}
