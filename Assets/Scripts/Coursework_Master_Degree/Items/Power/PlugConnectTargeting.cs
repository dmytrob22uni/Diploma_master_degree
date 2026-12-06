using System.Collections.Generic;
using UnityEngine;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Center-screen targeting for inserting a free plug into an outlet.
    /// Spheres are small and sit on the actual socket, so wall outlets and
    /// the three extension-cord outlets stay readable.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlugConnectTargeting : MonoBehaviour
    {
        [Header("Targeting")]
        public Camera PlayerCamera;

        [Min(0.1f)]
        public float MaxDistance = 3.5f;

        public LayerMask RaycastMask = ~0;

        [Min(0.01f)]
        public float SocketHighlightRadius = 0.075f;

        private readonly List<PowerSocket> targets = new List<PowerSocket>();
        private readonly List<PowerTargetHighlight> highlights =
            new List<PowerTargetHighlight>();
        private readonly RaycastHit[] occlusionHits = new RaycastHit[32];

        private PowerPlug plug;
        private PowerConnectMode mode;
        private bool isActive;
        private PowerTargetHighlight hoveredHighlight;

        public PowerSocket HoveredSocket { get; private set; }
        public string LastReason { get; private set; }

        public static PlugConnectTargeting Ensure()
        {
            PlugConnectTargeting targeting =
                UnityEngine.Object.FindAnyObjectByType<
                    PlugConnectTargeting>();

            if (targeting != null)
            {
                return targeting;
            }

            GameObject host = new GameObject("plug_connect_targeting");
            PowerTargetingUtility.AttachToManager(host);

            return host.AddComponent<PlugConnectTargeting>();
        }

        public void Begin(PowerPlug powerPlug, PowerConnectMode mode)
        {
            plug = powerPlug;
            this.mode = mode;
            isActive = plug != null;

            HoveredSocket = null;
            hoveredHighlight = null;
            LastReason = null;

            PowerSystem.EnsureSceneRuntimeComponents();
            PowerSystem.Recompute();

            if (PlayerCamera == null)
            {
                PlayerCamera = Camera.main;
            }

            CacheSockets();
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

            HoveredSocket = null;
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
            targets.Clear();
            plug = null;
        }

        public void ShowReason(string reason)
        {
            LastReason = reason;

            if (!string.IsNullOrEmpty(reason))
            {
                Debug.LogWarning($"[Power plug] {reason}", this);
            }
        }

        private void Update()
        {
            if (!isActive || PlayerCamera == null || plug == null)
            {
                return;
            }

            PowerSocket target = FindSocketUnderCrosshair();
            PowerTargetHighlight targetHighlight = target != null
                ? FindHighlight(target)
                : null;

            if (targetHighlight == hoveredHighlight)
            {
                return;
            }

            if (hoveredHighlight != null)
            {
                hoveredHighlight.SetHovered(false);
            }

            hoveredHighlight = targetHighlight;
            HoveredSocket = target;

            if (hoveredHighlight != null)
            {
                hoveredHighlight.SetHovered(true);
            }
        }

        private PowerSocket FindSocketUnderCrosshair()
        {
            Ray ray = PlayerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0.0f));

            Vector3 direction = ray.direction.normalized;
            PowerSocket best = null;
            float bestDistance = MaxDistance;

            for (int index = 0; index < targets.Count; index++)
            {
                PowerSocket socket = targets[index];
                PowerTargetHighlight highlight = FindHighlight(socket);

                if (socket == null ||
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

                if (IsOccluded(ray, entry, socket))
                {
                    continue;
                }

                best = socket;
                bestDistance = entry;
            }

            return best;
        }

        private bool IsOccluded(Ray ray, float distance, PowerSocket target)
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

            ItemPowerDataHolder targetOwner = target != null
                ? target.ResolveOwner()
                : null;

            for (int index = 0; index < hitCount; index++)
            {
                Collider hitCollider = occlusionHits[index].collider;

                if (hitCollider == null)
                {
                    continue;
                }

                if (hitCollider.GetComponentInParent<PowerSocket>() == target)
                {
                    continue;
                }

                if (targetOwner != null &&
                    hitCollider.GetComponentInParent<ItemPowerDataHolder>() ==
                        targetOwner)
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        private void CacheSockets()
        {
            targets.Clear();
            highlights.Clear();

            if (plug == null)
            {
                return;
            }

            PowerSocket[] found =
                UnityEngine.Object.FindObjectsByType<PowerSocket>(
                    FindObjectsInactive.Exclude);

            for (int index = 0; index < found.Length; index++)
            {
                PowerSocket socket = found[index];

                if (socket == null || !socket.IsAvailable)
                {
                    continue;
                }

                PowerTargetHighlight highlight =
                    socket.GetComponent<PowerTargetHighlight>();

                if (highlight == null)
                {
                    highlight =
                        socket.gameObject.AddComponent<PowerTargetHighlight>();
                }

                highlight.BoundsRoot = socket.Anchor != null
                    ? socket.Anchor
                    : socket.transform;
                highlight.RadiusOverride = SocketHighlightRadius;
                highlight.Hide();

                targets.Add(socket);
                highlights.Add(highlight);
            }
        }

        private void RefreshHighlights()
        {
            for (int index = 0; index < targets.Count; index++)
            {
                PowerSocket socket = targets[index];
                PowerTargetHighlight highlight = highlights[index];

                if (socket == null || highlight == null)
                {
                    continue;
                }

                if (mode == PowerConnectMode.Disconnect)
                {
                    if (socket.ConnectedPlug == plug)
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

                bool isCompatible = plug.Kind == PowerPlugKind.BatteryPlug
                    ? socket.Kind == PowerSocketKind.BatteryAdapter
                    : socket.Kind == PowerSocketKind.Outlet;

                if (!isCompatible)
                {
                    highlight.Hide();
                    continue;
                }

                if (socket.ConnectedPlug == plug)
                {
                    highlight.Show(PowerTargetHighlightState.ConnectedToThis);
                }
                else if (socket.ConnectedPlug != null)
                {
                    highlight.Show(PowerTargetHighlightState.Occupied);
                }
                else if (socket.CanAccept(plug, out _) == null)
                {
                    highlight.Show(PowerTargetHighlightState.Connectable);
                }
                else
                {
                    highlight.Show(PowerTargetHighlightState.Incompatible);
                }
            }
        }

        private PowerTargetHighlight FindHighlight(PowerSocket socket)
        {
            if (socket == null)
            {
                return null;
            }

            int index = targets.IndexOf(socket);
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
