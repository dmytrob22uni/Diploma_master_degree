namespace Coursework_Master_Degree.Items.Contracts
{
    /// <summary>
    /// Marker for interactables whose single-action hint can change while the
    /// player keeps looking at them (power state, busy state, etc.). The
    /// hover controller refreshes the hint instead of caching the first one.
    /// </summary>
    public interface IRefreshableInteraction
    {
    }
}
