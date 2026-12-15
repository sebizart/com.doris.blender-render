using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Doris.BlenderRender.RTE
{
    internal static class UiKit
    {
        public static readonly Color Background = new Color32(0x2A, 0x2A, 0x2A, 0xFF);
        public static readonly Color Control = new Color32(0x3C, 0x3C, 0x3C, 0xFF);
        public static readonly Color ControlDark = new Color32(0x22, 0x22, 0x22, 0xFF);
        public static readonly Color Accent = new Color32(0x2F, 0x6F, 0xC9, 0xFF);
        public static readonly Color AccentDim = new Color32(0x2A, 0x45, 0x6B, 0xFF);
        public static readonly Color SeparatorColor = new Color32(0x3A, 0x3A, 0x3A, 0xFF);
        public static readonly Color TextColor = new Color32(0xE4, 0xE4, 0xE4, 0xFF);
        public static readonly Color Muted = new Color32(0x9A, 0x9A, 0x9A, 0xFF);
        public static readonly Color Success = new Color32(0x74, 0xC4, 0x74, 0xFF);
        public static readonly Color Error = new Color32(0xE6, 0x74, 0x74, 0xFF);

        public const float FontSize = 13f;
        public const float SmallFont = 11.5f;
        public const float RowHeight = 24f;

        public static RectTransform Create(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent != null ? parent.gameObject.layer : 5;
            var rt = (RectTransform)go.transform;
            if (parent != null)
                rt.SetParent(parent, false);
            return rt;
        }

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        public static LayoutElement Layout(Component c, float preferredHeight = -1f, float flexibleWidth = -1f, float preferredWidth = -1f)
        {
            if (!c.TryGetComponent<LayoutElement>(out var le))
                le = c.gameObject.AddComponent<LayoutElement>();
            if (preferredHeight >= 0f)
            {
                le.minHeight = preferredHeight;
                le.preferredHeight = preferredHeight;
            }
            if (flexibleWidth >= 0f)
                le.flexibleWidth = flexibleWidth;
            if (preferredWidth >= 0f)
            {
                le.preferredWidth = preferredWidth;
                le.minWidth = Mathf.Min(preferredWidth, 80f);
            }
            return le;
        }

        public static TextMeshProUGUI Label(Transform parent, string text, float size = FontSize, Color? color = null, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            var rt = Create("Text", parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.text = text;
            t.fontSize = size;
            t.color = color ?? TextColor;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            return t;
        }

        public static VerticalLayoutGroup Column(Transform parent, string name, int padding, float spacing)
        {
            var rt = Create(name, parent);
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(padding, padding, padding, padding);
            v.spacing = spacing;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            return v;
        }

        public static HorizontalLayoutGroup Row(Transform parent, string name, float spacing, float height = RowHeight)
        {
            var rt = Create(name, parent);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = true;
            h.childAlignment = TextAnchor.MiddleLeft;
            Layout(h, height);
            return h;
        }

        public static Image Separator(Transform parent)
        {
            var rt = Create("Separator", parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = SeparatorColor;
            img.raycastTarget = false;
            Layout(img, 1f);
            return img;
        }

        public static Button Button(Transform parent, string text, UnityAction onClick, Color background, float height = RowHeight)
        {
            var rt = Create("Button", parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = background;
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var colors = b.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.selectedColor = Color.white;
            colors.colorMultiplier = 1.2f;
            b.colors = colors;
            b.onClick.AddListener(onClick);
            var label = Label(rt, text, FontSize, TextColor, TextAlignmentOptions.Center);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            Stretch(label.rectTransform);
            Layout(b, height);
            return b;
        }

        public static void SetButtonText(Button b, string text) => b.GetComponentInChildren<TMP_Text>().text = text;

        public static Toggle Toggle(Transform parent, string text, bool value, UnityAction<bool> onChange)
        {
            var row = Row(parent, "Toggle", 8f);
            var box = Create("Box", row.transform);
            var boxImg = box.gameObject.AddComponent<Image>();
            boxImg.color = Control;
            Layout(boxImg, 16f, 0f, 16f).minWidth = 16f;
            var check = Create("Check", box);
            check.anchorMin = new Vector2(0.22f, 0.22f);
            check.anchorMax = new Vector2(0.78f, 0.78f);
            check.offsetMin = Vector2.zero;
            check.offsetMax = Vector2.zero;
            var checkImg = check.gameObject.AddComponent<Image>();
            checkImg.color = Accent;
            checkImg.raycastTarget = false;
            var label = Label(row.transform, text);
            label.raycastTarget = true;
            Layout(label, -1f, 1f);
            var t = row.gameObject.AddComponent<UnityEngine.UI.Toggle>();
            t.targetGraphic = boxImg;
            t.graphic = checkImg;
            t.isOn = value;
            t.onValueChanged.AddListener(onChange);
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childForceExpandHeight = false;
            row.childControlHeight = true;
            return t;
        }

        public static TMP_Dropdown Dropdown(Transform parent, IList<string> options, int value, UnityAction<int> onChange)
        {
            var go = TMP_DefaultControls.CreateDropdown(new TMP_DefaultControls.Resources());
            go.layer = parent.gameObject.layer;
            foreach (Transform child in go.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var dd = go.GetComponent<TMP_Dropdown>();
            dd.ClearOptions();
            dd.AddOptions(new List<string>(options));
            dd.SetValueWithoutNotify(Mathf.Clamp(value, 0, options.Count - 1));
            dd.RefreshShownValue();
            dd.onValueChanged.AddListener(onChange);

            foreach (var img in go.GetComponentsInChildren<Image>(true))
            {
                switch (img.name)
                {
                    case "Arrow":
                        img.color = Color.clear;
                        break;
                    case "Item Checkmark":
                        img.color = Accent;
                        img.rectTransform.sizeDelta = new Vector2(6f, 6f);
                        break;
                    case "Item Background":
                        img.color = ControlDark;
                        break;
                    case "Handle":
                        img.color = SeparatorColor;
                        break;
                    default:
                        img.color = img.gameObject == go ? Control : ControlDark;
                        break;
                }
            }
            foreach (var txt in go.GetComponentsInChildren<TMP_Text>(true))
            {
                txt.color = TextColor;
                txt.fontSize = FontSize;
                txt.textWrappingMode = TextWrappingModes.NoWrap;
                txt.overflowMode = TextOverflowModes.Ellipsis;
            }
            if (dd.captionText != null)
            {
                var caption = dd.captionText.rectTransform;
                caption.anchorMin = Vector2.zero;
                caption.anchorMax = Vector2.one;
                caption.offsetMin = new Vector2(8f, 0f);
                caption.offsetMax = new Vector2(-24f, 0f);
                dd.captionText.margin = Vector4.zero;
                dd.captionText.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (dd.itemText != null)
            {
                var itemText = dd.itemText.rectTransform;
                itemText.offsetMin = new Vector2(itemText.offsetMin.x, 0f);
                itemText.offsetMax = new Vector2(itemText.offsetMax.x, 0f);
                dd.itemText.margin = Vector4.zero;
                dd.itemText.alignment = TextAlignmentOptions.MidlineLeft;
            }
            var arrowLabel = Label(go.transform, "›", FontSize + 3f, Muted, TextAlignmentOptions.Center);
            arrowLabel.rectTransform.anchorMin = new Vector2(1f, 0.5f);
            arrowLabel.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            arrowLabel.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            arrowLabel.rectTransform.sizeDelta = new Vector2(18f, 18f);
            arrowLabel.rectTransform.anchoredPosition = new Vector2(-12f, 0f);
            arrowLabel.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -90f);

            var item = dd.template.GetComponentInChildren<UnityEngine.UI.Toggle>(true);
            if (item != null)
            {
                var colors = item.colors;
                colors.highlightedColor = AccentDim * 1.6f;
                colors.selectedColor = AccentDim * 1.6f;
                item.colors = colors;
            }
            var itemRt = item != null ? (RectTransform)item.transform : null;
            if (itemRt != null)
                itemRt.sizeDelta = new Vector2(itemRt.sizeDelta.x, RowHeight);
            dd.template.sizeDelta = new Vector2(dd.template.sizeDelta.x, Mathf.Min(options.Count, 8) * RowHeight + 6f);
            Layout(dd, RowHeight);
            return dd;
        }

        public static void SetOptions(TMP_Dropdown dd, IList<string> options, int value)
        {
            dd.ClearOptions();
            dd.AddOptions(new List<string>(options));
            dd.SetValueWithoutNotify(Mathf.Clamp(value, 0, Mathf.Max(0, options.Count - 1)));
            dd.RefreshShownValue();
            dd.template.sizeDelta = new Vector2(dd.template.sizeDelta.x, Mathf.Min(options.Count, 8) * RowHeight + 6f);
        }

        public static TMP_InputField Input(Transform parent, string value, string placeholder, UnityAction<string> onEndEdit)
        {
            var go = TMP_DefaultControls.CreateInputField(new TMP_DefaultControls.Resources());
            foreach (Transform child in go.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var field = go.GetComponent<TMP_InputField>();
            go.GetComponent<Image>().color = ControlDark;
            field.text = value ?? "";
            foreach (var txt in go.GetComponentsInChildren<TMP_Text>(true))
            {
                txt.fontSize = SmallFont + 0.5f;
                txt.color = TextColor;
                txt.textWrappingMode = TextWrappingModes.NoWrap;
            }
            if (field.placeholder is TMP_Text ph)
            {
                ph.text = placeholder;
                ph.color = Muted;
                ph.fontStyle = FontStyles.Normal;
            }
            field.onEndEdit.AddListener(onEndEdit);
            Layout(field, RowHeight);
            return field;
        }

        public static RectTransform ProgressBar(Transform parent, out RectTransform fill)
        {
            var bg = Create("ProgressBar", parent);
            var bgImg = bg.gameObject.AddComponent<Image>();
            bgImg.color = ControlDark;
            bgImg.raycastTarget = false;
            Layout(bgImg, 6f);
            fill = Create("Fill", bg);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0f, 1f);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
            var fillImg = fill.gameObject.AddComponent<Image>();
            fillImg.color = Accent;
            fillImg.raycastTarget = false;
            return bg;
        }
    }

    internal sealed class Segmented
    {
        readonly List<Image> _backgrounds = new List<Image>();
        readonly List<TMP_Text> _labels = new List<TMP_Text>();
        public int Selected { get; private set; }

        public Segmented(Transform parent, IList<string> options, int selected, Action<int> onChange)
        {
            var row = UiKit.Row(parent, "Segmented", 2f);
            row.childForceExpandWidth = true;
            for (int i = 0; i < options.Count; i++)
            {
                int index = i;
                var b = UiKit.Button(row.transform, options[i], () =>
                {
                    Select(index);
                    onChange(index);
                }, UiKit.Control);
                UiKit.Layout(b, -1f, 1f);
                _backgrounds.Add((Image)b.targetGraphic);
                _labels.Add(b.GetComponentInChildren<TMP_Text>());
            }
            Select(selected);
        }

        public void Select(int index)
        {
            Selected = index;
            for (int i = 0; i < _backgrounds.Count; i++)
            {
                _backgrounds[i].color = i == index ? UiKit.AccentDim : UiKit.Control;
                _labels[i].color = i == index ? Color.white : UiKit.Muted;
            }
        }
    }
}
