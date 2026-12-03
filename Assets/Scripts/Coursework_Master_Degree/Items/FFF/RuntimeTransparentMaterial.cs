using UnityEngine;
using UnityEngine.Rendering;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Creates runtime translucent materials from an authored transparent
    /// template. Keeping the template in Resources ensures the URP transparent
    /// shader variant is included in player builds; switching a freshly found
    /// shader to transparent at runtime can look correct in the editor but fall
    /// back to an opaque variant after stripping.
    /// </summary>
    internal static class RuntimeTransparentMaterial
    {
        private const string TemplateResourcePath =
            "Printing/Runtime/transparent_unlit";

        private static Material template;

        public static Material Create(string name, Color color)
        {
            Material source = LoadTemplate();
            Material material = source != null
                ? new Material(source)
                : CreateFallbackMaterial();

            if (material == null)
            {
                return null;
            }

            material.name = name;
            Configure(material, color);
            return material;
        }

        public static void Configure(Material material, Color color)
        {
            if (material == null)
            {
                return;
            }

            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)RenderQueue.Transparent;

            SetFloat(material, "_Surface", 1.0f);
            SetFloat(material, "_Blend", 0.0f);
            SetFloat(material, "_SrcBlend", (float)BlendMode.SrcAlpha);
            SetFloat(
                material,
                "_DstBlend",
                (float)BlendMode.OneMinusSrcAlpha);
            SetFloat(material, "_SrcBlendAlpha", (float)BlendMode.One);
            SetFloat(
                material,
                "_DstBlendAlpha",
                (float)BlendMode.OneMinusSrcAlpha);
            SetFloat(material, "_ZWrite", 0.0f);
            SetFloat(material, "_AlphaClip", 0.0f);

            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.DisableKeyword("_SURFACE_TYPE_OPAQUE");
            material.DisableKeyword("_ALPHATEST_ON");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");

            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", color);
            }

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", color);
            }
        }

        private static Material LoadTemplate()
        {
            if (template == null)
            {
                template = Resources.Load<Material>(TemplateResourcePath);
            }

            return template;
        }

        private static Material CreateFallbackMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");

            if (shader == null)
            {
                shader = Shader.Find("Unlit/Color");
            }

            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            return shader != null ? new Material(shader) : null;
        }

        private static void SetFloat(
            Material material,
            string property,
            float value)
        {
            if (material.HasProperty(property))
            {
                material.SetFloat(property, value);
            }
        }
    }
}
