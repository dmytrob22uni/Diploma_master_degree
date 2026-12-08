using UnityEngine;
using Coursework_Master_Degree.Items.Surface;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Surface rules for mounted power items. Wall switches and wall sockets
    /// only mount to vertical wall-like surfaces; lamps may hang from ceilings
    /// and columns; extension cords follow any surface normal.
    /// </summary>
    public enum LightingMountMode
    {
        None,
        WallSwitch,
        Lamp,
        WallSocket,
        ExtensionCord
    }

    public static class LightingPlacementUtility
    {
        private const float WallNormalLimit = 0.5f;
        private const float FloorNormalLimit = 0.5f;

        public static LightingMountMode GetMountMode(ItemDataHolder item)
        {
            if (item == null ||
                !item.TryGetComponent(out ItemPowerDataHolder power))
            {
                return LightingMountMode.None;
            }

            if (power.IsPowerControllingItem())
            {
                return LightingMountMode.WallSwitch;
            }

            if (power.IsEmittingItem())
            {
                return LightingMountMode.Lamp;
            }

            if (power.ItemType == ItemType.WallSocket)
            {
                return LightingMountMode.WallSocket;
            }

            if (power.ItemType == ItemType.ExtensionCord)
            {
                return LightingMountMode.ExtensionCord;
            }

            return LightingMountMode.None;
        }

        public static bool IsNormalAllowed(
            LightingMountMode mode,
            Collider surfaceCollider,
            Vector3 surfaceNormal)
        {
            if (mode == LightingMountMode.None)
            {
                return true;
            }

            if (surfaceCollider == null ||
                surfaceNormal.sqrMagnitude < 0.0001f)
            {
                return false;
            }

            Vector3 normal = surfaceNormal.normalized;
            float upward = Vector3.Dot(normal, Vector3.up);

            // Extension cords may lie on shelves/tables as well as be
            // attached to walls, so furniture surfaces remain valid.
            if (mode == LightingMountMode.ExtensionCord)
            {
                return true;
            }

            if (IsFurnitureSurface(surfaceCollider))
            {
                return false;
            }

            if (mode == LightingMountMode.WallSwitch ||
                mode == LightingMountMode.WallSocket)
            {
                // A switch or wall outlet belongs to a vertical wall, not to
                // a ceiling or floor. Columns are reserved for lamps.
                return Mathf.Abs(upward) <= WallNormalLimit &&
                    !IsColumnSurface(surfaceCollider);
            }

            // Lamps may be mounted on walls, columns and downward-facing
            // ceilings. Upward-facing floors, tables and shelves are rejected.
            return upward <= FloorNormalLimit;
        }

        public static Quaternion BuildSurfaceRotation(
            Vector3 surfaceNormal,
            float yawDegrees)
        {
            Vector3 normal = surfaceNormal.sqrMagnitude > 0.0001f
                ? surfaceNormal.normalized
                : Vector3.up;

            Vector3 tangent = Vector3.ProjectOnPlane(Vector3.up, normal);

            if (tangent.sqrMagnitude < 0.0001f)
            {
                tangent = Vector3.ProjectOnPlane(Vector3.forward, normal);
            }

            if (tangent.sqrMagnitude < 0.0001f)
            {
                tangent = Vector3.ProjectOnPlane(Vector3.right, normal);
            }

            tangent.Normalize();

            Quaternion alignment = Quaternion.LookRotation(tangent, normal);

            return alignment * Quaternion.Euler(0.0f, yawDegrees, 0.0f);
        }

        private static bool IsFurnitureSurface(Collider collider)
        {
            ItemSurfaceDataHolder surface =
                collider.GetComponentInParent<ItemSurfaceDataHolder>();

            return surface != null && surface.itemType != ItemType.Surface;
        }

        private static bool IsColumnSurface(Collider collider)
        {
            Transform current = collider.transform;

            for (int depth = 0; depth < 4 && current != null; depth++)
            {
                if (current.name.IndexOf(
                        "column",
                        System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                current = current.parent;
            }

            return false;
        }
    }
}
