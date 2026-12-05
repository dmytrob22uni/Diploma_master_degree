using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.Apply
{
    /// <summary>
    /// Small runtime spray mist used by adhesive and cleaning sprays. It is a
    /// deliberately lightweight particle system so the apply state has an
    /// authored-looking spray without a prefab dependency.
    /// </summary>
    internal sealed class SprayMistEffect
    {
        private const int TextureSize = 32;

        private readonly ParticleSystem particles;
        private readonly ParticleSystemRenderer renderer;
        private readonly Material material;
        private readonly Texture2D texture;
        private bool isEmitting;

        public SprayMistEffect(Transform parent)
        {
            GameObject root = new GameObject("spray_mist");
            root.transform.SetParent(parent, false);

            particles = root.AddComponent<ParticleSystem>();
            renderer = root.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = particles.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.32f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.004f, 0.018f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.9f, 0.95f, 1.0f, 0.28f));
            main.gravityModifier = 0.12f;
            main.maxParticles = 220;

            ParticleSystem.ShapeModule shape = particles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 18.0f;
            shape.radius = 0.0015f;
            shape.radiusThickness = 1.0f;

            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = false;
            emission.rateOverTime = 70.0f;

            ParticleSystem.ColorOverLifetimeModule fade =
                particles.colorOverLifetime;
            fade.enabled = true;
            Gradient gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0.0f),
                    new GradientColorKey(Color.white, 1.0f),
                },
                new[]
                {
                    new GradientAlphaKey(0.35f, 0.0f),
                    new GradientAlphaKey(0.12f, 0.55f),
                    new GradientAlphaKey(0.0f, 1.0f),
                });
            fade.color = new ParticleSystem.MinMaxGradient(gradient);

            texture = CreateMistTexture();
            Shader shader = Shader.Find("Sprites/Default");
            material = shader != null ? new Material(shader) : null;

            if (material != null)
            {
                material.name = "spray_mist_material";
                material.mainTexture = texture;
                renderer.sharedMaterial = material;
            }

            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortingOrder = 2;
            root.SetActive(false);
        }

        public void SetPose(Vector3 position, Vector3 direction)
        {
            Transform transform = particles.transform;
            transform.position = position;
            transform.rotation = direction.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(direction.normalized, Vector3.up)
                : Quaternion.identity;
            particles.gameObject.SetActive(true);
        }

        public void SetEmitting(bool value)
        {
            if (isEmitting == value)
            {
                return;
            }

            isEmitting = value;
            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = value;

            if (value)
            {
                particles.Play();
            }
        }

        public void Hide()
        {
            SetEmitting(false);

            if (particles != null)
            {
                particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                particles.gameObject.SetActive(false);
            }
        }

        public void Dispose()
        {
            if (particles != null)
            {
                Object.Destroy(particles.gameObject);
            }

            if (material != null)
            {
                Object.Destroy(material);
            }

            if (texture != null)
            {
                Object.Destroy(texture);
            }
        }

        private static Texture2D CreateMistTexture()
        {
            Texture2D texture = new Texture2D(
                TextureSize,
                TextureSize,
                TextureFormat.RGBA32,
                false,
                true)
            {
                name = "spray_mist_texture",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };

            Color32[] pixels = new Color32[TextureSize * TextureSize];

            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    float u = (x + 0.5f) / TextureSize * 2.0f - 1.0f;
                    float v = (y + 0.5f) / TextureSize * 2.0f - 1.0f;
                    float distance = Mathf.Sqrt(u * u + v * v);
                    float alpha = Mathf.Clamp01(1.0f - distance);
                    alpha *= alpha;
                    pixels[y * TextureSize + x] = new Color32(
                        255,
                        255,
                        255,
                        (byte)(alpha * 255.0f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }
    }
}
