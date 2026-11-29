using UnityEditor;
using UnityEngine;
using Coursework_Master_Degree.Items.Wear;
using Coursework_Master_Degree.ScriptableObjects.Items.Wear;

namespace Coursework_Master_Degree.Editor.Manufacturing
{
    [CustomEditor(typeof(ItemWearLogicSO), true)]
    public sealed class ItemWearLogicSOEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            ItemWearLogicSO logic = (ItemWearLogicSO)target;

            serializedObject.Update();
            SerializedProperty expected =
                serializedObject.FindProperty("ExpectedLifetime");

            DrawPropertiesExcluding(
                serializedObject,
                "m_Script",
                "ExpectedLifetime");

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(
                "Wear summary",
                EditorStyles.boldLabel);

            EditorGUILayout.LabelField(
                "Group",
                logic.Group.ToString());

            if (logic.UsesLifetime)
            {
                string label = logic.Group == WearGroup.Use
                    ? "Expected lifetime (uses)"
                    : "Expected lifetime (reference prints)";
                string tooltip = logic.Group == WearGroup.Use
                    ? "Number of completed uses before this part is worn " +
                      "out. Each use consumes 1 / lifetime of the condition."
                    : "Number of reference prints before this part is worn " +
                      "out. The reference print and its global influence " +
                      "are in the WearTuningSO asset.";

                if (expected != null)
                {
                    if (expected.floatValue <= 0.0f)
                    {
                        expected.floatValue = 0.1f;
                    }

                    EditorGUILayout.PropertyField(
                        expected,
                        new GUIContent(label, tooltip));
                }

                float lifetime = expected != null
                    ? Mathf.Max(0.1f, expected.floatValue)
                    : logic.ExpectedLifetime;
                float loss = 100.0f / lifetime;

                EditorGUILayout.LabelField(
                    "Condition loss per reference unit",
                    loss.ToString("0.##"));
                EditorGUILayout.LabelField(
                    "Reference prints/uses until worn out",
                    lifetime.ToString("0.##"));
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "Consumable wear: condition is physical remaining " +
                    "material (spool filament), not a reference-print " +
                    "lifetime.",
                    MessageType.Info);
            }

            serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space();

            if (GUILayout.Button("Open Wear Calibration"))
            {
                WearCalibrationWindow.Open();
            }
        }
    }

    [CustomEditor(typeof(WearTuningSO))]
    public sealed class WearTuningSOEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            WearTuningSO tuning = (WearTuningSO)target;

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Reference print: " +
                (tuning.Reference != null
                    ? $"{tuning.Reference.PrintSeconds / 3600.0f:0.00} h, " +
                      $"{tuning.Reference.FilamentMeters:0.00} m, " +
                      $"{tuning.Reference.AxisKilometers:0.00} km. "
                    : "not assigned. ") +
                "Per-part lifetimes live on each wear logic asset.",
                MessageType.None);

            if (GUILayout.Button("Open Wear Calibration"))
            {
                WearCalibrationWindow.Open();
            }
        }
    }
}
