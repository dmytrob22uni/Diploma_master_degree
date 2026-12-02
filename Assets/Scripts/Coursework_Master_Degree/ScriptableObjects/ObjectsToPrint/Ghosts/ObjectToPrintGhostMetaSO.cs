using UnityEngine;
using System.Collections.Generic;
using Coursework_Master_Degree.ObjectsToPrint.Ghost;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint.Ghost.Types;

namespace Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint.Ghost
{
    [CreateAssetMenu(fileName = "object_to_print_ghost_meta_SO", menuName = "Game Items/Ghosts/Object To Print Ghost Meta SO", order = 0)]
    public class ObjectToPrintGhostMetaSO : ScriptableObject
    {
        public List<ObjectToPrintTypeToPrefab> ObjectToPrintTypesToPrefabsList;

        public bool IsHaveGhostType(ObjectToPrintGhostType type)
        {
            if (ObjectToPrintTypesToPrefabsList == null)
            {
                return false;
            }

            foreach (ObjectToPrintTypeToPrefab objectToPrintTypeToPrefab in
                ObjectToPrintTypesToPrefabsList)
            {
                if (objectToPrintTypeToPrefab != null &&
                    objectToPrintTypeToPrefab.ObjectToPrintGhostType == type &&
                    objectToPrintTypeToPrefab.ObjectToPrintGhostGameObject != null)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
