using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.PostProcess
{
    /// <summary>
    /// Shared world-bounds calculation for printed objects. Several
    /// post-process helpers need the same renderer union, so keep the fallback
    /// behaviour in one place.
    /// </summary>
    internal static class PostProcessBoundsUtility
    {
        public static Bounds CalculateWorldBounds(
            GameObject root,
            float fallbackSizeMeters)
        {
            if (root == null)
            {
                return new Bounds(Vector3.zero, Vector3.zero);
            }

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds bounds = default;

            for (int index = 0; index < renderers.Length; index++)
            {
                Renderer renderer = renderers[index];

                if (renderer == null ||
                    renderer.bounds.size.sqrMagnitude <= 0.0000001f)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            if (!hasBounds)
            {
                bounds = new Bounds(
                    root.transform.position,
                    Vector3.one * Mathf.Max(0.001f, fallbackSizeMeters));
            }

            return bounds;
        }
    }
}
