using TMPro;

namespace TextPipeline
{
    /// <summary>挂载组件和 TMP 派生组件共用的文本与播放控制入口。</summary>
    public interface ITextPipeline
    {
        TMP_Text textMesh { get; }
        string OriginalText { get; }
        /// <exception cref="System.ObjectDisposedException">宿主已销毁，母本保持不变。</exception>
        string SetOriginalText(string text, bool withPreProcessing = true, bool withPostProcessing = true);
        void SetOriginalTextSimply(string text);
        void Refresh();
        /// <summary>动画播放倍率，默认为 1。设为 0 时动画时间停止推进。</summary>
        /// <exception cref="System.ArgumentOutOfRangeException">倍率为负数、NaN 或无穷大。</exception>
        float PlaybackSpeed { get; set; }
        /// <summary>是否按每个字符的实际字号与参考字号的比例缩放效果位移。</summary>
        bool UseDynamicScaling { get; set; }
        /// <summary>动态缩放的参考字号，默认为 40；此字号下保持原始位移。</summary>
        /// <exception cref="System.ArgumentOutOfRangeException">参考字号非正数、NaN 或无穷大。</exception>
        float ReferenceFontSize { get; set; }
        void StopEffects();
        /// <summary>立即呈现当前入场或退场的终态，持续效果继续播放。</summary>
        void SkipEffects();
        bool Redraw();
    }
}
