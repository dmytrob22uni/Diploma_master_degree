using UnityEngine;
using Coursework_Master_Degree.Game.Controller;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items.Power;

namespace Coursework_Master_Degree.Game.StateMachine.State
{
    /// <summary>
    /// Aimed lamp connection state for a wall switch. The player walks freely
    /// and clicks lamps; the state stays open so several lamps can be connected
    /// or disconnected before quitting with Q.
    /// </summary>
    public class GameStateSwitchConnect : GameState
    {
        public ItemPowerDataHolder Switch { get; }
        public PowerConnectMode Mode { get; }
        public GameState ReturnState { get; }

        private readonly PlayerController playerController;
        private readonly InterfaceController interfaceController;
        private SwitchConnectTargeting targeting;
        private bool isTransitioning;

        public ItemPowerDataHolder HoveredLamp =>
            targeting != null ? targeting.HoveredLamp : null;

        public string LastReason =>
            targeting != null ? targeting.LastReason : null;

        public GameStateSwitchConnect(
            ItemPowerDataHolder switchItem,
            PowerConnectMode mode,
            GameState returnState = null)
        {
            Switch = switchItem;
            Mode = mode;
            ReturnState = returnState;

            playerController = GameStateManager.Instance.PlayerController;
            interfaceController = GameStateManager.Instance.InterfaceController;
        }

        public override void OnEnter()
        {
            HideCursor();

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.EnableSwitchConnectStateInput();

            if (Switch == null)
            {
                ReturnToFreeWalk();
                return;
            }

            manager.InputReader.OnQuitEvent += HandleCancel;

            if (Mode == PowerConnectMode.Connect)
            {
                manager.InputReader.OnConnectSwitchEvent += HandleSelect;
            }
            else
            {
                manager.InputReader.OnDisconnectSwitchEvent += HandleSelect;
            }

            playerController.SetPowerConnectState(true);
            interfaceController.SetSwitchConnectState(true);

            targeting = SwitchConnectTargeting.Ensure();
            targeting.Begin(Switch, Mode);
        }

        public override void OnExit()
        {
            isTransitioning = true;

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.OnQuitEvent -= HandleCancel;
            manager.InputReader.OnConnectSwitchEvent -= HandleSelect;
            manager.InputReader.OnDisconnectSwitchEvent -= HandleSelect;

            if (targeting != null)
            {
                targeting.End();
                targeting = null;
            }

            interfaceController.SetSwitchConnectState(false);
            playerController.SetPowerConnectState(false);

            manager.InputReader.DisableAllInput();
            HideCursor();
        }

        private void HandleSelect()
        {
            if (targeting == null || targeting.HoveredLamp == null)
            {
                return;
            }

            ItemPowerDataHolder lamp = targeting.HoveredLamp;
            string reason = Mode == PowerConnectMode.Connect
                ? Switch.TryConnectLamp(lamp)
                : Switch.TryDisconnectLamp(lamp);

            if (!string.IsNullOrEmpty(reason))
            {
                targeting.ShowReason(reason);
                return;
            }

            targeting.ShowReason(null);
            targeting.Refresh();
        }

        private void HandleCancel()
        {
            ReturnToFreeWalk();
        }

        private void ReturnToFreeWalk()
        {
            if (isTransitioning)
            {
                return;
            }

            isTransitioning = true;

            GameState target = ReturnState ?? new GameStateFreeWalk();
            GameStateManager.Instance.ChangeState(target);
        }
    }
}
