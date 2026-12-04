using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.PostProcess
{
    /// <summary>
    /// One persistent sanding sample on a printed object. Positions and
    /// normals are stored in the object's local space so the samples follow
    /// the print while it is rotated or moved between states.
    /// </summary>
    public sealed class SandingPointState
    {
        public SandingPointState(
            Vector3 localPosition,
            Vector3 localNormal,
            Color markerColor)
        {
            LocalPosition = localPosition;
            LocalNormal = localNormal.sqrMagnitude > 0.000001f
                ? localNormal.normalized
                : Vector3.up;
            MarkerColor = markerColor;
        }

        public Vector3 LocalPosition { get; }

        public Vector3 LocalNormal { get; }

        /// <summary>
        /// Contrasting colour used for this point's temporary scene marker.
        /// </summary>
        public Color MarkerColor { get; }

        public bool IsSanded { get; private set; }

        internal void MarkSanded()
        {
            IsSanded = true;
        }
    }
}
