using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    [CreateAssetMenu(fileName = "item_wear_logic_uses_SO", menuName = "Game Items/Wear/Item Wear Logic Uses SO", order = 8)]
    public class ItemWearLogicUsesSO : ItemWearLogicSO
    {
        public override WearGroup Group => WearGroup.Use;

        protected override float CalculateEquivalentReferenceUnits(
            in WearSample sample,
            in WearContext context)
        {
            return Mathf.Max(0.0f, sample.CompletedUses) *
                context.UseScale;
        }
    }
}
