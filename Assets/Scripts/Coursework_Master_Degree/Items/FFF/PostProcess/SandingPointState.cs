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
        public SandingPointState(Vector3 localPosition, Vector3 localNormal)
        {
            LocalPosition = localPosition;
            LocalNormal = localNormal.sqrMagnitude > 0.000001f
                ? localNormal.normalized
                : Vector3.up;
        }

        public Vector3 LocalPosition { get; }

        public Vector3 LocalNormal { get; }

        public bool IsSanded { get; private set; }

        internal void MarkSanded()
        {
            IsSanded = true;
        }
    }
}
