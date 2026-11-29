using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    [CreateAssetMenu(fileName = "item_wear_logic_distance_temperature_SO", menuName = "Game Items/Wear/Item Wear Logic Distance Temperature SO", order = 0)]
    public class ItemWearLogicDistanceTemperatureSO : ItemWearLogicSO
    {
        [Tooltip(
            "Temperature at which the part's response curve starts " +
            "increasing. Wear is relative to the reference print.")]
        public float ReferenceTemperature = 30.0f;

        [Min(1.0f)]
        [Tooltip(
            "Temperature increase represented by one full temperature effect.\n" +
            "Example: 25°C means every 25°C above the reference " +
            "adds temperatureEffect * 100% to the response.")]
        public float TemperatureRange = 25.0f;

        [Min(0.0f)]
        [Tooltip(
            "How strongly temperature affects wear.\n" +
            "1.0 = +100% response per temperatureRange\n" +
            "0.5 = +50%\n" +
            "2.0 = +200%")]
        public float TemperatureEffect = 0.5f;

        public override WearGroup Group => WearGroup.Motion;

        protected override float CalculateEquivalentReferenceUnits(
            in WearSample sample,
            in WearContext context)
        {
            float referenceKilometers = Mathf.Max(
                0.001f,
                context.Reference.AxisKilometers);

            return Mathf.Max(0.0f, sample.AxisKilometers) /
                referenceKilometers *
                context.DistanceScale *
                ItemWearMathTool.TemperatureRatio(
                    sample.ChamberTemperature,
                    context.Reference.ChamberTemperature,
                    ReferenceTemperature,
                    TemperatureRange,
                    TemperatureEffect);
        }

        public override void OnValidate()
        {
            base.OnValidate();
            TemperatureRange = Mathf.Max(1.0f, TemperatureRange);
            TemperatureEffect = Mathf.Max(0.0f, TemperatureEffect);
        }
    }
}
