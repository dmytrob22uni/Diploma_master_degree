using UnityEngine;
using Coursework_Master_Degree.Items.FFF.Jobs;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Serialized reference holder for a printer's generated print profile.
    /// Kept as a separate component so adding print data to existing printer
    /// prefabs does not depend on re-serializing the large Printer component.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PrinterPrintProfileHolder : MonoBehaviour
    {
        [Tooltip(
            "Generated print estimate profile for this printer model. " +
            "Re-bake it with Tools/Manufacturing/Print Estimate Baker.")]
        public PrinterPrintProfileSO Profile;
    }
}
