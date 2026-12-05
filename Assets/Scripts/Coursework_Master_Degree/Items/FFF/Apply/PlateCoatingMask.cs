using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.Apply
{
    /// <summary>
    /// CPU-painted mask for one plate treatment layer. Coverage is measured
    /// from the same pixels that are rendered, so the displayed percentage
    /// reaches 100 only when the visible plate is actually covered.
    /// </summary>
    internal sealed class PlateCoatingMask
    {
        private const int TextureSize = 256;
        private const float CompletionCoverage = 0.995f;

        private readonly Color32[] pixels =
            new Color32[TextureSize * TextureSize];

        private Texture2D texture;
        private int coveredPixels;
        private bool isDirty;

        public PlateCoatingMask(string name)
        {
            texture = new Texture2D(
                TextureSize,
                TextureSize,
                TextureFormat.RGBA32,
                false,
                false)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };

            ClearPixels();
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        public Texture2D Texture => texture;

        public bool HasPaint => coveredPixels > 0;

        public float Coverage01 =>
            (float)coveredPixels / pixels.Length;

        public float Progress01 => Mathf.Clamp01(
            Coverage01 / CompletionCoverage);

        public bool IsComplete => Progress01 >= 1.0f;

        public float Apply(
            float u,
            float v,
            float radiusU,
            float radiusV,
            bool erase = false)
        {
            if (texture == null ||
                radiusU <= 0.0f ||
                radiusV <= 0.0f)
            {
                return 0.0f;
            }

            float before = Coverage01;
            PaintPixels(u, v, radiusU, radiusV, erase);

            if (IsComplete && !erase)
            {
                FillRemainingPixels();
            }

            isDirty = true;
            return Mathf.Abs(Coverage01 - before);
        }

        public float ApplyLine(
            Vector2 from,
            Vector2 to,
            float radiusU,
            float radiusV,
            bool erase = false)
        {
            Vector2 delta = to - from;
            float distance = delta.magnitude;
            float step = Mathf.Max(
                0.0001f,
                Mathf.Min(radiusU, radiusV) * 0.45f);
            int steps = Mathf.Max(1, Mathf.CeilToInt(distance / step));
            float before = Coverage01;

            for (int index = 0; index <= steps; index++)
            {
                float t = steps <= 0 ? 0.0f : (float)index / steps;
                Vector2 point = Vector2.Lerp(from, to, t);
                PaintPixels(
                    point.x,
                    point.y,
                    radiusU,
                    radiusV,
                    erase);
            }

            if (IsComplete && !erase)
            {
                FillRemainingPixels();
            }

            isDirty = true;
            return Mathf.Abs(Coverage01 - before);
        }

        public void Flush()
        {
            if (!isDirty || texture == null)
            {
                return;
            }

            isDirty = false;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        public void Clear()
        {
            coveredPixels = 0;
            ClearPixels();
            isDirty = true;
            Flush();
        }

        public void Dispose()
        {
            if (texture != null)
            {
                Object.Destroy(texture);
                texture = null;
            }
        }

        private void PaintPixels(
            float u,
            float v,
            float radiusU,
            float radiusV,
            bool erase)
        {
            int minX = Mathf.Clamp(
                Mathf.FloorToInt((u - radiusU) * TextureSize),
                0,
                TextureSize - 1);
            int maxX = Mathf.Clamp(
                Mathf.CeilToInt((u + radiusU) * TextureSize),
                0,
                TextureSize - 1);
            int minY = Mathf.Clamp(
                Mathf.FloorToInt((v - radiusV) * TextureSize),
                0,
                TextureSize - 1);
            int maxY = Mathf.Clamp(
                Mathf.CeilToInt((v + radiusV) * TextureSize),
                0,
                TextureSize - 1);

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float pixelU = (x + 0.5f) / TextureSize;
                    float pixelV = (y + 0.5f) / TextureSize;
                    float dx = (pixelU - u) / radiusU;
                    float dy = (pixelV - v) / radiusV;

                    if (dx * dx + dy * dy > 1.0f)
                    {
                        continue;
                    }

                    int index = y * TextureSize + x;

                    if (erase)
                    {
                        if (pixels[index].a > 0)
                        {
                            pixels[index] = new Color32(0, 0, 0, 0);
                            coveredPixels = Mathf.Max(
                                0,
                                coveredPixels - 1);
                        }
                    }
                    else if (pixels[index].a == 0)
                    {
                        pixels[index] = new Color32(255, 255, 255, 255);
                        coveredPixels++;
                    }
                }
            }
        }

        private void FillRemainingPixels()
        {
            if (coveredPixels >= pixels.Length)
            {
                return;
            }

            for (int index = 0; index < pixels.Length; index++)
            {
                if (pixels[index].a == 0)
                {
                    pixels[index] = new Color32(255, 255, 255, 255);
                    coveredPixels++;
                }
            }
        }

        private void ClearPixels()
        {
            for (int index = 0; index < pixels.Length; index++)
            {
                pixels[index] = new Color32(0, 0, 0, 0);
            }
        }
    }
}
