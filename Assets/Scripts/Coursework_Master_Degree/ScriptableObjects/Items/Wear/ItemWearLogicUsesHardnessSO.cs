using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    [CreateAssetMenu(fileName = "item_wear_logic_uses_hardness_SO", menuName = "Game Items/Wear/Item Wear Logic Uses Hardness SO", order = 9)]
    public class ItemWearLogicUsesHardnessSO : ItemWearLogicSO
    {
        [Min(0.0f)]
        [Tooltip(
            "Additional response at materialHardness = 1.\n" +
            "1.0 means the hardest material doubles the response.")]
        public float HardnessEffect = 1.0f;

        public override WearGroup Group => WearGroup.Use;

        protected override float CalculateEquivalentReferenceUnits(
            in WearSample sample,
            in WearContext context)
        {
            return Mathf.Max(0.0f, sample.CompletedUses) *
                context.UseScale *
                ItemWearMathTool.HardnessRatio(
                    sample.MaterialHardness,
                    context.Reference.MaterialHardness,
                    HardnessEffect);
        }

        public override void OnValidate()
        {
            base.OnValidate();
            HardnessEffect = Mathf.Max(0.0f, HardnessEffect);
        }
    }
}
