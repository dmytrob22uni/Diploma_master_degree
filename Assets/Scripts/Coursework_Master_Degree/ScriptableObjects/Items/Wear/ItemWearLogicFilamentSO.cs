using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    /// <summary>
    /// Spool filament consumption. A spool's condition is its remaining
    /// filament, so this logic is deliberately not lifetime-based and is
    /// excluded from the global wear multiplier.
    /// </summary>
    [CreateAssetMenu(fileName = "item_wear_logic_filament_SO", menuName = "Game Items/Wear/Item Wear Logic Filament SO", order = 1)]
    public class ItemWearLogicFilamentSO : ItemWearLogicSO
    {
        public override WearGroup Group => WearGroup.Consumable;

        public override bool UsesLifetime => false;

        protected override float CalculateEquivalentReferenceUnits(
            in WearSample sample,
            in WearContext context)
        {
            float spoolLength = Mathf.Max(
                0.001f,
                sample.SpoolLengthMeters);

            return Mathf.Max(0.0f, sample.FilamentMeters) / spoolLength;
        }
    }
}
