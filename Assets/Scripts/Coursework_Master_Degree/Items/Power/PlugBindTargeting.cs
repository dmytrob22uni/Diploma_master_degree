using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items.Binding;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Center-screen targeting for inserting a carried power plug into an
    /// outlet. Outlet colliders are cached when the state begins, so hovering
    /// does not resolve components or transforms every frame.
    /// </summary>
    public class PlugBindTargeting : MonoBehaviour
    {
        [Header("Targeting")]
        public Camera PlayerCamera;

        [Min(0.1f)]
        public float MaxDistance = 4.0f;

        [Tooltip("Everything that can block the connection ray")]
        public LayerMask RaycastMask = ~0;

        [Header("Read only")]
        [SerializeField]
        private PowerSocket hoveredSocket;

        private readonly Dictionary<Collider, PowerSocket> colliderToSocket =
            new Dictionary<Collider, PowerSocket>();
        private readonly RaycastHit[] cachedHits = new RaycastHit[64];

        private PowerPlug plug;
        private PlugConnectMode mode;
        private bool isActive;

        public PowerSocket HoveredSocket => hoveredSocket;

        public void Begin(PowerPlug powerPlug, PlugConnectMode connectMode)
        {
            plug = powerPlug;
            mode = connectMode;
            isActive = plug != null;
            hoveredSocket = null;

            CacheSockets();

            if (PlayerCamera == null)
            {
                PlayerCamera = Camera.main;
            }

            if (PlayerCamera == null)
            {
                Debug.LogError(
                    "[PlugBindTargeting] No player camera assigned.",
                    this);
            }
        }

        public void End()
        {
            isActive = false;
            hoveredSocket = null;
            plug = null;
            colliderToSocket.Clear();
        }

        private void Update()
        {
            if (!isActive || PlayerCamera == null || plug == null)
            {
                return;
            }

            hoveredSocket = FindSocketUnderCrosshair();
        }

        private PowerSocket FindSocketUnderCrosshair()
        {
            Ray ray = BindTargetingUtility.GetCenterScreenRay(PlayerCamera);

            int hitCount = Physics.RaycastNonAlloc(
                ray,
                cachedHits,
                MaxDistance,
                RaycastMask,
                QueryTriggerInteraction.Ignore);

            if (hitCount <= 0)
            {
                return null;
            }

            System.Array.Sort(
                cachedHits,
                0,
                hitCount,
                RaycastHitDistanceComparer.Instance);

            for (int index = 0; index < hitCount; index++)
            {
                Collider collider = cachedHits[index].collider;

                if (collider == null)
                {
                    continue;
                }

                if (plug != null &&
                    collider.transform.IsChildOf(plug.transform))
                {
                    continue;
                }

                if (colliderToSocket.TryGetValue(
                        collider,
                        out PowerSocket socket))
                {
                    return socket;
                }

                // A connected plug in front of an outlet blocks the ray just
                // like any other physical object.
                if (collider.GetComponentInParent<PowerPlug>() != null)
                {
                    return null;
                }

                ItemPowerDataHolder owner =
                    collider.GetComponentInParent<ItemPowerDataHolder>();

                // Let the ray pass through the outlet body itself so the
                // authored plug-location collider can be reached.
                if (owner != null && owner.IsPowerDeliveringItem())
                {
                    continue;
                }

                return null;
            }

            return null;
        }

        private void CacheSockets()
        {
            colliderToSocket.Clear();

            PowerSocket[] found = Object.FindObjectsByType<PowerSocket>(
                FindObjectsInactive.Exclude);

            for (int index = 0; index < found.Length; index++)
            {
                PowerSocket socket = found[index];

                if (socket == null || !socket.IsAvailable)
                {
                    continue;
                }

                Collider[] colliders =
                    socket.GetComponentsInChildren<Collider>(true);

                for (int colliderIndex = 0;
                    colliderIndex < colliders.Length;
                    colliderIndex++)
                {
                    Collider collider = colliders[colliderIndex];

                    if (collider == null)
                    {
                        continue;
                    }

                    bool belongsToPlug =
                        collider.GetComponentInParent<PowerPlug>() != null;

                    if (belongsToPlug &&
                        (mode != PlugConnectMode.Disconnect ||
                         socket.ConnectedPlug == null))
                    {
                        continue;
                    }

                    colliderToSocket[collider] = socket;
                }
            }
        }

        private void OnDestroy()
        {
            End();
        }

        private class RaycastHitDistanceComparer : IComparer<RaycastHit>
        {
            public static readonly RaycastHitDistanceComparer Instance =
                new RaycastHitDistanceComparer();

            public int Compare(RaycastHit x, RaycastHit y)
            {
                return x.distance.CompareTo(y.distance);
            }
        }
    }
}
