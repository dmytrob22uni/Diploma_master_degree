using System;
using UnityEngine;
using Coursework_Master_Degree.Game.Logic.Interface.Bind;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items.Power;

namespace Coursework_Master_Degree.Game.Controller
{
    /// <summary>
    /// Coordinates wall switch connection targeting. Printer binding remains
    /// in DeviceController; this controller owns only switch/lamp selection,
    /// validation, and the switch-specific bind panel.
    /// </summary>
    public class SwitchConnectController : MonoBehaviour
    {
        [Header("References")]
        public PlayerController PlayerController;
        public SwitchBindTargeting BindTargeting;

        /// <summary>
        /// Raised when a connect or disconnect selection finishes so the
        /// active GameStateSwitchConnect can return to its previous state.
        /// </summary>
        public event Action SwitchConnectCompleted;

        private WallSwitch sourceSwitch;
        private SwitchConnectMode mode;
        private bool modeActive;

        private void Awake()
        {
            if (PlayerController == null && GameStateManager.Instance != null)
            {
                PlayerController = GameStateManager.Instance.PlayerController;
            }

            if (BindTargeting == null)
            {
                BindTargeting = GetComponent<SwitchBindTargeting>();
            }

            if (BindTargeting == null)
            {
                BindTargeting = gameObject.AddComponent<SwitchBindTargeting>();
            }
        }

        private void OnDisable()
        {
            if (modeActive)
            {
                ExitSwitchConnectMode();
            }
        }

        private void Update()
        {
            if (!modeActive)
            {
                return;
            }

            if (sourceSwitch == null)
            {
                CompleteSwitchConnectMode();
                return;
            }

            BindPanel panel = GetPanel();

            if (panel != null)
            {
                panel.SetTargetName(BindTargeting != null
                    ? BindTargeting.HoveredLamp?.DisplayName
                    : null);
            }
        }

        public void EnterSwitchConnectMode(
            WallSwitch wallSwitch,
            SwitchConnectMode connectMode)
        {
            if (wallSwitch == null)
            {
                SwitchConnectCompleted?.Invoke();
                return;
            }

            if (modeActive)
            {
                ExitSwitchConnectMode();
            }

            sourceSwitch = wallSwitch;
            mode = connectMode;
            modeActive = true;

            if (PlayerController != null)
            {
                PlayerController.SetDeviceBindState(true);
            }

            GameStateManager manager = GameStateManager.Instance;

            if (manager != null)
            {
                if (mode == SwitchConnectMode.Connect)
                {
                    manager.InputReader.OnConnectSwitchEvent +=
                        HandleSwitchSelection;
                }
                else
                {
                    manager.InputReader.OnDisconnectSwitchEvent +=
                        HandleSwitchSelection;
                }
            }

            if (BindTargeting != null)
            {
                BindTargeting.Begin(wallSwitch, mode);
            }

            SetInterfaceState(true);

            BindPanel panel = GetPanel();

            if (panel != null)
            {
                panel.Show(
                    mode == SwitchConnectMode.Connect
                        ? "Switch connection"
                        : "Switch disconnection",
                    mode == SwitchConnectMode.Connect
                        ? "Connect"
                        : "Disconnect");
            }
        }

        public void ExitSwitchConnectMode()
        {
            if (!modeActive)
            {
                return;
            }

            modeActive = false;

            GameStateManager manager = GameStateManager.Instance;

            if (manager != null)
            {
                manager.InputReader.OnConnectSwitchEvent -=
                    HandleSwitchSelection;
                manager.InputReader.OnDisconnectSwitchEvent -=
                    HandleSwitchSelection;
            }

            if (BindTargeting != null)
            {
                BindTargeting.End();
            }

            BindPanel panel = GetPanel();

            if (panel != null)
            {
                panel.Hide();
            }

            sourceSwitch = null;
            SetInterfaceState(false);

            if (PlayerController != null)
            {
                PlayerController.SetDeviceBindState(false);
            }
        }

        private void HandleSwitchSelection()
        {
            if (!modeActive || sourceSwitch == null)
            {
                return;
            }

            LightFixture target = BindTargeting != null
                ? BindTargeting.HoveredLamp
                : null;

            // Aiming at empty space is silent; only wrong targets explain
            // themselves.
            if (target == null)
            {
                return;
            }

            if (mode == SwitchConnectMode.Connect)
            {
                if (!sourceSwitch.TryConnectLamp(target, out string error))
                {
                    ShowError(error);
                    return;
                }
            }
            else
            {
                if (target.BoundSwitch != sourceSwitch)
                {
                    ShowError("Not connected to this switch.");
                    return;
                }

                if (!sourceSwitch.TryDisconnectLamp(target))
                {
                    ShowError("This lamp could not be disconnected.");
                    return;
                }
            }

            CompleteSwitchConnectMode();
        }

        private void CompleteSwitchConnectMode()
        {
            ExitSwitchConnectMode();
            SwitchConnectCompleted?.Invoke();
        }

        private void ShowError(string message)
        {
            BindPanel panel = GetPanel();

            if (panel != null)
            {
                panel.ShowReason(message);
            }
        }

        private BindPanel GetPanel()
        {
            GameStateManager manager = GameStateManager.Instance;

            return manager != null && manager.InterfaceController != null
                ? manager.InterfaceController.SwitchConnectPanel
                : null;
        }

        private void SetInterfaceState(bool enable)
        {
            GameStateManager manager = GameStateManager.Instance;

            if (manager != null && manager.InterfaceController != null)
            {
                manager.InterfaceController.SetSwitchConnectState(enable);
            }
        }
    }
}
