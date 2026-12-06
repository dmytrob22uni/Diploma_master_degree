using UnityEngine;
using Coursework_Master_Degree.Game.Controller;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items.Power;

namespace Coursework_Master_Degree.Game.StateMachine.State
{
    /// <summary>
    /// Aimed outlet targeting for one free power plug. A successful selection
    /// returns to free walk because a plug has exactly one socket.
    /// </summary>
    public class GameStatePlugConnect : GameState
    {
        public PowerPlug Plug { get; }
        public PowerConnectMode Mode { get; }
        public GameState ReturnState { get; }

        private readonly PlayerController playerController;
        private readonly InterfaceController interfaceController;
        private PlugConnectTargeting targeting;
        private bool isTransitioning;

        public PowerSocket HoveredSocket =>
            targeting != null ? targeting.HoveredSocket : null;

        public string LastReason =>
            targeting != null ? targeting.LastReason : null;

        public GameStatePlugConnect(
            PowerPlug plug,
            PowerConnectMode mode,
            GameState returnState = null)
        {
            Plug = plug;
            Mode = mode;
            ReturnState = returnState;

            playerController = GameStateManager.Instance.PlayerController;
            interfaceController = GameStateManager.Instance.InterfaceController;
        }

        public override void OnEnter()
        {
            HideCursor();

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.EnablePlugConnectStateInput();

            if (Plug == null)
            {
                ReturnToFreeWalk();
                return;
            }

            manager.InputReader.OnQuitEvent += HandleCancel;

            if (Mode == PowerConnectMode.Connect)
            {
                manager.InputReader.OnConnectPlugEvent += HandleSelect;
            }
            else
            {
                manager.InputReader.OnDisconnectPlugEvent += HandleSelect;
            }

            playerController.SetPowerConnectState(true);
            interfaceController.SetPlugConnectState(true);

            targeting = PlugConnectTargeting.Ensure();
            targeting.Begin(Plug, Mode);
        }

        public override void OnExit()
        {
            isTransitioning = true;

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.OnQuitEvent -= HandleCancel;
            manager.InputReader.OnConnectPlugEvent -= HandleSelect;
            manager.InputReader.OnDisconnectPlugEvent -= HandleSelect;

            if (targeting != null)
            {
                targeting.End();
                targeting = null;
            }

            interfaceController.SetPlugConnectState(false);
            playerController.SetPowerConnectState(false);

            manager.InputReader.DisableAllInput();
            HideCursor();
        }

        private void HandleSelect()
        {
            if (targeting == null || targeting.HoveredSocket == null)
            {
                return;
            }

            if (Mode == PowerConnectMode.Connect)
            {
                string reason = Plug.TryConnectTo(targeting.HoveredSocket);

                if (!string.IsNullOrEmpty(reason))
                {
                    targeting.ShowReason(reason);
                    return;
                }

                ReturnToFreeWalk();
                return;
            }

            if (targeting.HoveredSocket.ConnectedPlug != Plug)
            {
                targeting.ShowReason("This plug is not connected here.");
                return;
            }

            if (!Plug.TryDisconnect(out string disconnectReason))
            {
                targeting.ShowReason(disconnectReason);
                return;
            }

            ReturnToFreeWalk();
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
