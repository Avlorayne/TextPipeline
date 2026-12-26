using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using PipelineComponent = TextPipeline.TextPipeline;

namespace TextPipeline.Samples
{
    /// <summary>封装可复用的自适应 UI 构建工具，统一使用 LayoutGroup 与 ContentSizeFitter 替代硬编码坐标。</summary>
    internal static class DemoUiFactory
    {
        public static TMP_FontAsset DefaultFont =>
            TMP_Settings.defaultFontAsset != null
                ? TMP_Settings.defaultFontAsset
                : Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");

        public static GameObject CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        public static Image CreatePanel(string name, Transform parent, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = color;
            return img;
        }

        public static void Stretch(RectTransform rect, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        public static VerticalLayoutGroup AddVerticalLayout(GameObject go, int padding = 0, float spacing = 8f,
            TextAnchor alignment = TextAnchor.UpperLeft, bool fitHeight = false)
        {
            var layout = go.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.spacing = spacing;
            layout.childAlignment = alignment;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            if (fitHeight)
            {
                var fitter = go.AddComponent<ContentSizeFitter>();
                fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            }
            return layout;
        }

        public static HorizontalLayoutGroup AddHorizontalLayout(GameObject go, int padding = 0, float spacing = 8f,
            TextAnchor alignment = TextAnchor.MiddleLeft, bool forceExpandWidth = false)
        {
            var layout = go.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.spacing = spacing;
            layout.childAlignment = alignment;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = forceExpandWidth;
            layout.childForceExpandHeight = false;
            return layout;
        }

        public static LayoutElement SetLayout(GameObject go, float minWidth = -1f, float prefWidth = -1f,
            float flexWidth = -1f, float minHeight = -1f, float prefHeight = -1f, float flexHeight = -1f)
        {
            var le = go.GetComponent<LayoutElement>();
            if (le == null) le = go.AddComponent<LayoutElement>();
            if (minWidth >= 0f) le.minWidth = minWidth;
            if (prefWidth >= 0f) le.preferredWidth = prefWidth;
            if (flexWidth >= 0f) le.flexibleWidth = flexWidth;
            if (minHeight >= 0f) le.minHeight = minHeight;
            if (prefHeight >= 0f) le.preferredHeight = prefHeight;
            if (flexHeight >= 0f) le.flexibleHeight = flexHeight;
            return le;
        }

        public static TMP_Text CreateText(string name, Transform parent, string value, float fontSize,
            Color color, FontStyles style = FontStyles.Normal, TextAlignmentOptions alignment = TextAlignmentOptions.TopLeft,
            bool richText = true, bool wordWrap = true)
        {
            var go = CreateRect(name, parent);
            var text = go.AddComponent<TextMeshProUGUI>();
            var font = DefaultFont;
            if (font != null) text.font = font;
            text.text = value ?? string.Empty;
            text.fontSize = fontSize;
            text.color = color;
            text.fontStyle = style;
            text.alignment = alignment;
            text.richText = richText;
            text.enableWordWrapping = wordWrap;
            text.raycastTarget = false;
            return text;
        }

        public static GameObject CreateBadge(Transform parent, string label, Color bgColor, float minWidth = 72f)
        {
            var img = CreatePanel(label + " Badge", parent, bgColor);
            var h = AddHorizontalLayout(img.gameObject, padding: 6, spacing: 0, alignment: TextAnchor.MiddleCenter);
            h.padding = new RectOffset(8, 8, 3, 3);
            SetLayout(img.gameObject, minWidth: minWidth, prefHeight: 22f, minHeight: 22f, flexWidth: 0f, flexHeight: 0f);
            CreateText("Text", img.transform, label, 11f, DemoTheme.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center, richText: false, wordWrap: false);
            return img.gameObject;
        }

        public static Button CreateButton(Transform parent, string caption, UnityAction onClick,
            Color? bgColor = null, float minWidth = -1f, float height = 30f, float fontSize = 13f)
        {
            var img = CreatePanel(caption + " Button", parent, bgColor ?? DemoTheme.ButtonBg);
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.16f, 1.16f, 1.2f, 1f);
            colors.pressedColor = new Color(0.84f, 0.9f, 1f, 1f);
            colors.selectedColor = colors.normalColor;
            colors.fadeDuration = 0.08f;
            btn.colors = colors;
            if (onClick != null) btn.onClick.AddListener(onClick);

            var layout = AddHorizontalLayout(img.gameObject, padding: 0, spacing: 0, alignment: TextAnchor.MiddleCenter);
            layout.padding = new RectOffset(10, 10, 4, 4);
            SetLayout(img.gameObject, minWidth: minWidth, prefHeight: height, minHeight: height, flexWidth: 0f, flexHeight: 0f);

            CreateText("Label", img.transform, caption, fontSize, DemoTheme.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center, richText: false, wordWrap: false);
            return btn;
        }

        public static (ScrollRect scroll, RectTransform content) CreateScrollView(string name, Transform parent,
            int contentPadding = 8, float contentSpacing = 10f, Color? bgColor = null)
        {
            var root = CreatePanel(name, parent, bgColor ?? Color.clear);
            var scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32f;

            var viewport = CreateRect("Viewport", root.transform);
            viewport.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.005f);
            viewport.AddComponent<RectMask2D>();
            var viewportRect = viewport.GetComponent<RectTransform>();
            Stretch(viewportRect, right: 10f);

            var content = CreateRect("Content", viewport.transform);
            var contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = new Vector2(0f, 0f);
            AddVerticalLayout(content, padding: contentPadding, spacing: contentSpacing, fitHeight: true);

            var scrollbarGo = CreatePanel("Scrollbar Vertical", root.transform, new Color(0f, 0f, 0f, 0.25f));
            var scrollbarRect = scrollbarGo.GetComponent<RectTransform>();
            scrollbarRect.anchorMin = new Vector2(1f, 0f);
            scrollbarRect.anchorMax = new Vector2(1f, 1f);
            scrollbarRect.pivot = new Vector2(1f, 0.5f);
            scrollbarRect.anchoredPosition = Vector2.zero;
            scrollbarRect.sizeDelta = new Vector2(6f, 0f);

            var slidingArea = CreateRect("Sliding Area", scrollbarGo.transform);
            Stretch(slidingArea.GetComponent<RectTransform>());

            var handleImg = CreatePanel("Handle", slidingArea.transform, new Color(0.42f, 0.55f, 0.72f, 0.75f));
            Stretch(handleImg.rectTransform);

            var scrollbar = scrollbarGo.gameObject.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handleImg.rectTransform;
            scrollbar.targetGraphic = handleImg;

            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            scroll.verticalScrollbarSpacing = 2f;

            return (scroll, contentRect);
        }

        public static TMP_InputField CreateInputField(string name, Transform parent, string initialText,
            string placeholderText, bool multiline = false, bool readOnly = false, float fontSize = 13f,
            float prefHeight = 32f)
        {
            var bg = CreatePanel(name, parent, DemoTheme.InputBg);
            bg.gameObject.SetActive(false);
            SetLayout(bg.gameObject, minHeight: prefHeight, prefHeight: prefHeight, flexWidth: 1f);

            var input = bg.gameObject.AddComponent<TMP_InputField>();

            var textArea = CreateRect("Text Area", bg.transform);
            var areaRect = textArea.GetComponent<RectTransform>();
            Stretch(areaRect, left: 8f, bottom: 6f, right: 8f, top: 6f);
            textArea.AddComponent<RectMask2D>();

            var placeholder = CreateText("Placeholder", textArea.transform, placeholderText, fontSize,
                DemoTheme.TextMuted, FontStyles.Italic, multiline ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft,
                richText: false, wordWrap: multiline);
            Stretch(placeholder.rectTransform);

            var textComp = CreateText("Text", textArea.transform, string.Empty, fontSize,
                readOnly ? DemoTheme.TextSecondary : DemoTheme.TextPrimary, FontStyles.Normal,
                multiline ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft,
                richText: false, wordWrap: multiline);
            Stretch(textComp.rectTransform);

            // 必须先绑定 textComponent 和 placeholder，再设置 fontAsset（内部会调用 SetGlobalFontAsset 解引用 textComponent）。
            input.textViewport = areaRect;
            input.textComponent = textComp;
            input.placeholder = placeholder;
            var font = DefaultFont;
            if (font != null) input.fontAsset = font;

            input.lineType = multiline ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
            input.readOnly = readOnly;
            input.richText = false;
            input.caretColor = DemoTheme.Accent;
            input.selectionColor = new Color(0.22f, 0.74f, 0.97f, 0.28f);
            input.text = initialText ?? string.Empty;

            bg.gameObject.SetActive(true);
            return input;
        }

        /// <summary>
        /// 创建一个携带指定宿主（<see cref="TextPipelineUGUI"/> 或 <see cref="TextPipeline"/>）的文本展示对象。
        /// 预处理组件会在激活前以**刻意逆序**方式挂载，以演示 <c>Source Sequence</c> 控制实际执行顺序。
        /// </summary>
        public static (ITextPipeline pipeline, TMP_Text text, DemoVariablesSource variables) CreatePipelineHost(
            string name, Transform parent, bool useUGUI, bool attachSources, string initialPlayerName,
            float fontSize = 22f, float minHeight = 46f)
        {
            var go = CreateRect(name, parent);
            go.SetActive(false);

            DemoVariablesSource variables = null;
            if (attachSources)
            {
                // 必须在 Awake / 首次扫描之前挂载所有 ITextSource，且刻意先挂 Markup 再挂 Variables。
                go.AddComponent<DemoMarkupSource>();
                variables = go.AddComponent<DemoVariablesSource>();
                variables.playerName = initialPlayerName ?? "Ada";
            }

            TMP_Text tmp;
            ITextPipeline pipeline;
            if (useUGUI)
            {
                var ugui = go.AddComponent<TextPipelineUGUI>();
                ugui.processTextOnEnable = false;
                tmp = ugui;
                pipeline = ugui;
            }
            else
            {
                tmp = go.AddComponent<TextMeshProUGUI>();
                var component = go.AddComponent<PipelineComponent>();
                component.processTextOnEnable = false;
                component.textMesh = tmp;
                pipeline = component;
            }

            var font = DefaultFont;
            if (font != null) tmp.font = font;
            tmp.fontSize = fontSize;
            tmp.color = DemoTheme.TextPrimary;
            tmp.enableWordWrapping = true;
            tmp.alignment = TextAlignmentOptions.TopLeft;
            // TextPipelineUGUI 重写了 text setter，在未激活时赋值仍会排入 pending 队列并触发空字符串预处理。
            if (!useUGUI)
                tmp.text = string.Empty;

            SetLayout(go, minHeight: minHeight, flexWidth: 1f);
            go.SetActive(true);

            return (pipeline, tmp, variables);
        }

        public static GameObject CreateCard(string name, Transform parent, string title, string description,
            string badgeLabel, Color badgeColor, out GameObject headerActions)
        {
            var card = CreatePanel(name, parent, DemoTheme.Card);
            AddVerticalLayout(card.gameObject, padding: 12, spacing: 8, fitHeight: false);

            var header = CreateRect("Header", card.transform);
            AddHorizontalLayout(header, padding: 0, spacing: 8, alignment: TextAnchor.MiddleLeft);

            var titleText = CreateText("Title", header.transform, title, 15f, DemoTheme.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);
            titleText.overflowMode = TextOverflowModes.Ellipsis;
            SetLayout(titleText.gameObject, minWidth: 0f, flexWidth: 1f, minHeight: 24f);

            CreateBadge(header.transform, badgeLabel, badgeColor);

            headerActions = CreateRect("Actions", header.transform);
            AddHorizontalLayout(headerActions, padding: 0, spacing: 6, alignment: TextAnchor.MiddleRight);

            if (!string.IsNullOrEmpty(description))
            {
                CreateText("Description", card.transform, description, 12.5f, DemoTheme.TextSecondary,
                    FontStyles.Normal, TextAlignmentOptions.TopLeft, richText: true, wordWrap: true);
            }

            return card.gameObject;
        }
    }
}
