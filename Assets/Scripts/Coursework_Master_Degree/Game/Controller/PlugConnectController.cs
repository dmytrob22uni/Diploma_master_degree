using System;
using UnityEngine;
using Coursework_Master_Degree.Game.Logic.Interface.PlugConnect;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.Items.Ghosts;
using Coursework_Master_Degree.Items.Power;

namespace Coursework_Master_Degree.Game.Controller
{
    /// <summary>
    /// Coordinates outlet targeting for a carried power plug. It mirrors the
    /// wall-switch controller: the game state owns the mode, this controller
    /// owns validation, the ghost preview and the plug-connect panel.
    /// </summary>
    public class PlugConnectController : MonoBehaviour
    {
        [Header("References")]
        public PlayerController PlayerController;
        public PlugBindTargeting BindTargeting;

        public event Action PlugConnectCompleted;

        private PowerPlug sourcePlug;
        private PlugConnectMode mode;
        private bool modeActive;

        private ItemFreePartDataHolder sourceFreePart;
        private ItemFreePartGhostPlacementDataHolder placementGhost;
        private PowerSocket ghostSocket;

        private void Awake()
        {
            if (PlayerController == null && GameStateManager.Instance != null)
            {
                PlayerController = GameStateManager.Instance.PlayerController;
            }

            if (BindTargeting == null)
            {
                BindTargeting = GetComponent<PlugBindTargeting>();
            }

            if (BindTargeting == null)
            {
                BindTargeting = gameObject.AddComponent<PlugBindTargeting>();
            }
        }

        private void OnDisable()
        {
            if (modeActive)
            {
                ExitPlugConnectMode();
            }
        }

        private void Update()
        {
            if (!modeActive)
            {
                return;
            }

            if (sourcePlug == null)
            {
                CompletePlugConnectMode();
                return;
            }

            PowerSocket target = BindTargeting != null
                ? BindTargeting.HoveredSocket
                : null;

            PlugConnectPanel panel = GetPanel();

            if (panel != null)
            {
                panel.SetTarget(target);
            }

            UpdateGhost(target);
        }

        public void EnterPlugConnectMode(
            PowerPlug plug,
            PlugConnectMode connectMode)
        {
            if (plug == null)
            {
                PlugConnectCompleted?.Invoke();
                return;
            }

            if (modeActive)
            {
                ExitPlugConnectMode();
            }

            sourcePlug = plug;
            mode = connectMode;
            modeActive = true;

            if (PlayerController != null)
            {
                PlayerController.SetPlugConnectState(true);
            }

            GameStateManager manager = GameStateManager.Instance;

            if (manager != null)
            {
                if (mode == PlugConnectMode.Connect)
                {
                    manager.InputReader.OnConnectPlugEvent +=
                        HandlePlugSelection;
                }
                else
                {
                    manager.InputReader.OnDisconnectPlugEvent +=
                        HandlePlugSelection;
                }
            }

            if (BindTargeting != null)
            {
                BindTargeting.Begin(plug, mode);
            }

            SetInterfaceState(true);

            PlugConnectPanel panel = GetPanel();

            if (panel != null)
            {
                panel.Show(mode);
            }

            EnsureCarriedPlugGhost();
            UpdateGhost(BindTargeting != null
                ? BindTargeting.HoveredSocket
                : null);
        }

        public void ExitPlugConnectMode()
        {
            if (!modeActive)
            {
                return;
            }

            modeActive = false;

            GameStateManager manager = GameStateManager.Instance;

            if (manager != null)
            {
                manager.InputReader.OnConnectPlugEvent -=
                    HandlePlugSelection;
                manager.InputReader.OnDisconnectPlugEvent -=
                    HandlePlugSelection;
            }

            if (BindTargeting != null)
            {
                BindTargeting.End();
            }

            HideGhost();

            PlugConnectPanel panel = GetPanel();

            if (panel != null)
            {
                panel.Hide();
            }

            sourcePlug = null;
            sourceFreePart = null;
            placementGhost = null;
            ghostSocket = null;
            SetInterfaceState(false);

            if (PlayerController != null)
            {
                PlayerController.SetPlugConnectState(false);
            }
        }

        private void HandlePlugSelection()
        {
            if (!modeActive || sourcePlug == null)
            {
                return;
            }

            PowerSocket target = BindTargeting != null
                ? BindTargeting.HoveredSocket
                : null;

            // Aiming at empty space is silent; only a selected outlet can
            // explain why the connection failed.
            if (target == null)
            {
                return;
            }

            if (mode == PlugConnectMode.Connect)
            {
                if (!sourcePlug.TryConnectTo(target, out string error))
                {
                    ShowError(error);
                    return;
                }
            }
            else
            {
                if (target.ConnectedPlug != sourcePlug)
                {
                    ShowError("This plug is not connected here.");
                    return;
                }

                if (!sourcePlug.TryDisconnect(out string disconnectReason))
                {
                    ShowError(disconnectReason);
                    return;
                }
            }

            CompletePlugConnectMode();
        }

        private void CompletePlugConnectMode()
        {
            ExitPlugConnectMode();
            PlugConnectCompleted?.Invoke();
        }

        private void EnsureCarriedPlugGhost()
        {
            placementGhost = null;

            if (mode != PlugConnectMode.Connect || sourcePlug == null)
            {
                return;
            }

            sourceFreePart =
                sourcePlug.GetComponent<ItemFreePartDataHolder>();

            if (sourceFreePart == null)
            {
                return;
            }

            if (!sourceFreePart.TryGetGhostInstance(
                    out placementGhost) ||
                placementGhost == null)
            {
                placementGhost =
                    GameStateManager.Instance.ItemInstancer
                    .InstantiateItemFreePartGhost(
                        sourceFreePart,
                        sourcePlug.transform.position,
                        sourcePlug.transform.rotation);
            }

            placementGhost.gameObject.SetActive(false);
        }

        private void UpdateGhost(PowerSocket target)
        {
            if (mode != PlugConnectMode.Connect ||
                sourcePlug == null ||
                placementGhost == null)
            {
                HideGhost();
                return;
            }

            if (target == null ||
                target.CanAccept(sourcePlug, out _) != null)
            {
                HideGhost();
                return;
            }

            if (ghostSocket != target)
            {
                ghostSocket = target;

                GameStateManager.Instance.ItemInstancer
                    .SnapItemFreePartGhostToAnchor(
                        placementGhost,
                        target.transform);
            }

            placementGhost.gameObject.SetActive(true);
        }

        private void HideGhost()
        {
            ghostSocket = null;

            if (placementGhost != null)
            {
                placementGhost.gameObject.SetActive(false);
            }
        }

        private void ShowError(string message)
        {
            PlugConnectPanel panel = GetPanel();

            if (panel != null)
            {
                panel.ShowReason(message);
            }
        }

        private PlugConnectPanel GetPanel()
        {
            GameStateManager manager = GameStateManager.Instance;

            return manager != null && manager.InterfaceController != null
                ? manager.InterfaceController.PlugConnectPanel
                : null;
        }

        private void SetInterfaceState(bool enable)
        {
            GameStateManager manager = GameStateManager.Instance;

            if (manager != null && manager.InterfaceController != null)
            {
                manager.InterfaceController.SetPlugConnectState(enable);
            }
        }
    }
}
