using TMPro;
using UnityEngine;

namespace Coursework_Master_Degree.Game.Logic.Interface.Bind
{
    /// <summary>
    /// Authored bind prompt shared by aimed connection flows. The panel only
    /// knows about displayed text and visibility; each flow supplies its own
    /// title, action label, and hovered target name.
    /// </summary>
    public class BindPanel : MonoBehaviour
    {
        [Header("Texts")]
        public TextMeshProUGUI TitleText;
        public TextMeshProUGUI HoverNameText;
        public TextMeshProUGUI ReasonText;

        [Header("Action hint")]
        public GameObject BindRoot;
        public TextMeshProUGUI BindText;

        [Header("Behaviour")]
        [Tooltip("How long a failed connection reason stays on screen")]
        [Min(0.5f)]
        public float ReasonDuration = 4.0f;

        private string targetName;
        private float reasonHideTime;

        protected virtual void Awake()
        {
            if (BindText == null)
            {
                BindText = FindActionText();
            }
        }

        private TextMeshProUGUI FindActionText()
        {
            if (BindRoot == null)
            {
                return null;
            }

            TextMeshProUGUI[] texts =
                BindRoot.GetComponentsInChildren<TextMeshProUGUI>(true);

            foreach (TextMeshProUGUI text in texts)
            {
                if (!IsKeyHint(text.transform))
                {
                    return text;
                }
            }

            return null;
        }

        private bool IsKeyHint(Transform textTransform)
        {
            Transform current = textTransform;

            while (current != null && current != BindRoot.transform)
            {
                if (current.name.IndexOf(
                        "icon",
                        System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    current.name.IndexOf(
                        "key",
                        System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                current = current.parent;
            }

            return false;
        }

        public void Show(string title, string action)
        {
            targetName = null;
            gameObject.SetActive(true);

            if (TitleText != null)
            {
                TitleText.text = title;
            }

            SetActionText(action);
            ClearReason();
            HideName();
            HideAction();
        }

        public void Hide()
        {
            targetName = null;
            ClearReason();
            HideName();
            HideAction();
            gameObject.SetActive(false);
        }

        public void SetTargetName(string name)
        {
            if (name == targetName)
            {
                return;
            }

            targetName = name;
            ClearReason();

            if (string.IsNullOrEmpty(name))
            {
                HideName();
                HideAction();
                return;
            }

            if (HoverNameText != null)
            {
                HoverNameText.text = name;
                HoverNameText.gameObject.SetActive(true);
            }

            if (BindRoot != null)
            {
                BindRoot.SetActive(true);
            }
        }

        public void ShowReason(string message)
        {
            if (ReasonText == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            ReasonText.text = message;
            ReasonText.gameObject.SetActive(true);
            reasonHideTime = Time.unscaledTime +
                Mathf.Max(0.5f, ReasonDuration);
        }

        protected virtual void Update()
        {
            if (reasonHideTime > 0.0f && Time.unscaledTime >= reasonHideTime)
            {
                ClearReason();
            }
        }

        private void ClearReason()
        {
            reasonHideTime = 0.0f;

            if (ReasonText != null)
            {
                ReasonText.gameObject.SetActive(false);
            }
        }

        private void HideAction()
        {
            if (BindRoot != null)
            {
                BindRoot.SetActive(false);
            }
        }

        private void SetActionText(string value)
        {
            if (BindText != null)
            {
                BindText.text = value;
            }
        }

        private void HideName()
        {
            if (HoverNameText == null)
            {
                return;
            }

            HoverNameText.text = string.Empty;
            HoverNameText.gameObject.SetActive(false);
        }
    }
}
