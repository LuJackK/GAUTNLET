using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The pieces the code-built screens (lobby, server browser) are made of, in the look of the
    /// in-game menu. Sizes are for a 1920 by 1080 reference canvas.
    /// </summary>
    internal static class MenuUi
    {
        public static readonly Color OverlayColor = new Color(0f, 0f, 0f, 0.86f);
        public static readonly Color PanelColor = new Color(0.055f, 0.055f, 0.065f, 0.96f);
        public static readonly Color ButtonColor = new Color(0.14f, 0.14f, 0.17f, 1f);
        public static readonly Color RowColor = new Color(0.1f, 0.1f, 0.12f, 1f);
        public static readonly Color HighlightColor = new Color(0.9f, 0.18f, 0.04f, 1f);
        public static readonly Color MutedTextColor = new Color(0.72f, 0.72f, 0.76f, 1f);

        /// <summary>A screen-space canvas on <paramref name="host"/>, scaled like the in-game menu's.</summary>
        public static Canvas CreateCanvas(GameObject host, int sortingOrder)
        {
            Canvas canvas = host.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;

            CanvasScaler scaler = host.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            host.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        /// <summary>A full-screen tint that also keeps clicks from reaching what is behind it.</summary>
        public static GameObject CreateOverlay(Transform parent, string name)
        {
            GameObject overlay = new GameObject(name, typeof(RectTransform), typeof(Image));
            overlay.transform.SetParent(parent, false);
            Stretch((RectTransform)overlay.transform);
            overlay.GetComponent<Image>().color = OverlayColor;
            return overlay;
        }

        /// <summary>A centred panel that stacks its children top to bottom.</summary>
        public static RectTransform CreatePanel(Transform parent, Vector2 size)
        {
            GameObject panel = new GameObject("Panel", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            panel.transform.SetParent(parent, false);

            RectTransform rect = (RectTransform)panel.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            panel.GetComponent<Image>().color = PanelColor;

            VerticalLayoutGroup layout = panel.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(40, 40, 30, 30);
            layout.spacing = 12f;
            ConfigureLayout(layout);
            return rect;
        }

        public static RectTransform CreateRow(Transform parent, string name, float height, float spacing = 12f)
        {
            GameObject row = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            HorizontalLayoutGroup layout = row.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            ConfigureLayout(layout);
            // Children share the width by their own flexibleWidth, so a fixed column stays fixed.
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
            SetHeight(row, height);
            return (RectTransform)row.transform;
        }

        /// <summary>A column inside a row. A width of zero takes whatever the row has left.</summary>
        public static RectTransform CreateColumn(Transform parent, string name, float width, float spacing = 10f)
        {
            GameObject column = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            column.transform.SetParent(parent, false);
            VerticalLayoutGroup layout = column.GetComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            ConfigureLayout(layout);
            layout.childAlignment = TextAnchor.UpperCenter;

            LayoutElement element = column.GetComponent<LayoutElement>();
            if (width > 0f)
            {
                element.preferredWidth = width;
                element.flexibleWidth = 0f;
            }
            else
            {
                element.flexibleWidth = 1f;
            }
            return (RectTransform)column.transform;
        }

        public static TextMeshProUGUI CreateLabel(Transform parent, string text, float fontSize, float height,
                                                  TextAlignmentOptions alignment = TextAlignmentOptions.Center)
        {
            GameObject labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
            labelObject.transform.SetParent(parent, false);
            SetHeight(labelObject, height);
            labelObject.GetComponent<LayoutElement>().flexibleWidth = 1f;

            TextMeshProUGUI label = labelObject.GetComponent<TextMeshProUGUI>();
            StyleText(label, fontSize, alignment);
            label.text = text;
            return label;
        }

        public static Button CreateButton(Transform parent, string text, UnityAction onClick, float height = 54f)
        {
            GameObject buttonObject = new GameObject(text, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            buttonObject.transform.SetParent(parent, false);
            SetHeight(buttonObject, height);
            buttonObject.GetComponent<LayoutElement>().flexibleWidth = 1f;
            buttonObject.GetComponent<Image>().color = ButtonColor;

            Button button = buttonObject.GetComponent<Button>();
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = HighlightColor;
            colors.selectedColor = Color.white;
            colors.pressedColor = HighlightColor * 0.8f;
            colors.disabledColor = new Color(1f, 1f, 1f, 0.55f);
            button.colors = colors;
            if (onClick != null)
                button.onClick.AddListener(onClick);

            TextMeshProUGUI label = CreateChildText(buttonObject.transform, "Label", 24f, TextAlignmentOptions.Center, 14f);
            label.text = text;
            return button;
        }

        public static void SetButtonText(Button button, string text)
        {
            TMP_Text label = button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
            if (label != null)
                label.text = text;
        }

        public static TMP_InputField CreateInputField(Transform parent, string placeholder, float height = 50f)
        {
            GameObject fieldObject = new GameObject("Input", typeof(RectTransform), typeof(Image), typeof(TMP_InputField), typeof(LayoutElement));
            fieldObject.transform.SetParent(parent, false);
            SetHeight(fieldObject, height);
            fieldObject.GetComponent<LayoutElement>().flexibleWidth = 1f;
            fieldObject.GetComponent<Image>().color = RowColor;

            GameObject area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            area.transform.SetParent(fieldObject.transform, false);
            RectTransform areaRect = (RectTransform)area.transform;
            Stretch(areaRect);
            areaRect.offsetMin = new Vector2(14f, 4f);
            areaRect.offsetMax = new Vector2(-14f, -4f);

            TextMeshProUGUI hint = CreateChildText(area.transform, "Placeholder", 22f, TextAlignmentOptions.MidlineLeft, 0f);
            hint.text = placeholder;
            hint.color = new Color(1f, 1f, 1f, 0.35f);
            hint.enableAutoSizing = false;
            hint.textWrappingMode = TextWrappingModes.NoWrap;

            TextMeshProUGUI text = CreateChildText(area.transform, "Text", 22f, TextAlignmentOptions.MidlineLeft, 0f);
            text.enableAutoSizing = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;

            TMP_InputField field = fieldObject.GetComponent<TMP_InputField>();
            field.textViewport = areaRect;
            field.textComponent = text;
            field.placeholder = hint;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.targetGraphic = fieldObject.GetComponent<Image>();
            return field;
        }

        /// <summary>Text that fills its parent, inset by <paramref name="sidePadding"/> left and right.</summary>
        public static TextMeshProUGUI CreateChildText(Transform parent, string name, float fontSize,
                                                      TextAlignmentOptions alignment, float sidePadding)
        {
            GameObject textObject = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            textObject.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)textObject.transform;
            Stretch(rect);
            rect.offsetMin = new Vector2(sidePadding, 0f);
            rect.offsetMax = new Vector2(-sidePadding, 0f);

            TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
            StyleText(text, fontSize, alignment);
            text.raycastTarget = false;
            return text;
        }

        public static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        public static void SetHeight(GameObject target, float height)
        {
            LayoutElement element = target.GetComponent<LayoutElement>();
            if (element == null)
                element = target.AddComponent<LayoutElement>();
            element.minHeight = height;
            element.preferredHeight = height;
            element.flexibleHeight = 0f;
        }

        public static void DestroyChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
                Object.Destroy(parent.GetChild(i).gameObject);
        }

        private static void ConfigureLayout(HorizontalOrVerticalLayoutGroup layout)
        {
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
        }

        private static void StyleText(TextMeshProUGUI text, float fontSize, TextAlignmentOptions alignment)
        {
            text.alignment = alignment;
            text.color = Color.white;
            text.fontSize = fontSize;
            text.enableAutoSizing = true;
            text.fontSizeMin = Mathf.Min(12f, fontSize);
            text.fontSizeMax = fontSize;
            text.overflowMode = TextOverflowModes.Ellipsis;
        }
    }
}
