using Coursework_Master_Degree.Game.Logic.Interface.Bind;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items.Power;

namespace Coursework_Master_Degree.Game.Logic.Interface.PlugConnect
{
    /// <summary>
    /// Plug-specific presentation for the authored plug_connect_canvas. The
    /// shared bind panel owns visibility, reasons and hover text.
    /// </summary>
    public class PlugConnectPanel : BindPanel
    {
        public void Show(PlugConnectMode mode)
        {
            base.Show(
                mode == PlugConnectMode.Connect
                    ? "Plug connection"
                    : "Plug disconnection",
                mode == PlugConnectMode.Connect
                    ? "Connect"
                    : "Disconnect");
        }

        public void SetTarget(PowerSocket socket)
        {
            SetTargetName(socket != null
                ? socket.ResolveDisplayName()
                : null);
        }
    }
}
