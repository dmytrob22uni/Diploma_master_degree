namespace Coursework_Master_Degree.Items.FFF.Jobs
{
    /// <summary>
    /// Infill options offered by the console. The pattern and density are
    /// baked into the per-printer estimate matrix; runtime never computes an
    /// infill material or time factor.
    /// </summary>
    public enum InfillPattern
    {
        None = 0,
        Grid = 1,
        Gyroid = 2
    }

    public static class InfillSettings
    {
        public static string Label(InfillPattern pattern)
        {
            switch (pattern)
            {
                case InfillPattern.None:
                    return "None";
                case InfillPattern.Gyroid:
                    return "Gyroid";
                default:
                    return "Grid";
            }
        }
    }
}
