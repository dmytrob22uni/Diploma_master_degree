using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.Apply
{
    /// <summary>
    /// CPU-painted mask for one plate treatment layer. A coarse grid drives
    /// the gameplay percentage while a higher-resolution texture supplies the
    /// visual brush trail.
    /// </summary>
    internal sealed class PlateCoatingMask
    {
        private const int GridSize = 64;
        private const int TextureSize = 256;
        private const float CompletionCoverage = 0.94f;

        private readonly bool[] cells = new bool[GridSize * GridSize];
        private readonly Color32[] pixels =
            new Color32[TextureSize * TextureSize];

        private Texture2D texture;
        private int coveredCells;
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

        public bool HasPaint => coveredCells > 0;

        public float Coverage01 =>
            (float)coveredCells / cells.Length;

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

            int changedCells = PaintCells(
                u,
                v,
                radiusU,
                radiusV,
                erase,
                out int minCellX,
                out int maxCellX,
                out int minCellY,
                out int maxCellY);

            if (changedCells == 0)
            {
                return 0.0f;
            }

            PaintPixels(
                u,
                v,
                radiusU,
                radiusV,
                erase,
                minCellX,
                maxCellX,
                minCellY,
                maxCellY);
            isDirty = true;
            return changedCells / (float)cells.Length;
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
            float changed = 0.0f;

            for (int index = 0; index <= steps; index++)
            {
                float t = steps <= 0 ? 0.0f : (float)index / steps;
                Vector2 point = Vector2.Lerp(from, to, t);
                changed += Apply(
                    point.x,
                    point.y,
                    radiusU,
                    radiusV,
                    erase);
            }

            return changed;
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
            coveredCells = 0;
            for (int index = 0; index < cells.Length; index++)
            {
                cells[index] = false;
            }

            ClearPixels();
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

        private int PaintCells(
            float u,
            float v,
            float radiusU,
            float radiusV,
            bool erase,
            out int minPixelX,
            out int maxPixelX,
            out int minPixelY,
            out int maxPixelY)
        {
            int minCellX = Mathf.FloorToInt(
                (u - radiusU) * GridSize);
            int maxCellX = Mathf.CeilToInt(
                (u + radiusU) * GridSize);
            int minCellY = Mathf.FloorToInt(
                (v - radiusV) * GridSize);
            int maxCellY = Mathf.CeilToInt(
                (v + radiusV) * GridSize);

            minCellX = Mathf.Clamp(minCellX, 0, GridSize - 1);
            maxCellX = Mathf.Clamp(maxCellX, 0, GridSize - 1);
            minCellY = Mathf.Clamp(minCellY, 0, GridSize - 1);
            maxCellY = Mathf.Clamp(maxCellY, 0, GridSize - 1);

            int changed = 0;

            for (int y = minCellY; y <= maxCellY; y++)
            {
                for (int x = minCellX; x <= maxCellX; x++)
                {
                    float cellU = (x + 0.5f) / GridSize;
                    float cellV = (y + 0.5f) / GridSize;
                    float dx = (cellU - u) / radiusU;
                    float dy = (cellV - v) / radiusV;

                    if (dx * dx + dy * dy > 1.0f)
                    {
                        continue;
                    }

                    int index = y * GridSize + x;

                    if (erase)
                    {
                        if (cells[index])
                        {
                            cells[index] = false;
                            coveredCells = Mathf.Max(0, coveredCells - 1);
                            changed++;
                        }
                    }
                    else if (!cells[index])
                    {
                        cells[index] = true;
                        coveredCells++;
                        changed++;
                    }
                }
            }

            minPixelX = minCellX;
            maxPixelX = maxCellX;
            minPixelY = minCellY;
            maxPixelY = maxCellY;
            return changed;
        }

        private void PaintPixels(
            float u,
            float v,
            float radiusU,
            float radiusV,
            bool erase,
            int minCellX,
            int maxCellX,
            int minCellY,
            int maxCellY)
        {
            float scale = (float)TextureSize / GridSize;
            int minX = Mathf.Clamp(
                Mathf.FloorToInt(minCellX * scale),
                0,
                TextureSize - 1);
            int maxX = Mathf.Clamp(
                Mathf.CeilToInt((maxCellX + 1) * scale),
                0,
                TextureSize - 1);
            int minY = Mathf.Clamp(
                Mathf.FloorToInt(minCellY * scale),
                0,
                TextureSize - 1);
            int maxY = Mathf.Clamp(
                Mathf.CeilToInt((maxCellY + 1) * scale),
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
                    pixels[index] = erase
                        ? new Color32(0, 0, 0, 0)
                        : new Color32(255, 255, 255, 255);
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
