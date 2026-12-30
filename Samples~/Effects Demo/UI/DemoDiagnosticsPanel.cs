using System;
using System.Text;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>Playground 专用的只读诊断与 AST 摘要面板。</summary>
    internal sealed class DemoDiagnosticsPanel : IDisposable
    {
        private readonly TMP_Text _summaryText;
        private readonly TMP_Text _bodyText;
        private readonly StringBuilder _builder = new(512);
        private TextMeshProUGUI _preview;

        public DemoDiagnosticsPanel(Transform parent)
        {
            var box = DemoUiFactory.CreatePanel("Diagnostics Panel", parent, DemoTheme.Surface);
            DemoUiFactory.AddVerticalLayout(box.gameObject, padding: 10, spacing: 6);
            DemoUiFactory.SetLayout(box.gameObject, minHeight: 152f, prefHeight: 168f, flexHeight: 0f);

            var header = DemoUiFactory.CreateRect("Header", box.transform);
            DemoUiFactory.AddHorizontalLayout(header, spacing: 8);
            var title = DemoUiFactory.CreateText("Title", header.transform,
                "PARSE DIAGNOSTICS & AST INSPECTOR", 11.5f, DemoTheme.Accent, FontStyles.Bold,
                TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);
            DemoUiFactory.SetLayout(title.gameObject, flexWidth: 1f);

            _summaryText = DemoUiFactory.CreateText("Summary", header.transform,
                "Ready", 11.5f, DemoTheme.SuccessText, FontStyles.Bold,
                TextAlignmentOptions.MidlineRight, richText: true, wordWrap: false);

            var (scroll, content) = DemoUiFactory.CreateScrollView("Diagnostics Scroll", box.transform,
                contentPadding: 6, contentSpacing: 4, bgColor: DemoTheme.InputBg);
            DemoUiFactory.SetLayout(scroll.gameObject, minHeight: 108f, flexHeight: 1f);

            _bodyText = DemoUiFactory.CreateText("Body", content,
                "Click Apply or load a preset to inspect preprocessing, AST counts, and diagnostics.",
                12f, DemoTheme.TraceText, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                richText: true, wordWrap: true);
        }

        public void Inspect(string rawInput, string preprocessed, TMP_Text display, string runtimeError = null)
        {
            var formalised = display.text;
            SemanticModel analysis = null;
            try
            {
                analysis = AnalysePreview(preprocessed, display);
            }
            catch (Exception ex)
            {
                runtimeError ??= "Analysis preview: " + ex.Message;
            }

            int blocks = 0, markers = 0, contents = 0;
            if (analysis != null)
                CountNodes(analysis.Tree.Root, out blocks, out markers, out contents);

            int diagCount = analysis?.Diagnostics.Count ?? 0;
            if (!string.IsNullOrEmpty(runtimeError))
                _summaryText.text = "<color=#FDA4AF>RUNTIME ERROR</color>";
            else if (analysis == null)
                _summaryText.text = "Preview unavailable";
            else if (diagCount > 0)
                _summaryText.text = $"<color=#FCD34D>{diagCount} diagnostic(s)</color>  |  B:{blocks} M:{markers} C:{contents}";
            else
                _summaryText.text = $"<color=#5EEAD4>OK</color>  |  B:{blocks} M:{markers} C:{contents}";

            _builder.Clear();
            if (!string.IsNullOrEmpty(runtimeError))
            {
                _builder.Append("<color=#FDA4AF><b>Runtime Exception:</b> ")
                    .Append(EscapeRichText(runtimeError)).Append("</color>\n\n");
            }

            if (diagCount > 0)
            {
                _builder.Append("<color=#FCD34D><b>Diagnostics:</b></color>\n");
                for (int i = 0; i < diagCount; i++)
                {
                    var d = analysis.Diagnostics[i];
                    _builder.Append("  - [").Append(d.Kind).Append("] @ ")
                        .Append(d.StartIndex).Append("..").Append(d.EndIndex).Append(": ")
                        .Append(EscapeRichText(d.Message)).Append('\n');
                }
                _builder.Append('\n');
            }

            if (preprocessed != rawInput)
            {
                _builder.Append("<color=#94A3B8><b>After Sources:</b></color> ")
                    .Append(EscapeRichText(preprocessed)).Append('\n');
            }

            _builder.Append("<color=#94A3B8><b>FormalisedText (TMP):</b></color> ")
                .Append(EscapeRichText(formalised ?? string.Empty));

            _bodyText.text = _builder.ToString();
        }

        public void Dispose()
        {
            if (_preview != null)
            {
                UnityEngine.Object.Destroy(_preview.gameObject);
                _preview = null;
            }
        }

        private SemanticModel AnalysePreview(string source, TMP_Text display)
        {
            if (_preview == null)
            {
                var go = DemoUiFactory.CreateRect("Analysis Preview", _summaryText.transform);
                _preview = go.AddComponent<TextMeshProUGUI>();
                _preview.enabled = false;
            }

            _preview.font = display.font;
            _preview.spriteAsset = display.spriteAsset;
            _preview.richText = display.richText;
            _preview.parseCtrlCharacters = display.parseCtrlCharacters;
            _preview.enableWordWrapping = false;
            _preview.overflowMode = TextOverflowModes.Overflow;
            return TextInfoMarkupParser.Analyse(source, _preview.GetTextInfo(source)).Model;
        }

        private static void CountNodes(BlockNode node, out int blocks, out int markers, out int contents)
        {
            blocks = 0;
            markers = 0;
            contents = 0;
            foreach (var child in node.Children)
            {
                switch (child)
                {
                    case BlockNode childBlock:
                        blocks++;
                        CountNodes(childBlock, out int cb, out int cm, out int cc);
                        blocks += cb;
                        markers += cm;
                        contents += cc;
                        break;
                    case SingleMarkerNode:
                        markers++;
                        break;
                    case ContentNode:
                        contents++;
                        break;
                }
            }
        }

        private static string EscapeRichText(string value)
            => string.IsNullOrEmpty(value) ? string.Empty : value.Replace("<", "&lt;").Replace(">", "&gt;");
    }
}
