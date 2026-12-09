using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Items.Contracts;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Tumbler interaction for an installed battery closet part. It behaves
    /// like a switch, but is exposed only through the tumbler colliders so
    /// hovering the whole printer does not open the printer interaction list.
    /// </summary>
    [DisallowMultipleComponent]
    public class BatteryClosetSwitch : MonoBehaviour, IInteractable
    {
        private static readonly int OnStateId =
            Shader.PropertyToID("_on_state");

        private readonly List<InteractionOption> interactions =
            new List<InteractionOption>();

        private ItemPowerDataHolder power;
        private Transform tumbler;
        private MeshRenderer tumblerRenderer;
        private MaterialPropertyBlock propertyBlock;
        private InteractionOption toggleOption;
        private bool isSubscribed;

        private void Awake()
        {
            AutoAssign();
            EnsureInteractions();
            ApplyVisualState();
        }

        private void OnEnable()
        {
            AutoAssign();
            Subscribe();
            ApplyVisualState();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        public IReadOnlyList<InteractionOption> GetInteractions()
        {
            EnsureInteractions();
            return interactions;
        }

        public void Toggle()
        {
            if (power == null)
            {
                return;
            }

            power.ToggleOnState();
            PowerSystem.NotifyChanged();
            ApplyVisualState();
        }

        private void AutoAssign()
        {
            if (power == null)
            {
                power = GetComponentInParent<ItemPowerDataHolder>();
            }

            if (power == null)
            {
                return;
            }

            if (tumbler == null &&
                power.TumblerToRotations != null &&
                power.TumblerToRotations.ItemPart != null)
            {
                tumbler = power.TumblerToRotations.ItemPart.transform;
            }

            if (tumblerRenderer == null && tumbler != null)
            {
                tumblerRenderer = tumbler.GetComponentInChildren<MeshRenderer>(
                    true);
            }

            propertyBlock ??= new MaterialPropertyBlock();
        }

        private void EnsureInteractions()
        {
            if (toggleOption != null)
            {
                return;
            }

            toggleOption = new InteractionOption
            {
                Info = "Toggle",
                OnExecute = Toggle
            };

            interactions.Add(toggleOption);
        }

        private void Subscribe()
        {
            if (power == null || isSubscribed)
            {
                return;
            }

            power.PowerStateChanged += HandlePowerStateChanged;
            isSubscribed = true;
        }

        private void Unsubscribe()
        {
            if (power == null || !isSubscribed)
            {
                return;
            }

            power.PowerStateChanged -= HandlePowerStateChanged;
            isSubscribed = false;
        }

        private void HandlePowerStateChanged(ItemPowerDataHolder node)
        {
            if (node == power)
            {
                ApplyVisualState();
            }
        }

        private void ApplyVisualState()
        {
            if (power == null)
            {
                return;
            }

            if (tumbler != null && power.TumblerToRotations != null)
            {
                Vector3 euler = power.IsOn
                    ? power.TumblerToRotations.RotationState2
                    : power.TumblerToRotations.RotationState1;

                tumbler.localRotation = Quaternion.Euler(euler);
            }

            if (tumblerRenderer == null)
            {
                return;
            }

            // The diode shader is shared with the tumbler mesh. It must only
            // glow while the battery is switched on and its printer is
            // actually receiving power.
            propertyBlock ??= new MaterialPropertyBlock();
            propertyBlock.SetFloat(
                OnStateId,
                power.IsOn && power.IsPowered ? 1.0f : 0.0f);
            tumblerRenderer.SetPropertyBlock(propertyBlock);
        }
    }
}
