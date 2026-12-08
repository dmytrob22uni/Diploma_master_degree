using System;
using UnityEngine;
using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.Items.Ghosts;
using Coursework_Master_Degree.Items.Power;
using Coursework_Master_Degree.ObjectsToPrint;
using Coursework_Master_Degree.ObjectsToPrint.Ghost;
using Coursework_Master_Degree.ScriptableObjects.Items;
using Coursework_Master_Degree.ScriptableObjects.Items.Ghosts;
using Coursework_Master_Degree.ScriptableObjects.Items.Ghosts.Types;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint.Ghost.Types;

namespace Coursework_Master_Degree.Game.Helper
{
    public class ItemInstancer : MonoBehaviour
    {
        [Header("Item Ghost Materials")]
        public Material TumblerDiodeItemGhostMaterial;
        public Material BackgroundItemGhostMaterial;
        public Material PlacementItemGhostMaterial;
        public Material SellingItemGhostMaterial;

        [Header("Part Ghost Materials")]
        public Material InstallationPartGhostMaterial;
        public Material MissingPartGhostMaterial;
        public Material WearLevelPartGhostMaterial;

        [Header("ObjectToPrint Ghost Materials")]
        public Material PlacementObjectToPrintGhostMaterial;
        public Material PrinterBedPlacementObjectToPrintGhostMaterial;
        public Material QualityObjectToPrintGhostMaterial;

        // Item

        public GameObject InstantiateItem(ItemMetaSO itemMeta, Vector3 position = default, Quaternion rotation = default, Transform parent = default)
        {
            GameObject item = GameObject.Instantiate(
                itemMeta.Prefab,
                position,
                rotation,
                parent);

            PowerSystem.PrepareItem(item);
            return item;
        }

        public ItemGhostDataHolder InstantiateItemGhost(ItemDataHolder item, ItemGhostType type, Vector3 position = default, Quaternion rotation = default, Transform parent = default)
        {
            var itemGhost = InstantiateItemGhost(
                item.ItemGhostMetaSO,
                type,
                position,
                rotation,
                parent,
                item.ItemMetaData != null ? item.ItemMetaData.Name : default);

            // setup mutual referencing
            itemGhost.ItemInstance = item.gameObject;
            item.TryAddGhostType(type, itemGhost);

            return itemGhost;
        }

        public ItemGhostDataHolder InstantiateItemGhost(ItemGhostMetaSO itemGhostMeta, ItemGhostType type, Vector3 position = default, Quaternion rotation = default, Transform parent = default, string ownerName = default)
        {
            GameObject itemGhostPrefab = default;
            foreach (var itemGhostTypeToPrefab in itemGhostMeta.ItemGhostTypesToPrefabsList)
            {
                if (itemGhostTypeToPrefab.ItemGhostType == type)
                {
                    itemGhostPrefab = itemGhostTypeToPrefab.ItemGhostGameObject;
                    break;
                }
            }

            if (itemGhostPrefab == null)
            {
                throw new NullReferenceException(
                    $"Item \'{ownerName ?? itemGhostMeta.name}\' doesn't have ghost form of type \'${type}\'");
            }

            GameObject itemGhostGameObject = GameObject.Instantiate(
                itemGhostPrefab,
                position,
                rotation,
                parent);

            var itemGhost = itemGhostGameObject.GetComponent<ItemGhostDataHolder>();

            // Some ghosts (e.g. the enclosure background) already carry authored transparent
            // materials and must be instantiated as-is, without overriding their renderers.
            if (itemGhost.IsNotPreconfiguredMaterials())
            {
                SetupItemGhostMaterial(in itemGhost);
            }

            return itemGhost;
        }

        private void SetupItemGhostMaterial(in ItemGhostDataHolder itemGhost)
        {
            Material ghostMaterial = PickItemGhostMaterial(itemGhost.ItemGhostType);

            foreach (MeshRenderer renderer in itemGhost.MeshRenderersList)
            {
                Material[] materials = renderer.sharedMaterials;

                for (int index = 0; index < materials.Length; index++)
                {
                    materials[index] = ghostMaterial;
                }

                renderer.sharedMaterials = materials;
            }
        }

        private Material PickItemGhostMaterial(ItemGhostType itemGhostType)
        {
            return itemGhostType switch
            {
                ItemGhostType.Background => BackgroundItemGhostMaterial,
                ItemGhostType.Installation => InstallationPartGhostMaterial,
                ItemGhostType.MissingPart => MissingPartGhostMaterial,
                ItemGhostType.Placement => PlacementItemGhostMaterial,
                ItemGhostType.Selling => SellingItemGhostMaterial,
                ItemGhostType.WearLevel => WearLevelPartGhostMaterial,
                _ => throw new NullReferenceException($"Ghost type \'{itemGhostType}\' was not expected"),
            };
        }

        // Ghost transforms

        /// <summary>
        /// Parents a ghost to an anchor in its local space (e.g. a
        /// PartLocation), so the ghost inherits the anchor's full transform,
        /// including a non-uniform fitment scale.
        /// </summary>
        public void SnapItemGhostToAnchor(ItemGhostDataHolder itemGhost, Transform anchor)
        {
            if (itemGhost == null || anchor == null)
            {
                return;
            }

            SnapGhostToAnchor(itemGhost.transform, anchor);
        }

        public void SnapItemFreePartGhostToAnchor(
            ItemFreePartGhostPlacementDataHolder itemGhost,
            Transform anchor)
        {
            if (itemGhost == null || anchor == null)
            {
                return;
            }

            SnapGhostToAnchor(itemGhost.transform, anchor);
        }

        private static void SnapGhostToAnchor(
            Transform ghostTransform,
            Transform anchor)
        {
            ghostTransform.SetParent(anchor, false);
            ghostTransform.localPosition = Vector3.zero;
            ghostTransform.localRotation = Quaternion.identity;
            ghostTransform.localScale = Vector3.one;
        }

        /// <summary>
        /// Matches a ghost which represents a specific item instance to that
        /// item's current world transform, including its scale.
        /// </summary>
        public void SyncItemGhostToItem(ItemGhostDataHolder itemGhost, ItemDataHolder item)
        {
            if (itemGhost == null || item == null)
            {
                return;
            }

            SyncGhostToSource(itemGhost.transform, item.transform);
        }

        /// <summary>
        /// Matches a ghost transform to a source transform. Use this for ghosts
        /// which are not parented to the source, such as placement previews.
        /// </summary>
        public void SyncGhostToSource(Transform ghostTransform, Transform source)
        {
            if (ghostTransform == null || source == null)
            {
                return;
            }

            ghostTransform.SetPositionAndRotation(source.position, source.rotation);
            SyncWorldScale(ghostTransform, source.lossyScale);
        }

        /// <summary>
        /// Copies only the world scale of a source transform to a ghost.
        /// </summary>
        public void SyncGhostWorldScale(Transform ghostTransform, Transform source)
        {
            if (ghostTransform == null || source == null)
            {
                return;
            }

            SyncWorldScale(ghostTransform, source.lossyScale);
        }

        private static void SyncWorldScale(Transform target, Vector3 worldScale)
        {
            Transform parent = target.parent;

            if (parent == null)
            {
                target.localScale = worldScale;

                return;
            }

            Vector3 parentScale = parent.lossyScale;

            target.localScale = new Vector3(
                DivideScale(worldScale.x, parentScale.x),
                DivideScale(worldScale.y, parentScale.y),
                DivideScale(worldScale.z, parentScale.z));
        }

        private static float DivideScale(float worldScale, float parentScale)
        {
            return Mathf.Approximately(parentScale, 0.0f)
                ? 1.0f
                : worldScale / parentScale;
        }

        // ItemFreePart

        public ItemFreePartGhostPlacementDataHolder InstantiateItemFreePartGhost(ItemFreePartDataHolder itemFreePart, Vector3 position = default, Quaternion rotation = default, Transform parent = default)
        {
            GameObject itemFreePartGhostGameObject = GameObject.Instantiate(
                itemFreePart.ItemFreePartGhostPlacementPrefab,
                position,
                rotation,
                parent);

            var itemFreePartGhost = itemFreePartGhostGameObject.GetComponent<ItemFreePartGhostPlacementDataHolder>();
            SetupItemFreePartGhostMaterial(in itemFreePartGhost);

            // setup mutual referencing
            itemFreePartGhost.ItemFreePartInstance = itemFreePart.gameObject;
            itemFreePart.TryAddGhost(itemFreePartGhost);

            return itemFreePartGhost;
        }

        private void SetupItemFreePartGhostMaterial(in ItemFreePartGhostPlacementDataHolder itemFreePartGhost)
        {
            Material ghostMaterial = PickItemFreePartGhostMaterial();

            foreach (MeshRenderer renderer in itemFreePartGhost.MeshRenderersList)
            {
                Material[] materials = renderer.sharedMaterials;

                for (int index = 0; index < materials.Length; index++)
                {
                    materials[index] = ghostMaterial;
                }

                renderer.sharedMaterials = materials;
            }
        }

        private Material PickItemFreePartGhostMaterial()
        {
            return PlacementItemGhostMaterial;
        }

        // ObjectToPrint

        public GameObject InstantiateObjectToPrint(ObjectToPrintMetaSO objectToPrint, Vector3 position = default, Quaternion rotation = default, Transform parent = default)
        {
            return GameObject.Instantiate(
                objectToPrint.Prefab,
                position,
                rotation,
                parent);
        }

        public ObjectToPrintGhostDataHolder InstantiateObjectToPrintGhost(ObjectToPrintDataHolder objectToPrint, ObjectToPrintGhostType type, Vector3 position = default, Quaternion rotation = default, Transform parent = default)
        {
            GameObject objectToPrintGhostPrefab = default;
            foreach (var objectToPrintGhostTypeToPrefab in objectToPrint.ObjectToPrintGhostMetaSO.ObjectToPrintTypesToPrefabsList)
            {
                if (objectToPrintGhostTypeToPrefab.ObjectToPrintGhostType == type)
                {
                    objectToPrintGhostPrefab = objectToPrintGhostTypeToPrefab.ObjectToPrintGhostGameObject;
                    break;
                }
            }

            if (objectToPrintGhostPrefab == null)
            {
                throw new NullReferenceException(
                    $"ObjectToPrint \'{objectToPrint.ObjectToPrintMetaData.Name}\' doesn't have ghost form of type \'${type}\'");
            }

            GameObject objectToPrintGhostGameObject = GameObject.Instantiate(
                objectToPrintGhostPrefab,
                position,
                rotation,
                parent);

            var objectToPrintGhost = objectToPrintGhostGameObject.GetComponent<ObjectToPrintGhostDataHolder>();
            SetupObjectToPrintGhostMaterial(in objectToPrintGhost, objectToPrint);

            // setup mutual referencing
            objectToPrintGhost.ObjectToPrintInstance = objectToPrint.gameObject;
            objectToPrint.TryAddGhostType(type, objectToPrintGhost);

            return objectToPrintGhost;
        }

        /// <summary>
        /// Reuses the ghost registered against the object to print or creates
        /// one from its ghost metadata. Returns null when the object has no
        /// prefab for the requested ghost type.
        /// </summary>
        public ObjectToPrintGhostDataHolder EnsureObjectToPrintGhost(
            ObjectToPrintDataHolder objectToPrint,
            ObjectToPrintGhostType type,
            Transform parent = default)
        {
            if (objectToPrint == null)
            {
                return null;
            }

            if (objectToPrint.TryGetGhostInstance(type, out ObjectToPrintGhostDataHolder objectToPrintGhost) &&
                objectToPrintGhost != null)
            {
                return objectToPrintGhost;
            }

            if (objectToPrint.ObjectToPrintGhostMetaSO == null ||
                !objectToPrint.ObjectToPrintGhostMetaSO.IsHaveGhostType(type))
            {
                return null;
            }

            return InstantiateObjectToPrintGhost(
                objectToPrint,
                type,
                objectToPrint.transform.position,
                objectToPrint.transform.rotation,
                parent);
        }

        private void SetupObjectToPrintGhostMaterial(in ObjectToPrintGhostDataHolder objectToPrintGhost, ObjectToPrintDataHolder objectToPrint)
        {
            Material ghostMaterial = PickObjectToPrintGhostMaterial(
                objectToPrintGhost.ObjectToPrintGhostType,
                objectToPrint);

            foreach (MeshRenderer renderer in objectToPrintGhost.MeshRenderersList)
            {
                Material[] materials = renderer.sharedMaterials;

                for (int index = 0; index < materials.Length; index++)
                {
                    materials[index] = ghostMaterial;
                }

                renderer.sharedMaterials = materials;
            }
        }

        private Material PickObjectToPrintGhostMaterial(ObjectToPrintGhostType objectToPrintGhostType, ObjectToPrintDataHolder objectToPrint)
        {
            return objectToPrintGhostType switch
            {
                ObjectToPrintGhostType.Placement => PlacementObjectToPrintGhostMaterial,
                ObjectToPrintGhostType.PrinterBedPlacement => PrinterBedPlacementObjectToPrintGhostMaterial,
                ObjectToPrintGhostType.Printing => objectToPrint.PrintingMaterial,
                ObjectToPrintGhostType.Quality => QualityObjectToPrintGhostMaterial,
                ObjectToPrintGhostType.Selling => SellingItemGhostMaterial,
                _ => throw new NullReferenceException($"Ghost type \'{objectToPrintGhostType}\' was not expected"),
            };
        }
    }
}
