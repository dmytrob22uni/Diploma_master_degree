using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    [CreateAssetMenu(fileName = "item_wear_logic_time_fumes_SO", menuName = "Game Items/Wear/Item Wear Logic Time Fumes SO", order = 5)]
    public class ItemWearLogicTimeFumesSO : ItemWearLogicSO
    {
        [Min(0.0f)]
        [Tooltip(
            "Extra response at fumesDensity = 1.\n" +
            "1.0 means maximum fumes doubles the response relative to zero " +
            "fumes; the reference print sets the actual baseline.")]
        public float FumesEffect = 1.0f;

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
                ItemWearMathTool.FumesRatio(
                    sample.FumesDensity,
                    context.Reference.FumesDensity,
                    FumesEffect);
        }

        public override void OnValidate()
        {
            base.OnValidate();
            FumesEffect = Mathf.Max(0.0f, FumesEffect);
        }
    }
}
