using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Items.FFF.Apply;
using Coursework_Master_Degree.Items.FFF.Jobs;
using Coursework_Master_Degree.Items.FFF.PostProcess;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Runtime metadata attached to a printed object instance. It survives
    /// removal from the printer bed so quality and partial state remain
    /// available when the object is placed or sold like a normal item.
    ///
    /// Raw quality is frozen when the print settles. Post-processing progress
    /// (support cutting and sanding) is stored here as well, so leaving the
    /// post-process state does not reset a half-finished cleanup.
    /// </summary>
    public sealed class PrintedObjectDataHolder : MonoBehaviour
    {
        private readonly List<PrintedSupportDataHolder> attachedSupports =
            new List<PrintedSupportDataHolder>();
        private readonly List<SandingPointState> sandingPoints =
            new List<SandingPointState>();
        private readonly List<PrintUnstickPointState> unstickPoints =
            new List<PrintUnstickPointState>();

        public Printer Printer { get; private set; }

        public PrinterJob Job { get; private set; }

        /// <summary>
        /// Hardness of the filament captured when the print started. Used by
        /// post-process tool wear after the object leaves the printer.
        /// </summary>
        public float MaterialHardness { get; private set; } = 0.75f;

        public float MaterialAbrasiveness { get; private set; } = 0.15f;

        internal void SetMaterialProperties(
            float hardness,
            float abrasiveness)
        {
            MaterialHardness = Mathf.Clamp01(hardness);
            MaterialAbrasiveness = Mathf.Clamp01(abrasiveness);
        }

        /// <summary>Final raw quality in 0..75, or -1 for a partial print.</summary>
        public float RawQuality { get; private set; } = -1.0f;

        /// <summary>
        /// Whether the plate had a completed adhesive coat when this job
        /// started. It both grants the adhesive quality contribution and makes
        /// the print require the separator blade before it can be taken.
        /// </summary>
        public bool UsedAdhesive { get; private set; }

        public bool RequiresSeparator => UsedAdhesive;

        public bool IsUnstuck { get; private set; } = true;

        public bool IsStuck => RequiresSeparator && !IsUnstuck;

        /// <summary>
        /// Quality after the adhesive, support-cutting and sanding gains. This
        /// is the value shown to the player and used by selling/quality
        /// systems.
        /// </summary>
        public float Quality => CalculateQuality();

        public bool IsPartial { get; private set; }

        public bool IsCompleted { get; private set; }

        /// <summary>True once cooling and parking are complete.</summary>
        public bool IsFinalized { get; private set; }

        public bool IsReleased { get; private set; }

        /// <summary>Support columns that are still attached to this print.</summary>
        public int RemainingSupportCount { get; private set; }

        /// <summary>
        /// Number of supports present when the print settled. Removed supports
        /// are compared against this total to derive the quality gain.
        /// </summary>
        public int InitialSupportCount { get; private set; }

        public IReadOnlyList<SandingPointState> SandingPoints => sandingPoints;

        /// <summary>
        /// Combined raw mesh captured for the print. Post-processing uses it
        /// instead of the convex physics collider so the tool lands on the
        /// authored surface and supports under overhangs stay reachable.
        /// </summary>
        internal PrintedMeshData MeshData { get; private set; }

        internal void SetMeshData(PrintedMeshData meshData)
        {
            MeshData = meshData;
        }

        public int SandedPointCount
        {
            get
            {
                int count = 0;

                for (int index = 0; index < sandingPoints.Count; index++)
                {
                    if (sandingPoints[index].IsSanded)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>
        /// 0..1 support cleanup progress. A print that never needed supports
        /// counts as already cleaned so its full post-process headroom remains
        /// available.
        /// </summary>
        public float SupportRemovalProgress01
        {
            get
            {
                if (InitialSupportCount <= 0)
                {
                    return 1.0f;
                }

                int removed = InitialSupportCount - RemainingSupportCount;
                return Mathf.Clamp01((float)removed / InitialSupportCount);
            }
        }

        public float SandingProgress01
        {
            get
            {
                if (sandingPoints.Count <= 0)
                {
                    return 0.0f;
                }

                return Mathf.Clamp01(
                    (float)SandedPointCount / sandingPoints.Count);
            }
        }

        public IReadOnlyList<PrintUnstickPointState> UnstickPoints =>
            unstickPoints;

        public bool HasUnstickPoints => unstickPoints.Count > 0;

        public int UnstickPointCount => unstickPoints.Count;

        public int UnstuckPointCount
        {
            get
            {
                int count = 0;

                for (int index = 0; index < unstickPoints.Count; index++)
                {
                    if (unstickPoints[index].IsUnstuck)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public float UnstickProgress01
        {
            get
            {
                if (unstickPoints.Count <= 0)
                {
                    return IsUnstuck ? 1.0f : 0.0f;
                }

                return Mathf.Clamp01(
                    (float)UnstuckPointCount / unstickPoints.Count);
            }
        }

        public bool IsOnPrintBed => Printer != null && !IsReleased;

        /// <summary>
        /// A finished or hard-stopped print that is ready to be removed from
        /// the bed. The object owns removal, not the busy printer status.
        /// </summary>
        public bool IsFinalizedOnPrintBed => IsOnPrintBed && IsFinalized;

        public void Bind(Printer printer, PrinterJob job)
        {
            Printer = printer;
            Job = job;
        }

        public void MarkFinalized(
            PrinterJob job,
            bool isPartial,
            float quality)
        {
            Job = job;
            IsPartial = isPartial;
            IsCompleted = !isPartial;
            RawQuality = isPartial
                ? -1.0f
                : Mathf.Clamp(
                    quality,
                    0.0f,
                    PrintQualityEstimator.MaximumRawQuality);
            UsedAdhesive = job != null && job.AdhesiveApplied;
            IsUnstuck = !UsedAdhesive;
            InitialSupportCount = RemainingSupportCount;
            IsFinalized = true;
        }

        public void Release()
        {
            Printer = null;
            IsReleased = true;
        }

        public void RegisterSupport(PrintedSupportDataHolder support)
        {
            if (support == null || support.IsRemoved)
            {
                return;
            }

            if (attachedSupports.Contains(support))
            {
                return;
            }

            attachedSupports.Add(support);
            RemainingSupportCount++;
        }

        public bool RemoveSupport(
            PrintedSupportDataHolder support,
            bool destroyImmediately = true)
        {
            if (support == null || support.IsRemoved)
            {
                return false;
            }

            support.MarkRemoved();
            attachedSupports.Remove(support);
            RemainingSupportCount = Mathf.Max(
                0,
                RemainingSupportCount - 1);

            if (destroyImmediately)
            {
                Destroy(support.gameObject);
            }

            return true;
        }

        /// <summary>
        /// Collects attached supports whose collider intersects the supplied
        /// world-space sphere. Used by the cutting tool to remove a batch.
        /// </summary>
        public void GetSupportsInRadius(
            Vector3 worldPoint,
            float radius,
            List<PrintedSupportDataHolder> results)
        {
            if (results == null)
            {
                return;
            }

            results.Clear();

            if (radius <= 0.0f)
            {
                return;
            }

            float sqrRadius = radius * radius;

            for (int index = attachedSupports.Count - 1; index >= 0; index--)
            {
                PrintedSupportDataHolder support = attachedSupports[index];

                if (support == null || support.IsRemoved)
                {
                    attachedSupports.RemoveAt(index);
                    continue;
                }

                Collider supportCollider = support.GetComponent<Collider>();
                Vector3 closest = supportCollider != null
                    ? supportCollider.ClosestPoint(worldPoint)
                    : support.transform.position;

                if ((closest - worldPoint).sqrMagnitude <= sqrRadius)
                {
                    results.Add(support);
                }
            }
        }

        public bool HasSandingPoints => sandingPoints.Count > 0;

        public void SetSandingPoints(IReadOnlyList<SandingPointState> points)
        {
            sandingPoints.Clear();

            if (points == null)
            {
                return;
            }

            for (int index = 0; index < points.Count; index++)
            {
                if (points[index] != null)
                {
                    sandingPoints.Add(points[index]);
                }
            }
        }

        public bool MarkSandingPointSanded(int index)
        {
            if (index < 0 ||
                index >= sandingPoints.Count ||
                sandingPoints[index].IsSanded)
            {
                return false;
            }

            sandingPoints[index].MarkSanded();
            return true;
        }

        /// <summary>
        /// Marks every unsanded point inside the world-space brush sphere.
        /// Returns the number of points that changed this call.
        /// </summary>
        public int SandAt(Vector3 worldPoint, float radius)
        {
            if (radius <= 0.0f || sandingPoints.Count <= 0)
            {
                return 0;
            }

            float sqrRadius = radius * radius;
            int sanded = 0;
            Transform targetTransform = transform;

            for (int index = 0; index < sandingPoints.Count; index++)
            {
                SandingPointState point = sandingPoints[index];

                if (point.IsSanded)
                {
                    continue;
                }

                Vector3 pointWorld = targetTransform.TransformPoint(
                    point.LocalPosition);

                if ((pointWorld - worldPoint).sqrMagnitude > sqrRadius)
                {
                    continue;
                }

                if (MarkSandingPointSanded(index))
                {
                    sanded++;
                }
            }

            return sanded;
        }

        public void SetUnstickPoints(
            IReadOnlyList<PrintUnstickPointState> points)
        {
            unstickPoints.Clear();

            if (points == null)
            {
                return;
            }

            for (int index = 0; index < points.Count; index++)
            {
                if (points[index] != null)
                {
                    unstickPoints.Add(points[index]);
                }
            }

            IsUnstuck = unstickPoints.Count <= 0;
        }

        /// <summary>
        /// Marks every separator point inside the world-space blade sphere.
        /// Returns the number of points that changed this call.
        /// </summary>
        public int UnstickAt(Vector3 worldPoint, float radius)
        {
            if (radius <= 0.0f ||
                unstickPoints.Count <= 0 ||
                IsUnstuck)
            {
                return 0;
            }

            float sqrRadius = radius * radius;
            int changed = 0;
            Transform targetTransform = transform;

            for (int index = 0; index < unstickPoints.Count; index++)
            {
                PrintUnstickPointState point = unstickPoints[index];

                if (point.IsUnstuck)
                {
                    continue;
                }

                Vector3 pointWorld = targetTransform.TransformPoint(
                    point.LocalPosition);

                if ((pointWorld - worldPoint).sqrMagnitude > sqrRadius)
                {
                    continue;
                }

                point.MarkUnstuck();
                changed++;
            }

            if (changed > 0 && UnstuckPointCount >= unstickPoints.Count)
            {
                IsUnstuck = true;
            }

            return changed;
        }

        /// <summary>
        /// Support-cutting gain represents cleaning supports that were
        /// actually printed. A job that required supports but skipped them has
        /// nothing to cut, so it must not receive free quality for it.
        /// </summary>
        private bool CanRecoverSupportCuttingQuality
        {
            get
            {
                if (Job == null || Job.Request == null)
                {
                    return true;
                }

                if (!Job.Request.SupportsRequired)
                {
                    return true;
                }

                if (Job.Request.Supports == SupportsMode.None)
                {
                    return false;
                }

                // Required supports were selected, but the print settled
                // without any support columns. There is nothing to recover.
                return InitialSupportCount > 0;
            }
        }

        private float CalculateQuality()
        {
            if (!IsFinalized || IsPartial || RawQuality < 0.0f)
            {
                return -1.0f;
            }

            float adhesiveGain = UsedAdhesive
                ? PrintQualityEstimator.MaximumAdhesiveQualityGain
                : 0.0f;
            float supportGain = CanRecoverSupportCuttingQuality
                ? PrintQualityEstimator.MaximumSupportCuttingQualityGain *
                    SupportRemovalProgress01
                : 0.0f;
            float sandingGain =
                PrintQualityEstimator.MaximumSandingQualityGain *
                SandingProgress01;

            return Mathf.Clamp(
                RawQuality + adhesiveGain + supportGain + sandingGain,
                0.0f,
                PrintQualityEstimator.MaximumPostProcessQuality);
        }
    }
}
