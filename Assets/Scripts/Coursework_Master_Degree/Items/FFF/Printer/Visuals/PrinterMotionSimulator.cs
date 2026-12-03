using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Procedural print-space nozzle path for the active print. The head and
    /// bed share one print-space speed vector; the concrete
    /// <see cref="PrinterMotionBase"/> maps X/Z onto the physical axes. On the
    /// MK4S, Z moves the bed, so the bed and nozzle already work in tandem.
    ///
    /// The job clock remains the baked estimate. The visible path is a
    /// per-layer visual raster, not the slicer toolpath, whose length is
    /// chosen so that at 1x the head covers it at the baked average toolpath
    /// speed. The simulation multiplier advances progress by Nx, so the same
    /// path plays Nx faster without a second timer. Layer bounds include the
    /// generated Auto support columns, so the raster also visits support
    /// footprints below overhangs.
    /// </summary>
    internal sealed class PrinterMotionSimulator
    {
        private const float MinReturnSpeedMetersPerSecond = 0.25f;
        private const float ZHopMeters = 0.0006f;
        private const int MaxRasterRows = 256;
        private const float MinRasterExtentMeters = 0.0001f;

        /// <summary>
        /// Closed raster polyline with cumulative distances for O(log n)
        /// lookup. Built once per layer, never per frame.
        /// </summary>
        private sealed class LayerRaster
        {
            public Vector2[] Points;
            public float[] Distances;
            public float Length;
        }

        /// <summary>
        /// One layer's motion: a travel from the previous layer's end point to
        /// the raster start, followed by the looping raster.
        /// </summary>
        private sealed class LayerMotion
        {
            public Vector2 TravelStart;
            public Vector2 TravelEnd;
            public float TravelLength;
            public LayerRaster Raster;
            public float PathLength;
        }

        private PrinterMotionBase motion;
        private Vector2 fallbackMin;
        private Vector2 fallbackMax;
        private PrintLayerBounds[] layerBounds;
        private Bounds bedBounds;
        private float totalHeight;
        private float layerHeight;
        private int layerCount;
        private float printSpeedMetersPerSecond;
        private float estimatedSeconds;
        private bool returning;

        private int currentLayer = -1;
        private LayerMotion currentLayerMotion;
        private Vector3 lastHeadTarget;
        private bool hasLastHeadTarget;

        public void Begin(
            PrinterMotionBase targetMotion,
            Bounds targetBedBounds,
            float targetLayerHeight,
            PrintLayerBounds[] targetLayerBounds,
            float targetPrintSpeedMetersPerSecond,
            float targetEstimatedSeconds)
        {
            motion = targetMotion;
            bedBounds = targetBedBounds;
            layerHeight = Mathf.Max(0.00001f, targetLayerHeight);
            layerBounds = targetLayerBounds;
            printSpeedMetersPerSecond = Mathf.Max(
                0.0001f,
                targetPrintSpeedMetersPerSecond);
            estimatedSeconds = Mathf.Max(0.001f, targetEstimatedSeconds);
            returning = motion != null;
            currentLayer = -1;
            currentLayerMotion = null;
            hasLastHeadTarget = motion != null;
            lastHeadTarget = motion != null
                ? motion.GetNozzlePrintPosition()
                : Vector3.zero;

            if (motion == null)
            {
                layerCount = 0;
                return;
            }

            Vector3 volume = motion.BuildVolume;
            float limitX = Mathf.Max(0.0f, volume.x * 0.5f);
            float limitZ = Mathf.Max(0.0f, volume.z * 0.5f);

            fallbackMin = new Vector2(bedBounds.min.x, bedBounds.min.z);
            fallbackMax = new Vector2(bedBounds.max.x, bedBounds.max.z);

            fallbackMin.x = Mathf.Clamp(fallbackMin.x, -limitX, limitX);
            fallbackMax.x = Mathf.Clamp(fallbackMax.x, -limitX, limitX);
            fallbackMin.y = Mathf.Clamp(fallbackMin.y, -limitZ, limitZ);
            fallbackMax.y = Mathf.Clamp(fallbackMax.y, -limitZ, limitZ);

            if (fallbackMin.x > fallbackMax.x)
            {
                fallbackMin.x = fallbackMax.x =
                    Mathf.Clamp(bedBounds.center.x, -limitX, limitX);
            }

            if (fallbackMin.y > fallbackMax.y)
            {
                fallbackMin.y = fallbackMax.y =
                    Mathf.Clamp(bedBounds.center.z, -limitZ, limitZ);
            }

            totalHeight = Mathf.Max(0.0f, bedBounds.size.y);
            layerCount = Mathf.Max(
                1,
                Mathf.CeilToInt(totalHeight / layerHeight));
        }

        public void Resume()
        {
            returning = motion != null;
        }

        public void Tick(float progress, float simulatedDelta)
        {
            if (motion == null)
            {
                return;
            }

            Vector3 target = CalculateTarget(progress);

            if (returning)
            {
                Vector3 current = motion.GetNozzlePrintPosition();
                // A resume/start return is a travel move. Keep it faster
                // than the print path so a moving target can be caught.
                float returnSpeed = Mathf.Max(
                    MinReturnSpeedMetersPerSecond,
                    printSpeedMetersPerSecond * 1.5f);
                float step = returnSpeed *
                    Mathf.Max(0.0f, simulatedDelta);
                Vector3 next = step > 0.0f
                    ? Vector3.MoveTowards(current, target, step)
                    : current;

                motion.ApplyNozzlePosition(next);

                if ((next - target).sqrMagnitude <= 0.0000001f)
                {
                    returning = false;
                }

                return;
            }

            motion.ApplyNozzlePosition(target);
        }

        private Vector3 CalculateTarget(float progress)
        {
            if (totalHeight <= 0.0001f || layerCount <= 0)
            {
                Vector2 center = (fallbackMin + fallbackMax) * 0.5f;
                Vector3 fallback = new Vector3(
                    center.x,
                    bedBounds.min.y,
                    center.y);

                lastHeadTarget = fallback;
                hasLastHeadTarget = true;
                return fallback;
            }

            float p = Mathf.Clamp01(progress);
            float layerPosition = p * layerCount;
            int layer = Mathf.Min(
                layerCount - 1,
                Mathf.FloorToInt(layerPosition));
            float layerT = Mathf.Clamp01(layerPosition - layer);

            PrintLayerBounds bounds = GetLayerBounds(layer);
            float layerTime = estimatedSeconds / Mathf.Max(1, layerCount);
            float pathLength = printSpeedMetersPerSecond * layerTime;

            if (currentLayer != layer ||
                currentLayerMotion == null ||
                !Mathf.Approximately(
                    currentLayerMotion.PathLength,
                    pathLength))
            {
                Vector2 travelStart = hasLastHeadTarget
                    ? new Vector2(lastHeadTarget.x, lastHeadTarget.z)
                    : new Vector2(bounds.Min.x, bounds.Min.y);

                currentLayerMotion = BuildLayerMotion(
                    bounds,
                    pathLength,
                    travelStart);
                currentLayer = layer;
            }

            Vector2 xz = PointAtDistance(
                currentLayerMotion,
                layerT * currentLayerMotion.PathLength);

            float y = bedBounds.min.y + Mathf.Min(
                totalHeight,
                layerPosition * layerHeight);

            // Lift only near the top of the layer, then return to zero with
            // zero slope at the boundary. The old ramp snapped down when the
            // next layer started.
            float hopT = Mathf.Clamp01((layerT - 0.8f) / 0.2f);
            float hop = Mathf.SmoothStep(0.0f, 1.0f, hopT);
            y += ZHopMeters * Mathf.Sin(Mathf.PI * hop);

            Vector3 target = new Vector3(xz.x, y, xz.y);
            lastHeadTarget = target;
            hasLastHeadTarget = true;
            return target;
        }

        private PrintLayerBounds GetLayerBounds(int layer)
        {
            if (layerBounds != null && layerBounds.Length > 0)
            {
                return layerBounds[Mathf.Clamp(
                    layer,
                    0,
                    layerBounds.Length - 1)];
            }

            return new PrintLayerBounds(fallbackMin, fallbackMax);
        }

        private static LayerMotion BuildLayerMotion(
            PrintLayerBounds bounds,
            float pathLength,
            Vector2 travelStart)
        {
            Vector2 rasterStart = new Vector2(
                bounds.Min.x,
                bounds.Min.y);

            return new LayerMotion
            {
                TravelStart = travelStart,
                TravelEnd = rasterStart,
                TravelLength = Vector2.Distance(
                    travelStart,
                    rasterStart),
                Raster = BuildRaster(bounds, pathLength),
                PathLength = Mathf.Max(0.0001f, pathLength)
            };
        }

        /// <summary>
        /// Builds a closed serpentine raster inside the layer bounds. Rows run
        /// along print-space X so the MK4S bed only steps by the row pitch on
        /// Z; the nozzle carries most of the visible motion.
        /// </summary>
        private static LayerRaster BuildRaster(
            PrintLayerBounds bounds,
            float targetLength)
        {
            float minX = bounds.Min.x;
            float maxX = bounds.Max.x;
            float minZ = bounds.Min.y;
            float maxZ = bounds.Max.y;
            float width = Mathf.Max(
                MinRasterExtentMeters,
                maxX - minX);
            float depth = Mathf.Max(
                MinRasterExtentMeters,
                maxZ - minZ);

            float rowEstimate =
                (Mathf.Max(0.0001f, targetLength) - depth) / width;
            int rows = Mathf.Clamp(
                Mathf.CeilToInt(Mathf.Min(
                    rowEstimate,
                    MaxRasterRows)),
                1,
                MaxRasterRows);

            float pitch = depth / rows;
            int pointCount = rows * 2 + 2;
            Vector2[] points = new Vector2[pointCount];
            int index = 0;

            points[index++] = new Vector2(minX, minZ);

            for (int i = 0; i < rows; i++)
            {
                float z = minZ + (i + 0.5f) * pitch;
                bool leftToRight = (i & 1) == 0;

                points[index++] = new Vector2(
                    leftToRight ? minX : maxX,
                    z);
                points[index++] = new Vector2(
                    leftToRight ? maxX : minX,
                    z);
            }

            points[index] = new Vector2(minX, minZ);

            float[] distances = new float[points.Length];

            for (int i = 1; i < points.Length; i++)
            {
                distances[i] = distances[i - 1] +
                    Vector2.Distance(points[i - 1], points[i]);
            }

            return new LayerRaster
            {
                Points = points,
                Distances = distances,
                Length = distances[distances.Length - 1]
            };
        }

        private static Vector2 PointAtDistance(
            LayerMotion layerMotion,
            float distance)
        {
            if (layerMotion == null)
            {
                return Vector2.zero;
            }

            if (distance <= layerMotion.TravelLength)
            {
                float t = layerMotion.TravelLength > 0.000001f
                    ? distance / layerMotion.TravelLength
                    : 0.0f;

                return Vector2.Lerp(
                    layerMotion.TravelStart,
                    layerMotion.TravelEnd,
                    Mathf.Clamp01(t));
            }

            return PointAtDistance(
                layerMotion.Raster,
                distance - layerMotion.TravelLength);
        }

        private static Vector2 PointAtDistance(
            LayerRaster raster,
            float distance)
        {
            if (raster == null ||
                raster.Points == null ||
                raster.Points.Length == 0)
            {
                return Vector2.zero;
            }

            if (raster.Length <= 0.000001f)
            {
                return raster.Points[0];
            }

            distance = Mathf.Repeat(distance, raster.Length);

            float[] distances = raster.Distances;
            int low = 0;
            int high = distances.Length - 1;

            while (low < high)
            {
                int mid = (low + high) >> 1;

                if (distances[mid] < distance)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid;
                }
            }

            int index = Mathf.Max(1, low);
            float segment = distances[index] - distances[index - 1];
            float t = segment > 0.000001f
                ? (distance - distances[index - 1]) / segment
                : 0.0f;

            return Vector2.Lerp(
                raster.Points[index - 1],
                raster.Points[index],
                Mathf.Clamp01(t));
        }
    }
}
