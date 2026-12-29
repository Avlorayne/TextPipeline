using TMPro;

namespace TextPipeline
{
    /// <summary>挂载组件和 TMP 派生组件共用的文本与播放控制入口。</summary>
    public interface ITextPipeline
    {
        TMP_Text textMesh { get; }
        string OriginalText { get; }
        string SetOriginalText(string text, bool withPreProcessing = true, bool withPostProcessing = true);
        void SetOriginalTextSimply(string text);
        void Refresh();
        void StopEffects();
        void SkipEffects();
        bool Redraw();
    }
}
