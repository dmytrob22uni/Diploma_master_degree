using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    [CreateAssetMenu(fileName = "item_wear_logic_time_SO", menuName = "Game Items/Wear/Item Wear Logic Time SO", order = 4)]
    public class ItemWearLogicTimeSO : ItemWearLogicSO
    {
        public override WearGroup Group => WearGroup.Thermal;

        protected override float CalculateEquivalentReferenceUnits(
            in WearSample sample,
            in WearContext context)
        {
            float hotSeconds = Mathf.Max(0.0f, context.Reference.HotSeconds);

            return Mathf.Max(0.0f, sample.DeltaTime) /
                Mathf.Max(0.001f, hotSeconds) *
                context.TimeScale;
        }
    }
}
