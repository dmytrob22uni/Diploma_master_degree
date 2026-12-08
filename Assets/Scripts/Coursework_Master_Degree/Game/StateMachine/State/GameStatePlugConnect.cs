using UnityEngine;
using Coursework_Master_Degree.Items.Power;

namespace Coursework_Master_Degree.Game.StateMachine.State
{
    public enum PlugConnectMode
    {
        Connect,
        Disconnect
    }

    /// <summary>
    /// Aimed outlet selection for a free power plug. Connect mode carries the
    /// plug, previews it on the hovered outlet and inserts it on selection.
    /// Cancel returns the plug to its authored free-part location.
    /// </summary>
    public class GameStatePlugConnect : GameState
    {
        public PowerPlug Plug { get; }
        public PlugConnectMode Mode { get; }
        public GameState ReturnState { get; }

        private bool preparedPlug;
        private bool isTransitioning;

        public GameStatePlugConnect(
            PowerPlug plug,
            PlugConnectMode mode,
            GameState returnState = null)
        {
            Plug = plug;
            Mode = mode;
            ReturnState = returnState;
        }

        public override void OnEnter()
        {
            HideCursor();

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.EnablePlugConnectStateInput();
            manager.InputReader.OnQuitEvent += HandleCancel;

            if (Plug == null)
            {
                ReturnToFreeWalk();
                return;
            }

            PreparePlug();

            if (manager.PlugConnectController == null)
            {
                Debug.LogError(
                    "[GameStatePlugConnect] PlugConnectController is not " +
                    "wired in the scene.");
                RestorePlug();
                ReturnToFreeWalk();
                return;
            }

            manager.PlugConnectController.PlugConnectCompleted +=
                HandlePlugConnectCompleted;
            manager.PlugConnectController.EnterPlugConnectMode(Plug, Mode);
        }

        public override void OnExit()
        {
            isTransitioning = true;

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.OnQuitEvent -= HandleCancel;

            if (manager.PlugConnectController != null)
            {
                manager.PlugConnectController.PlugConnectCompleted -=
                    HandlePlugConnectCompleted;
                manager.PlugConnectController.ExitPlugConnectMode();
            }

            RestorePlug();

            manager.InputReader.DisableAllInput();
            HideCursor();
        }

        private void PreparePlug()
        {
            if (Mode != PlugConnectMode.Connect)
            {
                return;
            }

            preparedPlug = true;

            if (Plug.IsConnected)
            {
                Plug.ForceDisconnect(true, true);
            }

            Plug.gameObject.SetActive(false);
        }

        private void RestorePlug()
        {
            if (!preparedPlug || Plug == null)
            {
                return;
            }

            preparedPlug = false;
            Plug.gameObject.SetActive(true);

            if (!Plug.IsConnected)
            {
                Plug.ReturnToHome();
            }
        }

        private void HandleCancel()
        {
            ReturnToFreeWalk();
        }

        private void HandlePlugConnectCompleted()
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
