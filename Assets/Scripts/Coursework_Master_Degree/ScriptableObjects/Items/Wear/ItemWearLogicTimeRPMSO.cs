using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    [CreateAssetMenu(fileName = "item_wear_logic_time_rpm_SO", menuName = "Game Items/Wear/Item Wear Logic Time RPM SO", order = 6)]
    public class ItemWearLogicTimeRpmSO : ItemWearLogicSO
    {
        [Min(1.0f)]
        [Tooltip(
            "Normal/rated RPM of the fan. Used only to normalize the RPM " +
            "effect; the reference print's RPM sets the baseline.")]
        public float ReferenceRPM = 3000.0f;

        [Min(0.0f)]
        [Tooltip(
            "How much RPM increases the response.\n" +
            "1.0 = at rated RPM the response is doubled\n" +
            "0.5 = at rated RPM the response is 50% higher\n" +
            "0 = RPM has no effect")]
        public float RPMEffect = 1.0f;

        public override WearGroup Group => WearGroup.Airflow;

        protected override float CalculateEquivalentReferenceUnits(
            in WearSample sample,
            in WearContext context)
        {
            float referenceSeconds = Mathf.Max(
                0.001f,
                context.Reference.PrintSeconds);

            return Mathf.Max(0.0f, sample.PrintingSeconds) /
                referenceSeconds *
                context.AirflowScale *
                ItemWearMathTool.RpmRatio(
                    sample.FanRPM,
                    context.Reference.FanRPM,
                    ReferenceRPM,
                    RPMEffect);
        }

        public override void OnValidate()
        {
            base.OnValidate();
            ReferenceRPM = Mathf.Max(1.0f, ReferenceRPM);
            RPMEffect = Mathf.Max(0.0f, RPMEffect);
        }
    }
}
