using Coursework_Master_Degree.Game.Logic.Interface.Bind;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items.Power;

namespace Coursework_Master_Degree.Game.Logic.Interface.SwitchConnect
{
    /// <summary>
    /// Switch-specific presentation for the authored switch_connect_canvas.
    /// The shared bind panel owns visibility and text updates; this component
    /// supplies switch modes and lamp target names instead of printer ones.
    /// </summary>
    public class SwitchConnectPanel : BindPanel
    {
        public void Show(SwitchConnectMode mode)
        {
            base.Show(
                mode == SwitchConnectMode.Connect
                    ? "Switch connection"
                    : "Switch disconnection",
                mode == SwitchConnectMode.Connect
                    ? "Connect"
                    : "Disconnect");
        }

        public void SetTarget(LightFixture lamp)
        {
            SetTargetName(lamp != null ? lamp.DisplayName : null);
        }
    }
}
