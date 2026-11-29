using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    [CreateAssetMenu(fileName = "item_wear_logic_nozzle_SO", menuName = "Game Items/Wear/Item Wear Logic Filament Temperature Abrasiveness SO", order = 2)]
    public class ItemWearLogicFilamentTemperatureAbrasivenessSO : ItemWearLogicSO
    {
        [Tooltip(
            "Temperature at which the part's response curve starts " +
            "increasing. Wear is relative to the reference print.")]
        public float ReferenceTemperature = 220.0f;

        [Min(1.0f)]
        [Tooltip(
            "Temperature increase represented by one full temperature effect.\n" +
            "Example: 25°C means every 25°C above the reference " +
            "adds temperatureEffect * 100% to the response.")]
        public float TemperatureRange = 40.0f;

        [Min(0.0f)]
        [Tooltip(
            "How strongly temperature affects wear.\n" +
            "1.0 = +100% response per temperatureRange\n" +
            "0.5 = +50%\n" +
            "2.0 = +200%")]
        public float TemperatureEffect = 1.0f;

        [Min(0.0f)]
        [Tooltip(
            "Additional response at materialAbrasiveness = 1.\n" +
            "1.0 means maximum abrasiveness doubles the response.")]
        public float AbrasivenessEffect = 1.0f;

        public override WearGroup Group => WearGroup.Abrasion;

        protected override float CalculateEquivalentReferenceUnits(
            in WearSample sample,
            in WearContext context)
        {
            float referenceFilament = Mathf.Max(
                0.001f,
                context.Reference.FilamentMeters);

            return Mathf.Max(0.0f, sample.FilamentMeters) /
                referenceFilament *
                context.FilamentScale *
                ItemWearMathTool.AbrasivenessRatio(
                    sample.MaterialAbrasiveness,
                    context.Reference.MaterialAbrasiveness,
                    AbrasivenessEffect) *
                ItemWearMathTool.TemperatureRatio(
                    sample.NozzleTemperature,
                    context.Reference.NozzleTemperature,
                    ReferenceTemperature,
                    TemperatureRange,
                    TemperatureEffect);
        }

        public override void OnValidate()
        {
            base.OnValidate();
            TemperatureRange = Mathf.Max(1.0f, TemperatureRange);
            TemperatureEffect = Mathf.Max(0.0f, TemperatureEffect);
            AbrasivenessEffect = Mathf.Max(0.0f, AbrasivenessEffect);
        }
    }
}
