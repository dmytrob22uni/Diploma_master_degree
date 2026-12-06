using System.Collections.Generic;
using UnityEngine;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Center-screen targeting for connecting lamps to a wall switch. The
    /// interaction mirrors printer binding: visible spheres state whether a
    /// lamp is free, connected to this switch, or owned by another switch.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SwitchConnectTargeting : MonoBehaviour
    {
        [Header("Targeting")]
        public Camera PlayerCamera;

        [Min(0.1f)]
        public float MaxDistance = 4.0f;

        public LayerMask RaycastMask = ~0;

        private readonly List<ItemPowerDataHolder> lamps =
            new List<ItemPowerDataHolder>();
        private readonly List<PowerTargetHighlight> highlights =
            new List<PowerTargetHighlight>();
        private readonly RaycastHit[] occlusionHits = new RaycastHit[32];

        private ItemPowerDataHolder targetSwitch;
        private PowerConnectMode mode;
        private bool isActive;
        private PowerTargetHighlight hoveredHighlight;

        public ItemPowerDataHolder HoveredLamp { get; private set; }
        public string LastReason { get; private set; }

        public static SwitchConnectTargeting Ensure()
        {
            SwitchConnectTargeting targeting =
                UnityEngine.Object.FindAnyObjectByType<
                    SwitchConnectTargeting>();

            if (targeting != null)
            {
                return targeting;
            }

            GameObject host = new GameObject("switch_connect_targeting");
            PowerTargetingUtility.AttachToManager(host);

            return host.AddComponent<SwitchConnectTargeting>();
        }

        public void Begin(ItemPowerDataHolder switchItem, PowerConnectMode mode)
        {
            targetSwitch = switchItem;
            this.mode = mode;
            isActive = targetSwitch != null;

            HoveredLamp = null;
            hoveredHighlight = null;
            LastReason = null;

            if (PlayerCamera == null)
            {
                PlayerCamera = Camera.main;
            }

            CacheLamps();
            RefreshHighlights();
        }

        public void End()
        {
            isActive = false;

            if (hoveredHighlight != null)
            {
                hoveredHighlight.SetHovered(false);
                hoveredHighlight = null;
            }

            HoveredLamp = null;
            LastReason = null;

            for (int index = 0; index < highlights.Count; index++)
            {
                PowerTargetHighlight highlight = highlights[index];

                if (highlight != null)
                {
                    highlight.Hide();
                }
            }

            highlights.Clear();
            lamps.Clear();
            targetSwitch = null;
        }

        public void ShowReason(string reason)
        {
            LastReason = reason;

            if (!string.IsNullOrEmpty(reason))
            {
                Debug.LogWarning($"[Wall switch] {reason}", this);
            }
        }

        public void Refresh()
        {
            if (isActive)
            {
                RefreshHighlights();
            }
        }

        private void Update()
        {
            if (!isActive || PlayerCamera == null)
            {
                return;
            }

            ItemPowerDataHolder target = FindLampUnderCrosshair();
            PowerTargetHighlight targetHighlight = null;

            if (target != null)
            {
                targetHighlight = FindHighlight(target);
            }

            if (targetHighlight == hoveredHighlight)
            {
                return;
            }

            if (hoveredHighlight != null)
            {
                hoveredHighlight.SetHovered(false);
            }

            hoveredHighlight = targetHighlight;
            HoveredLamp = target;

            if (hoveredHighlight != null)
            {
                hoveredHighlight.SetHovered(true);
            }
        }

        private ItemPowerDataHolder FindLampUnderCrosshair()
        {
            Ray ray = PlayerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0.0f));

            Vector3 direction = ray.direction.normalized;
            ItemPowerDataHolder best = null;
            float bestDistance = MaxDistance;

            for (int index = 0; index < lamps.Count; index++)
            {
                ItemPowerDataHolder lamp = lamps[index];
                PowerTargetHighlight highlight = FindHighlight(lamp);

                if (lamp == null ||
                    highlight == null ||
                    highlight.State == PowerTargetHighlightState.Hidden)
                {
                    continue;
                }

                if (!highlight.TryGetTargetSphere(
                        out Vector3 center,
                        out float radius))
                {
                    continue;
                }

                if (!TryGetSphereEntry(
                        ray.origin,
                        direction,
                        center,
                        radius,
                        out float entry) ||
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

        private bool IsOccluded(
            Ray ray,
            float distance,
            ItemPowerDataHolder target)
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

                if (hitCollider == null)
                {
                    continue;
                }

                ItemPowerDataHolder hitHolder =
                    hitCollider.GetComponentInParent<ItemPowerDataHolder>();

                if (hitHolder == target)
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        private void CacheLamps()
        {
            lamps.Clear();
            highlights.Clear();

            if (targetSwitch == null)
            {
                return;
            }

            ItemPowerDataHolder[] found =
                UnityEngine.Object.FindObjectsByType<ItemPowerDataHolder>(
                    FindObjectsInactive.Exclude);

            for (int index = 0; index < found.Length; index++)
            {
                ItemPowerDataHolder lamp = found[index];

                if (lamp == null || !lamp.IsEmittingItem())
                {
                    continue;
                }

                PowerTargetHighlight highlight =
                    lamp.GetComponent<PowerTargetHighlight>();

                if (highlight == null)
                {
                    highlight =
                        lamp.gameObject.AddComponent<PowerTargetHighlight>();
                }

                highlight.BoundsRoot = lamp.transform;
                highlight.RadiusOverride = 0.0f;
                highlight.Hide();

                lamps.Add(lamp);
                highlights.Add(highlight);
            }
        }

        private void RefreshHighlights()
        {
            for (int index = 0; index < lamps.Count; index++)
            {
                ItemPowerDataHolder lamp = lamps[index];
                PowerTargetHighlight highlight = highlights[index];

                if (lamp == null || highlight == null)
                {
                    continue;
                }

                if (mode == PowerConnectMode.Disconnect)
                {
                    if (lamp.ControllingSwitch == targetSwitch)
                    {
                        highlight.Show(
                            PowerTargetHighlightState.SelectedForDisconnect);
                    }
                    else
                    {
                        highlight.Hide();
                    }

                    continue;
                }

                if (lamp.ControllingSwitch == null)
                {
                    highlight.Show(PowerTargetHighlightState.Connectable);
                }
                else if (lamp.ControllingSwitch == targetSwitch)
                {
                    highlight.Show(PowerTargetHighlightState.ConnectedToThis);
                }
                else
                {
                    highlight.Show(
                        PowerTargetHighlightState.ConnectedToOther);
                }
            }
        }

        private PowerTargetHighlight FindHighlight(
            ItemPowerDataHolder lamp)
        {
            if (lamp == null)
            {
                return null;
            }

            int index = lamps.IndexOf(lamp);
            return index >= 0 && index < highlights.Count
                ? highlights[index]
                : null;
        }

        private static bool TryGetSphereEntry(
            Vector3 origin,
            Vector3 direction,
            Vector3 center,
            float radius,
            out float entry)
        {
            Vector3 toCenter = center - origin;
            float projected = Vector3.Dot(toCenter, direction);
            float sqrDistance =
                toCenter.sqrMagnitude - projected * projected;
            float sqrRadius = radius * radius;

            if (sqrDistance > sqrRadius)
            {
                entry = 0.0f;
                return false;
            }

            float halfChord = Mathf.Sqrt(
                Mathf.Max(0.0f, sqrRadius - sqrDistance));

            entry = projected - halfChord;

            if (entry < 0.0f)
            {
                entry = projected + halfChord;
            }

            return entry >= 0.0f;
        }

        private void OnDestroy()
        {
            End();
        }
    }
}
