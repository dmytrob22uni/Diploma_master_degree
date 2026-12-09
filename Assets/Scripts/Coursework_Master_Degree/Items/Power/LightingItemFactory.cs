using UnityEngine;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Adds the runtime lighting behaviour to authored power prefabs. The
    /// switch and lamp prefabs only carry <see cref="ItemPowerDataHolder"/>,
    /// so the role components are attached automatically for scene items and
    /// for items bought from the market.
    /// </summary>
    public static class LightingItemFactory
    {
        public static void Ensure(GameObject item)
        {
            if (item == null ||
                !item.TryGetComponent(out ItemPowerDataHolder power))
            {
                return;
            }

            if (power.IsBatteryItem())
            {
                EnsureBatterySwitch(power);
                return;
            }

            if (power.IsPowerControllingItem())
            {
                if (!item.TryGetComponent(out WallSwitch _))
                {
                    item.AddComponent<WallSwitch>();
                }

                return;
            }

            if (power.IsEmittingItem() &&
                !item.TryGetComponent(out LightFixture _))
            {
                item.AddComponent<LightFixture>();
            }
        }

        private static void EnsureBatterySwitch(ItemPowerDataHolder power)
        {
            if (power == null ||
                power.TumblerToRotations == null ||
                power.TumblerToRotations.ItemPart == null)
            {
                return;
            }

            Transform tumbler = power.TumblerToRotations.ItemPart.transform;
            Collider[] colliders = tumbler.GetComponentsInChildren<Collider>(
                true);

            for (int index = 0; index < colliders.Length; index++)
            {
                Collider collider = colliders[index];

                if (collider == null ||
                    collider.GetComponent<BatteryClosetSwitch>() != null)
                {
                    continue;
                }

                collider.gameObject.AddComponent<BatteryClosetSwitch>();
            }
        }
    }
}
