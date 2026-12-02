using Coursework_Master_Degree.Game.Controller;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Game.StateMachine.State
{
    /// <summary>
    /// First-person support cleanup for one finalized print. The state wires
    /// movement, the support hover and the removal controller, then returns to
    /// free walk on quit.
    /// </summary>
    public class GameStatePostProcess : GameState
    {
        private readonly PlayerController playerController;
        private readonly InterfaceController interfaceController;
        private readonly PrintedObjectDataHolder printedObject;

        public GameStatePostProcess(PrintedObjectDataHolder printedObject = null)
        {
            this.printedObject = printedObject;
            playerController = GameStateManager.Instance.PlayerController;
            interfaceController = GameStateManager.Instance.InterfaceController;
        }

        public override void OnEnter()
        {
            HideCursor();

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.EnablePostProcessStateInput();

            playerController.SetPostProcessState(true);
            interfaceController.SetPostProcessState(true);

            SupportRemovalController controller =
                SupportRemovalController.Instance;

            if (controller == null)
            {
                controller = manager.GetComponent<SupportRemovalController>();

                if (controller == null)
                {
                    controller =
                        manager.gameObject.AddComponent<SupportRemovalController>();
                }
            }

            controller.Begin(printedObject, playerController);
        }

        public override void OnExit()
        {
            SupportRemovalController.Instance?.End();

            GameStateManager manager = GameStateManager.Instance;

            interfaceController.SetPostProcessState(false);
            playerController.SetPostProcessState(false);
            manager.InputReader.DisableAllInput();

            HideCursor();
        }
    }
}
