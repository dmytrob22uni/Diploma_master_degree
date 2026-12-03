using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Runtime identity for one generated support column. Supports are
    /// separate scene objects so the player can remove them individually after
    /// printing.
    /// </summary>
    public sealed class PrintedSupportDataHolder : MonoBehaviour
    {
        public PrintedObjectDataHolder Owner { get; private set; }

        public float LocalBottom { get; private set; }

        public float LocalTop { get; private set; }

        public bool IsRemoved { get; private set; }

        public void Bind(
            PrintedObjectDataHolder owner,
            float localBottom,
            float localTop)
        {
            Owner = owner;
            LocalBottom = localBottom;
            LocalTop = localTop;
            IsRemoved = false;
        }

        public bool TryRemove(bool destroyImmediately = true)
        {
            if (IsRemoved)
            {
                return false;
            }

            if (Owner != null)
            {
                return Owner.RemoveSupport(this, destroyImmediately);
            }

            MarkRemoved();

            if (destroyImmediately)
            {
                Destroy(gameObject);
            }

            return true;
        }

        internal void MarkRemoved()
        {
            IsRemoved = true;
        }
    }
}
