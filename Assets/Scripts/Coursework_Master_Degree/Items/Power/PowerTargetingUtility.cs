using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine;

namespace Coursework_Master_Degree.Items.Power
{
    internal static class PowerTargetingUtility
    {
        public static void AttachToManager(GameObject host)
        {
            if (host == null)
            {
                return;
            }

            GameStateManager manager = GameStateManager.Instance;

            if (manager != null)
            {
                host.transform.SetParent(manager.transform, false);
            }
        }
    }
}
