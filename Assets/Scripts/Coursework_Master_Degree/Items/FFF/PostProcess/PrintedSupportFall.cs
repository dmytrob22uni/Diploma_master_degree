using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.PostProcess
{
    /// <summary>
    /// Small self-destruct timer for a detached support column. Keeping the
    /// timer on the falling object means the effect survives even if the
    /// player leaves post-processing immediately after cutting.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PrintedSupportFall : MonoBehaviour
    {
        private float lifetime;
        private float elapsed;

        public void Initialize(float lifetimeSeconds)
        {
            lifetime = Mathf.Max(0.1f, lifetimeSeconds);
            elapsed = 0.0f;
        }

        private void Update()
        {
            elapsed += Time.deltaTime;

            if (elapsed >= lifetime)
            {
                Destroy(gameObject);
            }
        }
    }
}
