using System.Collections.Generic;
using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.PostProcess
{
    /// <summary>
    /// Removes every attached support whose collider intersects the cutting
    /// sphere. The removed columns are detached and fall for a short time
    /// before being destroyed, which makes batch cleanup readable in-world.
    /// </summary>
    public sealed class PostProcessSupportCutter
    {
        private readonly List<PrintedSupportDataHolder> batch =
            new List<PrintedSupportDataHolder>();

        public int Cut(
            PrintedObjectDataHolder printedObject,
            Vector3 worldPoint,
            float radiusMeters,
            float fallLifetimeSeconds)
        {
            if (printedObject == null)
            {
                return 0;
            }

            printedObject.GetSupportsInRadius(
                worldPoint,
                Mathf.Max(0.0f, radiusMeters),
                batch);

            int removed = 0;

            for (int index = 0; index < batch.Count; index++)
            {
                PrintedSupportDataHolder support = batch[index];

                if (support == null ||
                    support.IsRemoved ||
                    !support.TryRemove(false))
                {
                    continue;
                }

                StartFall(
                    support,
                    Mathf.Max(0.1f, fallLifetimeSeconds));
                removed++;
            }

            batch.Clear();
            return removed;
        }

        private static void StartFall(
            PrintedSupportDataHolder support,
            float lifetimeSeconds)
        {
            GameObject supportObject = support.gameObject;
            supportObject.transform.SetParent(null, true);
            supportObject.layer = LayerMask.NameToLayer("Ignore Raycast");

            Collider collider = supportObject.GetComponent<Collider>();

            if (collider != null)
            {
                collider.enabled = false;
            }

            Rigidbody body = supportObject.GetComponent<Rigidbody>();

            if (body == null)
            {
                body = supportObject.AddComponent<Rigidbody>();
            }

            body.isKinematic = false;
            body.useGravity = true;
            body.mass = Mathf.Max(0.001f, body.mass);
            body.linearDamping = 0.05f;
            body.angularDamping = 0.2f;
            body.linearVelocity = new Vector3(
                Random.Range(-0.08f, 0.08f),
                Random.Range(0.0f, 0.04f),
                Random.Range(-0.08f, 0.08f));
            body.angularVelocity = Random.insideUnitSphere * 2.0f;

            PrintedSupportFall fall =
                supportObject.GetComponent<PrintedSupportFall>();

            if (fall == null)
            {
                fall = supportObject.AddComponent<PrintedSupportFall>();
            }

            fall.Initialize(lifetimeSeconds);
        }
    }
}
