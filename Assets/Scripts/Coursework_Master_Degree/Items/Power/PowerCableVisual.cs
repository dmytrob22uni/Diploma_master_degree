using UnityEngine;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Cheap procedural cable used by free power plugs. It is intentionally
    /// not a rigidbody chain: a short world-space line with a small sag follows
    /// both endpoints every frame and stretches/shrinks automatically while
    /// the player carries the plug towards an outlet.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PowerCableVisual : MonoBehaviour
    {
        public Transform Source;
        public Transform Target;

        [Header("Shape")]
        [Min(2)]
        public int Segments = 16;

        [Tooltip("Fraction of the endpoint distance added as vertical sag")]
        [Range(0.0f, 1.0f)]
        public float SagFactor = 0.18f;

        [Min(0.0f)]
        public float MaxSag = 0.45f;

        [Min(0.0f)]
        public float Width = 0.0075f;

        public Color CableColor = new Color(0.055f, 0.055f, 0.06f, 1.0f);

        private LineRenderer line;
        private Material material;
        private bool isConfigured;

        public void Configure(Transform source, Transform target)
        {
            Source = source;
            Target = target;
            isConfigured = true;

            EnsureLine();
            UpdateCable();
        }

        private void Awake()
        {
            EnsureLine();
        }

        private void LateUpdate()
        {
            if (!isConfigured && Source == null)
            {
                return;
            }

            UpdateCable();
        }

        private void EnsureLine()
        {
            if (line != null)
            {
                return;
            }

            line = GetComponent<LineRenderer>();

            if (line == null)
            {
                line = gameObject.AddComponent<LineRenderer>();
            }

            line.useWorldSpace = true;
            line.loop = false;
            line.positionCount = Mathf.Max(2, Segments + 1);
            line.widthMultiplier = Width;
            line.numCapVertices = 3;
            line.numCornerVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.textureMode = LineTextureMode.Stretch;
            line.alignment = LineAlignment.View;

            if (material == null)
            {
                material = RuntimeTransparentMaterial.Create(
                    "power_cable_runtime",
                    CableColor);
            }

            if (material != null)
            {
                line.sharedMaterial = material;
            }
        }

        private void UpdateCable()
        {
            if (line == null)
            {
                return;
            }

            if (Source == null || Target == null)
            {
                line.enabled = false;
                return;
            }

            line.enabled = true;

            int count = Mathf.Max(2, Segments + 1);

            if (line.positionCount != count)
            {
                line.positionCount = count;
            }

            Vector3 start = Source.position;
            Vector3 end = Target.position;
            float distance = Vector3.Distance(start, end);
            float sag = Mathf.Min(MaxSag, distance * SagFactor);
            Vector3 sagDirection = Vector3.down;
            float lastT = count - 1;

            for (int index = 0; index < count; index++)
            {
                float t = index / lastT;
                Vector3 point = Vector3.Lerp(start, end, t);
                point += sagDirection * (sag * 4.0f * t * (1.0f - t));
                line.SetPosition(index, point);
            }
        }

        private void OnDestroy()
        {
            if (material != null)
            {
                Destroy(material);
                material = null;
            }
        }
    }
}
