using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.Jobs
{
    /// <summary>
    /// One baked estimate. Seconds, filament metres and toolpath metres are
    /// already resolved for the selected material, settings and scale.
    /// </summary>
    public readonly struct PrintEstimate
    {
        public readonly float Seconds;
        public readonly float FilamentMeters;
        public readonly float ToolpathMeters;
        public readonly bool SupportsRequired;

        public PrintEstimate(
            float seconds,
            float filamentMeters,
            float toolpathMeters,
            bool supportsRequired)
        {
            Seconds = seconds;
            FilamentMeters = filamentMeters;
            ToolpathMeters = toolpathMeters;
            SupportsRequired = supportsRequired;
        }

        /// <summary>
        /// Actual average print-space head speed for the baked cell. This is
        /// the value the visual head path should use when available.
        /// </summary>
        public float AverageHeadSpeedMetersPerSecond =>
            Seconds > 0.0001f
                ? ToolpathMeters / Seconds
                : 0.0f;
    }

    /// <summary>
    /// Log-log interpolation over the baked scale samples. Scale is the only
    /// continuous matrix axis; material and settings are categorical lookups.
    /// </summary>
    public static class PrintEstimateScale
    {
        public static bool TrySample(
            float[] scales,
            float[] values,
            int offset,
            int count,
            float scale,
            out float value)
        {
            value = 0.0f;

            if (scales == null ||
                values == null ||
                count <= 0 ||
                offset < 0 ||
                offset + count > values.Length ||
                scales.Length < count)
            {
                return false;
            }

            if (count == 1)
            {
                value = Mathf.Max(0.0f, values[offset]);
                return value > 0.0f;
            }

            scale = Mathf.Max(0.0001f, scale);

            int upper = 1;

            while (upper < count - 1 &&
                   scales[upper] < scale)
            {
                upper++;
            }

            int lower = Mathf.Max(0, upper - 1);

            float s0 = scales[lower];
            float s1 = scales[upper];
            float v0 = values[offset + lower];
            float v1 = values[offset + upper];

            if (s0 <= 0.0f ||
                s1 <= 0.0f ||
                s1 <= s0 ||
                v0 <= 0.0f ||
                v1 <= 0.0f)
            {
                return false;
            }

            if (scale <= s0)
            {
                value = v0 * Mathf.Pow(scale / s0, LogSlope(s0, s1, v0, v1));
                return value > 0.0f;
            }

            if (scale >= s1)
            {
                value = v1 * Mathf.Pow(scale / s1, LogSlope(s0, s1, v0, v1));
                return value > 0.0f;
            }

            float t = Mathf.Log(scale / s0) / Mathf.Log(s1 / s0);
            value = Mathf.Exp(
                Mathf.Lerp(Mathf.Log(v0), Mathf.Log(v1), t));

            return value > 0.0f;
        }

        private static float LogSlope(
            float s0,
            float s1,
            float v0,
            float v1)
        {
            return Mathf.Log(v1 / v0) / Mathf.Log(s1 / s0);
        }
    }
}
