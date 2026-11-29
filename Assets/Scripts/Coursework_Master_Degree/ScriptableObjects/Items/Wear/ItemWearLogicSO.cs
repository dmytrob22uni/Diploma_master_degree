using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    /// <summary>
    /// One wear mechanism. The asset no longer stores a raw points/hour or
    /// points/metre rate; it stores how many reference prints (or uses) the
    /// part should survive. The derivative only decides how the current job's
    /// key factors change that reference budget.
    /// </summary>
    public abstract class ItemWearLogicSO : ScriptableObject
    {
        [HideInInspector]
        public float ExpectedLifetime = 4.0f;

        public abstract WearGroup Group { get; }

        /// <summary>
        /// False for consumables such as a filament spool, where condition is
        /// physical remaining material rather than a reference lifetime.
        /// </summary>
        public virtual bool UsesLifetime => true;

        public virtual float CalculateWear(
            in WearSample sample,
            in WearContext context)
        {
            WearContext activeContext = context ?? WearContext.Unscaled;
            float equivalent = Mathf.Max(
                0.0f,
                CalculateEquivalentReferenceUnits(sample, activeContext));

            if (!UsesLifetime)
            {
                return equivalent * 100.0f *
                    activeContext.MasterMultiplier;
            }

            return equivalent /
                Mathf.Max(0.1f, ExpectedLifetime) *
                100.0f *
                activeContext.MasterMultiplier *
                activeContext.GroupMultiplier(Group);
        }

        /// <summary>
        /// Returns how many reference lifetime units this sample consumes.
        /// For time/filament/distance/airflow logic one unit is one reference
        /// print. For use-based logic one unit is one use.
        /// </summary>
        protected abstract float CalculateEquivalentReferenceUnits(
            in WearSample sample,
            in WearContext context);

        public virtual void OnValidate()
        {
            ExpectedLifetime = Mathf.Max(0.1f, ExpectedLifetime);
        }
    }
}
