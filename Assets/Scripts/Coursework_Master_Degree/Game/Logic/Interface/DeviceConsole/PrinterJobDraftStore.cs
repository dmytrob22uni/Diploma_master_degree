using System.Collections.Generic;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.FFF.Jobs;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;

namespace Coursework_Master_Degree.Game.Logic.Interface.DeviceConsole
{
    /// <summary>
    /// Per-printer console drafts. Each printer keeps its selected object,
    /// spool and per-object job settings; switching printers or objects in the
    /// console restores the matching draft instead of resetting it.
    /// </summary>
    internal sealed class PrinterJobDraftStore
    {
        internal sealed class ObjectDraft
        {
            public PrintSettings Settings = PrintSettings.Default;
            public PrintPlacement Placement;

            public ObjectDraft(
                ObjectToPrintMetaSO meta,
                PrinterPrintProfileSO profile)
            {
                if (meta != null &&
                    profile != null &&
                    profile.TryGetSupportsRequired(meta, out bool required) &&
                    required)
                {
                    Settings.Supports = SupportsMode.Auto;
                }
            }
        }

        internal sealed class PrinterDraft
        {
            public int SelectedIndex;
            public string SpoolSlotId;
            public bool SpoolInitialized;

            private readonly PrinterPrintProfileSO profile;

            private readonly Dictionary<ObjectToPrintMetaSO, ObjectDraft> objects =
                new Dictionary<ObjectToPrintMetaSO, ObjectDraft>();

            public PrinterDraft(PrinterPrintProfileSO profile)
            {
                this.profile = profile;
            }

            public void Clear()
            {
                SelectedIndex = 0;
                SpoolSlotId = null;
                SpoolInitialized = false;
                objects.Clear();
            }

            public ObjectDraft GetObject(ObjectToPrintMetaSO meta)
            {
                if (meta == null)
                {
                    return null;
                }

                if (!objects.TryGetValue(meta, out ObjectDraft draft))
                {
                    draft = new ObjectDraft(meta, profile);
                    objects.Add(meta, draft);
                }

                return draft;
            }
        }

        private readonly Dictionary<Printer, PrinterDraft> printers =
            new Dictionary<Printer, PrinterDraft>();

        public PrinterDraft Fallback { get; } = new PrinterDraft(null);

        public PrinterDraft For(Printer printer)
        {
            if (printer == null)
            {
                return Fallback;
            }

            if (!printers.TryGetValue(printer, out PrinterDraft draft))
            {
                draft = new PrinterDraft(printer.PrintProfile);
                printers.Add(printer, draft);
            }

            return draft;
        }

        public void Clear()
        {
            printers.Clear();
            Fallback.Clear();
        }
    }
}
