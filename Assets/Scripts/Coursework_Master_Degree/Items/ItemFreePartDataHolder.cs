using System;
using UnityEngine;
using NaughtyAttributes;
using Coursework_Master_Degree.Items.Contracts;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.Ghosts;
using Coursework_Master_Degree.Items.Surface;

namespace Coursework_Master_Degree.Items
{
    public class ItemFreePartDataHolder : MonoBehaviour, ISurfacePlaceable
    {
        // naughty attributes enableif / disableif states
        private bool NotEnabled => false;
        private bool Enabled => true;

        public string Name;

        public GameObject ItemFreePartGhostPlacementPrefab;

        /// <summary>
        /// A free part installed under an enclosure is a fixed enclosure part,
        /// not a loose item. The adapter is the combined free/wearable case:
        /// it remains installed until removed through the parts flow.
        /// </summary>
        public bool IsFreePartActive
        {
            get
            {
                if (!enabled)
                {
                    return false;
                }

                if (!TryGetComponent(out ItemDataHolder item) ||
                    !item.IsInstalled)
                {
                    return true;
                }

                return GetComponentInParent<PrinterEnclosure>(true) == null;
            }
        }

        [EnableIf("NotEnabled")]
        [Tooltip("Set via script")]
        public ItemFreePartGhostPlacementDataHolder ItemFreePartGhostPlacementInstance;

        [EnableIf("NotEnabled")]
        [Tooltip("Set via script")]
        public bool IsPlaced;
        [EnableIf("NotEnabled")]
        [ShowIf("IsPlaced")]
        [Tooltip("Set via script")]
        public ItemSurfaceDataHolder ParentSurfaceDataHolder;

        bool ISurfacePlaceable.IsPlaced => IsPlaced;
        ItemSurfaceDataHolder ISurfacePlaceable.ParentSurfaceDataHolder => ParentSurfaceDataHolder;

        public bool PlaceOnSurface(ItemSurfaceDataHolder surface)
        {
            if (surface == null)
            {
                return false;
            }

            bool isChanged = false;

            if (ParentSurfaceDataHolder != null && ParentSurfaceDataHolder != surface)
            {
                isChanged |= ParentSurfaceDataHolder.TryRemoveItemFromShelf(gameObject);
            }

            isChanged |= surface.TryPlaceItemOnShelf(gameObject);

            if (!IsPlaced)
            {
                IsPlaced = true;
                isChanged = true;
            }

            if (ParentSurfaceDataHolder != surface)
            {
                ParentSurfaceDataHolder = surface;
                isChanged = true;
            }

            return isChanged;
        }

        public bool RemoveFromSurface()
        {
            bool isChanged = false;

            if (ParentSurfaceDataHolder != null)
            {
                isChanged |= ParentSurfaceDataHolder.TryRemoveItemFromShelf(gameObject);
            }

            if (IsPlaced)
            {
                IsPlaced = false;
                isChanged = true;
            }

            if (ParentSurfaceDataHolder != null)
            {
                ParentSurfaceDataHolder = default;
                isChanged = true;
            }

            return isChanged;
        }

        public bool TryAddGhost(ItemFreePartGhostPlacementDataHolder itemFreePartGhost)
        {
            if (IsContainGhost())
            {
                return false;
            }
            else
            {
                AddGhost(itemFreePartGhost);
                return true;
            }
        }

        public void AddGhost(ItemFreePartGhostPlacementDataHolder itemFreePartGhost)
        {
            ItemFreePartGhostPlacementInstance = itemFreePartGhost;
        }

        private bool IsContainGhost()
        {
            if (ItemFreePartGhostPlacementInstance == null)
            {
                return false;
            }

            return true;
        }

        public bool TryGetGhostInstance(out ItemFreePartGhostPlacementDataHolder itemFreePartGhost)
        {
            if (ItemFreePartGhostPlacementInstance == null)
            {
                itemFreePartGhost = default;
                return false;
            }

            itemFreePartGhost = ItemFreePartGhostPlacementInstance;
            return true;
        }

        public ItemFreePartGhostPlacementDataHolder GetGhostInstance()
        {
            if (ItemFreePartGhostPlacementInstance == null)
            {
                throw new NullReferenceException($"Item {Name} doesn't have ghost of type \'Placement\' yet");
            }

            return ItemFreePartGhostPlacementInstance;
        }

        private void OnDestroy()
        {
            if (ItemFreePartGhostPlacementInstance == null)
            {
                return;
            }

            ItemFreePartGhostPlacementInstance.ItemFreePartInstance = null;

            if (ItemFreePartGhostPlacementInstance.gameObject != null)
            {
                Destroy(ItemFreePartGhostPlacementInstance.gameObject);
            }

            ItemFreePartGhostPlacementInstance = default;
        }
    }
}
