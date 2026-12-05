using Coursework_Master_Degree.Game.Controller;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.FFF.Apply;

namespace Coursework_Master_Degree.Game.StateMachine.State
{
    /// <summary>
    /// Close-up interaction for consumables applied directly to the print
    /// plate or to the print stuck to it: adhesive spray, cleaning spray, rag
    /// and separator blade. The carried item is restored to its placement
    /// state on exit, so a partial treatment can be resumed later.
    /// </summary>
    public class GameStateItemApply : GameState
    {
        public ItemDataHolder Tool { get; }
        public Printer Printer { get; }
        public PrintedObjectDataHolder PrintedObject { get; }
        public PrintPlateTreatmentState PlateTreatment { get; }
        public GameState ReturnState { get; }

        private readonly PlayerController playerController;
        private readonly InterfaceController interfaceController;
        private ItemApplyController controller;

        public GameStateItemApply(
            ItemDataHolder tool,
            Printer printer,
            PrintedObjectDataHolder printedObject = null,
            PrintPlateTreatmentState plateTreatment = null,
            GameState returnState = null)
        {
            Tool = tool;
            Printer = printer;
            PrintedObject = printedObject;
            PlateTreatment = plateTreatment;
            ReturnState = returnState;

            GameStateManager manager = GameStateManager.Instance;
            playerController = manager.PlayerController;
            interfaceController = manager.InterfaceController;
        }

        public override void OnEnter()
        {
            ShowCursor();

            GameStateManager manager = GameStateManager.Instance;
            manager.InputReader.EnableItemApplyStateInput();

            playerController.SetItemApplyState(true);
            interfaceController.SetItemApplyState(true);

            controller = ItemApplyController.Instance;

            if (controller == null)
            {
                controller = manager.gameObject
                    .GetComponent<ItemApplyController>();
            }

            if (controller == null)
            {
                controller = manager.gameObject
                    .AddComponent<ItemApplyController>();
            }

            controller.Begin(this);
        }

        public override void OnExit()
        {
            controller?.End();
            controller = null;

            GameStateManager manager = GameStateManager.Instance;

            interfaceController.SetItemApplyState(false);
            playerController.SetItemApplyState(false);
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
