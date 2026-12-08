using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items.Power;

namespace Coursework_Master_Degree.Game.StateMachine.State
{
    public enum SwitchConnectMode
    {
        Connect,
        Disconnect
    }

    public class GameStateSwitchConnect : GameState
    {
        public WallSwitch WallSwitch { get; }
        public SwitchConnectMode Mode { get; }
        public GameState ReturnState { get; }

        private bool isTransitioning;

        public GameStateSwitchConnect(
            WallSwitch wallSwitch,
            SwitchConnectMode mode,
            GameState returnState)
        {
            WallSwitch = wallSwitch;
            Mode = mode;
            ReturnState = returnState;
        }

        public override void OnEnter()
        {
            // Lamp targeting is aimed with the center of the screen, so the
            // cursor stays hidden exactly like free walk and device bind.
            HideCursor();

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.EnableSwitchConnectStateInput();
            manager.InputReader.OnQuitEvent += HandleCancel;

            if (manager.InterfaceController != null)
            {
                manager.InterfaceController.SetSwitchConnectState(true);
            }

            if (manager.SwitchConnectController == null)
            {
                Debug.LogError(
                    "[GameStateSwitchConnect] SwitchConnectController is not " +
                    "wired in the scene.");
                ReturnToFreeWalk();
                return;
            }

            if (WallSwitch == null)
            {
                ReturnToFreeWalk();
                return;
            }

            manager.SwitchConnectController.SwitchConnectCompleted +=
                HandleSwitchConnectCompleted;
            manager.SwitchConnectController.EnterSwitchConnectMode(
                WallSwitch,
                Mode);
        }

        public override void OnExit()
        {
            isTransitioning = true;

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.OnQuitEvent -= HandleCancel;

            if (manager.SwitchConnectController != null)
            {
                manager.SwitchConnectController.SwitchConnectCompleted -=
                    HandleSwitchConnectCompleted;
                manager.SwitchConnectController.ExitSwitchConnectMode();
            }

            if (manager.InterfaceController != null)
            {
                manager.InterfaceController.SetSwitchConnectState(false);
            }

            manager.InputReader.DisableAllInput();
            HideCursor();
        }

        private void HandleCancel()
        {
            ReturnToFreeWalk();
        }

        private void HandleSwitchConnectCompleted()
        {
            ReturnToSource();
        }

        private void ReturnToFreeWalk()
        {
            if (isTransitioning)
            {
                return;
            }

            isTransitioning = true;

            GameStateManager.Instance.ChangeState(new GameStateFreeWalk());
        }

        private void ReturnToSource()
        {
            if (isTransitioning)
            {
                return;
            }

            isTransitioning = true;

            GameState target = WallSwitch != null && ReturnState != null
                ? ReturnState
                : new GameStateFreeWalk();

            GameStateManager.Instance.ChangeState(target);
        }
    }
}
