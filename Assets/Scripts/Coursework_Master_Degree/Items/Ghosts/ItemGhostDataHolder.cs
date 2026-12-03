using UnityEngine;
using NaughtyAttributes;
using System.Collections.Generic;
using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.ScriptableObjects.Items.Ghosts;
using Coursework_Master_Degree.ScriptableObjects.Items.Ghosts.Types;

namespace Coursework_Master_Degree.Items.Ghosts
{
    public class ItemGhostDataHolder : MonoBehaviour
    {
        // naughty attributes enableif / disableif states
        private bool NotEnabled => false;
        private bool Enabled => true;

        public ItemGhostMetaSO ItemGhostMetaData;

        [EnableIf("NotEnabled")]
        [Tooltip("Set via script")]
        public ItemGhostType ItemGhostType;
        [EnableIf("NotEnabled")]
        [Tooltip("Set via script")]
        public GameObject ItemInstance;

        public bool IsPreconfiguredMaterials;

        [ShowIf("IsNotPreconfiguredMaterials")]
        public List<MeshRenderer> MeshRenderersList;

        public bool IsNotPreconfiguredMaterials()
        {
            return !IsPreconfiguredMaterials;
        }

        private void OnDestroy()
        {
            if (ItemInstance != null &&
                ItemInstance.TryGetComponent(out ItemDataHolder item))
            {
                item.RemoveGhostInstance(this);
            }
        }
    }
}
