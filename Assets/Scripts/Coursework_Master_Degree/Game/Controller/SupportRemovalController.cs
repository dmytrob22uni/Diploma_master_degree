using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Game.Controller
{
    /// <summary>
    /// Runs the post-process support removal mode: it scopes the support hover
    /// to one finalized print and removes the hovered column on the processing
    /// input. Kept as a controller so the state only owns transitions and the
    /// player controller keeps owning movement and hover toggles.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SupportRemovalController : MonoBehaviour
    {
        public static SupportRemovalController Instance { get; private set; }

        private PrintedObjectDataHolder target;
        private PlayerController playerController;
        private bool isActive;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            End();

            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void Begin(
            PrintedObjectDataHolder printedObject,
            PlayerController player)
        {
            End();

            target = printedObject;
            playerController = player;

            if (target == null || playerController == null)
            {
                target = null;
                playerController = null;
                return;
            }

            isActive = true;

            GameStateManager manager = GameStateManager.Instance;

            if (manager != null)
            {
                manager.InputReader.OnInitiateProcessingEvent +=
                    HandleInitiateProcessing;
            }

            playerController.SupportHoverCut?.SetTarget(target);
        }

        public void End()
        {
            if (!isActive)
            {
                return;
            }

            isActive = false;

            GameStateManager manager = GameStateManager.Instance;

            if (manager != null)
            {
                manager.InputReader.OnInitiateProcessingEvent -=
                    HandleInitiateProcessing;
            }

            playerController?.SupportHoverCut?.SetTarget(null);

            target = null;
            playerController = null;
        }

        private void HandleInitiateProcessing(bool isPressed)
        {
            if (!isActive || !isPressed)
            {
                return;
            }

            playerController?.SupportHoverCut?.TryRemoveHoveredSupport();
        }
    }
}
