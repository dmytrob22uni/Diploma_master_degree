namespace Coursework_Master_Degree.Items.Power
{
    public enum PowerConnectMode
    {
        Connect,
        Disconnect
    }

    public enum PowerPlugKind
    {
        WallPlug,
        BatteryPlug
    }

    /// <summary>
    /// Direction of a physical connection. A consumer plug draws power from
    /// the socket it is inserted into, while the battery closet plug feeds
    /// power into its adapter socket.
    /// </summary>
    public enum PowerPlugFlow
    {
        DrawFromSocket,
        FeedSocket
    }

    public enum PowerSocketKind
    {
        Outlet,
        BatteryAdapter
    }

    public enum PowerSurfaceMount
    {
        Any,
        HorizontalOnly,
        WallOnly
    }

    public enum PowerTargetHighlightState
    {
        Hidden,
        Connectable,
        ConnectedToThis,
        ConnectedToOther,
        Occupied,
        Incompatible,
        SelectedForDisconnect
    }
}
