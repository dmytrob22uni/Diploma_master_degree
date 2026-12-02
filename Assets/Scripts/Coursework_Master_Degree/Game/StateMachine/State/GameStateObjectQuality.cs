using Coursework_Master_Degree.Game.Controller;

namespace Coursework_Master_Degree.Game.StateMachine.State
{
    public class GameStateObjectQuality : GameState
    {
        // Controllers
        private readonly PlayerController playerController;
        private readonly InterfaceController interfaceController;

        public GameStateObjectQuality()
        {
            playerController = GameStateManager.Instance.PlayerController;
            interfaceController = GameStateManager.Instance.InterfaceController;
        }

        public override void OnEnter()
        {
            HideCursor();

            GameStateManager.Instance.InputReader.EnableObjectQualityStateInput();

            playerController.SetObjectQualityState(true);
            interfaceController.SetObjectQualityState(true);
        }

        public override void OnExit()
        {
            interfaceController.SetObjectQualityState(false);
            playerController.SetObjectQualityState(false);

            GameStateManager.Instance.InputReader.DisableAllInput();
        }
    }
}
