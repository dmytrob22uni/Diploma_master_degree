using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    public enum WearTemperatureSource
    {
        EnclosureAware,
        Nozzle,
        Bed,
        Chamber
    }

    [CreateAssetMenu(fileName = "item_wear_logic_time_temperature_SO", menuName = "Game Items/Wear/Item Wear Logic Time Temperature SO", order = 7)]
    public class ItemWearLogicTimeTemperatureSO : ItemWearLogicSO
    {
        [Tooltip(
            "Temperature channel used by this part. EnclosureAware uses " +
            "the chamber while installed under a PrinterEnclosure and the " +
            "bed otherwise.")]
        public WearTemperatureSource TemperatureSource =
            WearTemperatureSource.EnclosureAware;

        [Tooltip(
            "Temperature at which the part's response curve starts " +
            "increasing. Wear is relative to the reference print, so this " +
            "no longer acts as an absolute multiplier by itself.")]
        public float ReferenceTemperature = 25.0f;

        [Min(1.0f)]
        [Tooltip(
            "Temperature increase represented by one full temperature effect.\n" +
            "Example: 25°C means every 25°C above the reference adds " +
            "temperatureEffect * 100% to the response.")]
        public float TemperatureRange = 25.0f;

        [Min(0.0f)]
        [Tooltip(
            "How strongly temperature affects wear.\n" +
            "1.0 = +100% response per temperatureRange\n" +
            "0.5 = +50%\n" +
            "2.0 = +200%")]
        public float TemperatureEffect = 1.0f;

        public override WearGroup Group => WearGroup.Thermal;

        protected override float CalculateEquivalentReferenceUnits(
            in WearSample sample,
            in WearContext context)
        {
            float hotSeconds = Mathf.Max(0.0f, context.Reference.HotSeconds);
            float actual = sample.TemperatureFor(TemperatureSource);
            float reference = context.Reference.TemperatureFor(
                TemperatureSource,
                sample.IsEnclosurePart);

            return Mathf.Max(0.0f, sample.DeltaTime) /
                Mathf.Max(0.001f, hotSeconds) *
                context.TimeScale *
                ItemWearMathTool.TemperatureRatio(
                    actual,
                    reference,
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
