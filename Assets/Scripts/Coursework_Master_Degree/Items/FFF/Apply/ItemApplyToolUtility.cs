using UnityEngine;
using Coursework_Master_Degree.Items.Wear;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;

namespace Coursework_Master_Degree.Items.FFF.Apply
{
    public enum ItemApplyKind
    {
        None,
        AdhesiveSpray,
        CleaningSpray,
        Rag,
        SeparatorBlade,
    }

    /// <summary>
    /// Resolved interaction target for a consumable/tool applied directly to
    /// the print plate or to the print currently stuck to it. A target is kept
    /// even when it is blocked so the placement hint can explain why.
    /// </summary>
    public readonly struct ItemApplyTarget
    {
        public ItemApplyTarget(
            ItemApplyKind kind,
            Printer printer,
            PrintedObjectDataHolder printedObject,
            PrintPlateTreatmentState plateTreatment,
            string actionLabel,
            string blockReason,
            float progress01,
            int completedPointCount,
            int totalPointCount)
        {
            Kind = kind;
            Printer = printer;
            PrintedObject = printedObject;
            PlateTreatment = plateTreatment;
            ActionLabel = actionLabel;
            BlockReason = blockReason;
            Progress01 = Mathf.Clamp01(progress01);
            CompletedPointCount = Mathf.Max(0, completedPointCount);
            TotalPointCount = Mathf.Max(0, totalPointCount);
        }

        public ItemApplyKind Kind { get; }
        public Printer Printer { get; }
        public PrintedObjectDataHolder PrintedObject { get; }
        public PrintPlateTreatmentState PlateTreatment { get; }
        public string ActionLabel { get; }
        public string BlockReason { get; }
        public float Progress01 { get; }
        public int CompletedPointCount { get; }
        public int TotalPointCount { get; }

        public bool IsAllowed => string.IsNullOrEmpty(BlockReason);

        public string BuildProgressText()
        {
            return $"{Mathf.RoundToInt(Progress01 * 100.0f)} %";
        }

        public string BuildApplyLabel()
        {
            // Keep the action label short and stable; the hover line carries
            // any block reason so the "Apply" text never changes size.
            return "Apply";
        }
    }

    /// <summary>
    /// Shared tool classification and target rules for the consumables which
    /// act on the print plate. Keeping the rules here means the placement hint,
    /// the apply state and the printer job validation all agree.
    /// </summary>
    public static class ItemApplyToolUtility
    {
        public static ItemApplyKind GetKind(ItemDataHolder item)
        {
            if (item == null ||
                item.ItemMetaData == null ||
                item.ItemMetaData.ItemTypes == null)
            {
                return ItemApplyKind.None;
            }

            foreach (ItemType type in item.ItemMetaData.ItemTypes)
            {
                switch (type)
                {
                    case ItemType.AdhesiveSpray:
                        return ItemApplyKind.AdhesiveSpray;
                    case ItemType.CleaningSpray:
                        return ItemApplyKind.CleaningSpray;
                    case ItemType.Rag:
                        return ItemApplyKind.Rag;
                    case ItemType.SeparatorBlade:
                        return ItemApplyKind.SeparatorBlade;
                }
            }

            // Older metadata only carries the broad [FFF, Consumable/Tool]
            // tags. Keep those assets working through their stable ids.
            return item.ItemMetaData.Id switch
            {
                "item_adhesive_spray" => ItemApplyKind.AdhesiveSpray,
                "item_cleaning_spray" => ItemApplyKind.CleaningSpray,
                "item_rag" => ItemApplyKind.Rag,
                "item_separator_blade" => ItemApplyKind.SeparatorBlade,
                _ => ItemApplyKind.None,
            };
        }

        public static string GetActionLabel(ItemApplyKind kind)
        {
            return kind switch
            {
                ItemApplyKind.AdhesiveSpray => "Apply adhesive spray",
                ItemApplyKind.CleaningSpray => "Apply cleaning spray",
                ItemApplyKind.Rag => "Wipe print plate",
                ItemApplyKind.SeparatorBlade => "Unstick print",
                _ => string.Empty,
            };
        }

        public static bool TryCreateTarget(
            ItemDataHolder tool,
            Collider hoveredCollider,
            Vector3 hoverPoint,
            out ItemApplyTarget target)
        {
            target = default;

            ItemApplyKind kind = GetKind(tool);

            if (kind == ItemApplyKind.None)
            {
                return false;
            }

            bool isWornOut = IsToolWornOut(tool);

            if (kind == ItemApplyKind.SeparatorBlade)
            {
                return TryCreateSeparatorTarget(
                    kind,
                    hoveredCollider,
                    isWornOut,
                    out target);
            }

            return TryCreatePlateTarget(
                tool,
                kind,
                hoveredCollider,
                hoverPoint,
                isWornOut,
                out target);
        }

        public static string GetPlateBlockReason(
            ItemApplyKind kind,
            Printer printer,
            PrintPlateTreatmentState plate,
            PrintedObjectDataHolder printedObject)
        {
            if (plate == null)
            {
                return "no plate";
            }

            if (printer != null)
            {
                if (printer.PrintPlateLocation == null ||
                    !printer.PrintPlateLocation.IsOccupied ||
                    printer.PrintPlateLocation.InstalledPart == null)
                {
                    return "no plate";
                }

                if (printer.IsBusy)
                {
                    return "printer busy";
                }

                if (printedObject != null)
                {
                    return "remove print";
                }
            }

            return GetTreatmentBlockReason(kind, plate);
        }

        public static string GetTreatmentBlockReason(
            ItemApplyKind kind,
            PrintPlateTreatmentState plate)
        {
            if (plate == null)
            {
                return "no plate";
            }

            switch (kind)
            {
                case ItemApplyKind.AdhesiveSpray:
                    if (plate.AdhesiveUsedForPrint)
                    {
                        return plate.IsCleaningComplete
                            ? "rag first"
                            : "clean old coat";
                    }

                    if (plate.IsRagInProgress)
                    {
                        return "finish rag";
                    }

                    if (plate.HasCleaning)
                    {
                        return plate.IsCleaningComplete
                            ? "rag first"
                            : "clean first";
                    }

                    if (plate.IsAdhesiveComplete)
                    {
                        return "already coated";
                    }

                    return null;

                case ItemApplyKind.CleaningSpray:
                    if (plate.IsRagInProgress)
                    {
                        return "finish rag";
                    }

                    if (!plate.HasAdhesive && !plate.HasCleaning)
                    {
                        return "already clean";
                    }

                    if (plate.IsCleaningComplete)
                    {
                        return "rag first";
                    }

                    return null;

                case ItemApplyKind.Rag:
                    if (plate.IsClean)
                    {
                        return "already clean";
                    }

                    if (!plate.IsCleaningComplete &&
                        !plate.IsRagInProgress)
                    {
                        return "apply cleaner";
                    }

                    if (plate.IsRagComplete)
                    {
                        return "already clean";
                    }

                    return null;

                default:
                    return "not applicable";
            }
        }

        private static bool TryCreatePlateTarget(
            ItemDataHolder tool,
            ItemApplyKind kind,
            Collider hoveredCollider,
            Vector3 hoverPoint,
            bool isWornOut,
            out ItemApplyTarget target)
        {
            target = default;

            if (hoveredCollider == null)
            {
                return false;
            }

            PrintPlateTreatmentState hoveredPlate =
                hoveredCollider.GetComponentInParent<
                    PrintPlateTreatmentState>();
            Printer printer = Printer.FindFor(
                hoveredCollider.gameObject);
            bool isInstalledPlate = printer != null &&
                printer.PrintPlateLocation != null &&
                printer.PrintPlateLocation.InstalledPart != null &&
                (hoveredPlate == null ||
                 printer.PrintPlateLocation.InstalledPart ==
                    hoveredPlate.gameObject);

            PrintedObjectDataHolder printedObject = null;
            PrintPlateTreatmentState plate;

            if (isInstalledPlate)
            {
                printedObject = printer.GetBedPrintedObject();
                bool isOverPlate = IsPointOverPlate(printer, hoverPoint);

                // Hovering the stuck print is also a valid place to explain
                // why the plate cannot be treated yet.
                if (printedObject == null && !isOverPlate)
                {
                    return false;
                }

                plate = printer.GetOrCreatePlateTreatmentState();

                if (plate == null)
                {
                    return false;
                }
            }
            else if (hoveredPlate != null)
            {
                // A removed plate keeps its treatment state and can be
                // cleaned or recoated wherever it was placed.
                printer = null;
                plate = hoveredPlate;
            }
            else
            {
                return false;
            }

            string blockReason = GetPlateBlockReason(
                kind,
                printer,
                plate,
                printedObject);

            if (string.IsNullOrEmpty(blockReason) && isWornOut)
            {
                blockReason = "worn out";
            }

            float progress = kind switch
            {
                ItemApplyKind.AdhesiveSpray => plate.AdhesiveProgress01,
                ItemApplyKind.CleaningSpray => plate.CleaningProgress01,
                ItemApplyKind.Rag => plate.RagProgress01,
                _ => 0.0f,
            };

            target = new ItemApplyTarget(
                kind,
                printer,
                printedObject,
                plate,
                GetActionLabel(kind),
                blockReason,
                progress,
                0,
                0);

            return true;
        }

        private static bool TryCreateSeparatorTarget(
            ItemApplyKind kind,
            Collider hoveredCollider,
            bool isWornOut,
            out ItemApplyTarget target)
        {
            target = default;

            PrintedObjectDataHolder printedObject = hoveredCollider != null
                ? hoveredCollider.GetComponentInParent<PrintedObjectDataHolder>()
                : null;

            // Hovering the plate itself is also a valid entry point while a
            // stuck print is on it, so the apply hint does not disappear when
            // the pointer leaves the print's own colliders.
            if (printedObject == null &&
                hoveredCollider != null &&
                hoveredCollider.GetComponentInParent<
                    PrintPlateTreatmentState>() != null)
            {
                Printer platePrinter = Printer.FindFor(
                    hoveredCollider.gameObject);
                printedObject = platePrinter != null
                    ? platePrinter.GetBedPrintedObject()
                    : null;
            }

            if (printedObject == null ||
                !printedObject.IsFinalizedOnPrintBed ||
                !printedObject.RequiresSeparator ||
                printedObject.IsUnstuck)
            {
                return false;
            }

            string blockReason = isWornOut ? "worn out" : null;

            target = new ItemApplyTarget(
                kind,
                printedObject.Printer,
                printedObject,
                null,
                GetActionLabel(kind),
                blockReason,
                printedObject.UnstickProgress01,
                printedObject.UnstuckPointCount,
                printedObject.UnstickPointCount);

            return true;
        }

        private static bool IsToolWornOut(ItemDataHolder tool)
        {
            ItemWearState wear = tool != null
                ? tool.GetComponentInChildren<ItemWearState>(true)
                : null;

            return wear != null && wear.IsWornOut;
        }

        private static bool IsPointOverPlate(
            Printer printer,
            Vector3 worldPoint)
        {
            PrintBedAnchor anchor = printer != null
                ? printer.ResolvedBedAnchor
                : null;

            if (anchor == null)
            {
                return false;
            }

            Vector3 local = anchor.transform.InverseTransformPoint(worldPoint);
            float halfWidth = anchor.PlateSize.x * 0.5f + 0.01f;
            float halfDepth = anchor.PlateSize.y * 0.5f + 0.01f;
            float surfaceY = anchor.SurfaceOffset;

            return Mathf.Abs(local.x) <= halfWidth &&
                Mathf.Abs(local.z) <= halfDepth &&
                Mathf.Abs(local.y - surfaceY) <= 0.05f;
        }
    }
}
