using Coursework_Master_Degree.Game.Controller;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Game.StateMachine.State
{
    /// <summary>
    /// Shared post-process state for sanding and support cutting. One state
    /// handles both tool families; the held tool type selects the processing
    /// behaviour. On exit the source item placement (if any) is resumed so a
    /// half-finished cleanup can continue later.
    /// </summary>
    public class GameStatePostProcess : GameState
    {
        public ItemDataHolder Tool { get; }
        public PrintedObjectDataHolder Target { get; }
        public GameState ReturnState { get; }

        private readonly PlayerController playerController;
        private readonly InterfaceController interfaceController;
        private PostProcessController controller;

        public GameStatePostProcess(
            ItemDataHolder tool,
            PrintedObjectDataHolder target,
            GameState returnState = null)
        {
            Tool = tool;
            Target = target;
            ReturnState = returnState;

            GameStateManager manager = GameStateManager.Instance;
            playerController = manager.PlayerController;
            interfaceController = manager.InterfaceController;
        }

        public override void OnEnter()
        {
            ShowCursor();

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.EnablePostProcessStateInput();

            playerController.SetPostProcessState(true);
            interfaceController.SetPostProcessState(true);

            controller = PostProcessController.Instance;

            if (controller == null)
            {
                controller = manager.gameObject
                    .GetComponent<PostProcessController>();
            }

            if (controller == null)
            {
                controller = manager.gameObject
                    .AddComponent<PostProcessController>();
            }

            controller.Begin(this);
        }

        public override void OnExit()
        {
            controller?.End();
            controller = null;

            GameStateManager manager = GameStateManager.Instance;

            interfaceController.SetPostProcessState(false);
            playerController.SetPostProcessState(false);
            manager.InputReader.DisableAllInput();

            HideCursor();
        }

        public void Cancel()
        {
            GameStateManager.Instance.ChangeState(
                ReturnState ?? new GameStateFreeWalk());
        }
    }
}
