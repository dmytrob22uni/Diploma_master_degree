using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.ObjectsToPrint;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;

namespace Coursework_Master_Degree.Items.FFF.PostProcess
{
    public enum PostProcessToolKind
    {
        None,
        Sanding,
        SupportCutting,
    }

    /// <summary>
    /// Shared rules for the two post-process tool families. Sanding paper and
    /// the sanding tool deliberately use the same branch because only their
    /// visual shell differs.
    /// </summary>
    public static class PostProcessToolUtility
    {
        public static PostProcessToolKind GetKind(ItemDataHolder item)
        {
            if (item == null ||
                item.ItemMetaData == null ||
                item.ItemMetaData.ItemTypes == null)
            {
                return PostProcessToolKind.None;
            }

            foreach (ItemType type in item.ItemMetaData.ItemTypes)
            {
                switch (type)
                {
                    case ItemType.SandingPaper:
                    case ItemType.SandingTool:
                        return PostProcessToolKind.Sanding;
                    case ItemType.SupportCuttingTool:
                        return PostProcessToolKind.SupportCutting;
                }
            }

            // Older tool metadata only stores the broad [FFF, Tool] tags.
            // Fall back to the stable item id so existing assets keep working.
            return item.ItemMetaData.Id switch
            {
                "item_sanding_paper" => PostProcessToolKind.Sanding,
                "item_sanding_tool" => PostProcessToolKind.Sanding,
                "item_support_cutting_tool" => PostProcessToolKind.SupportCutting,
                _ => PostProcessToolKind.None,
            };
        }

        public static bool IsSandingPaper(ItemDataHolder item)
        {
            if (item == null ||
                item.ItemMetaData == null ||
                item.ItemMetaData.ItemTypes == null)
            {
                return false;
            }

            foreach (ItemType type in item.ItemMetaData.ItemTypes)
            {
                if (type == ItemType.SandingPaper)
                {
                    return true;
                }
            }

            return item.ItemMetaData.Id == "item_sanding_paper";
        }

        public static bool CanProcess(
            PostProcessToolKind kind,
            PrintedObjectDataHolder printedObject)
        {
            if (kind == PostProcessToolKind.None ||
                printedObject == null ||
                !printedObject.IsFinalized ||
                printedObject.IsPartial)
            {
                return false;
            }

            return kind switch
            {
                PostProcessToolKind.Sanding =>
                    printedObject.RemainingSupportCount <= 0,
                PostProcessToolKind.SupportCutting =>
                    printedObject.RemainingSupportCount > 0,
                _ => false,
            };
        }

        public static string GetDisplayName(PrintedObjectDataHolder printedObject)
        {
            if (printedObject == null)
            {
                return string.Empty;
            }

            ObjectToPrintDataHolder objectToPrint =
                printedObject.GetComponent<ObjectToPrintDataHolder>();

            if (objectToPrint != null &&
                objectToPrint.ObjectToPrintMetaData != null)
            {
                return objectToPrint.ObjectToPrintMetaData.Name;
            }

            return printedObject.name;
        }
    }
}
