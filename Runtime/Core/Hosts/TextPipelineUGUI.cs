using System;
using System.Collections.Generic;
using System.Linq;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline
{
    /// <summary>自带文本管线的 TMP UI 组件，不需要另外挂载 TextPipeline。</summary>
    [AddComponentMenu("UI/Text Pipeline (TMP)")]
    public class TextPipelineUGUI : TextMeshProUGUI, ITextPipeline
    {
        [SerializeField, TextArea(5, 10), Tooltip("文本母本，保留管线标签")]
        private string originalText = string.Empty;
        [SerializeField, HideInInspector] private bool hasOriginalText;
        [Tooltip("在组件开启时处理已保存的母本")] public bool processTextOnEnable = true;

        public string OriginalText => originalText;
        public TMP_Text textMesh => this;
        public Action<string> OnOriginalTextChange;

        public override string text
        {
            get => base.text;
            set => SetOriginalText(value);
        }

        [SerializeField] private EffectScaling effectScaling = new();
        private readonly TextPipelinePostprocessor _postprocessor = new();
        private ITextSource[] _textSources;
        private string _textCache;
        private bool _isProcessing;
        private bool _hasPendingText;
        private bool _pendingPreProcessing;
        private bool _pendingPostProcessing;

        private bool CanProcessText => m_isAwake && IsActive() && font != null && canvas != null;

        internal bool CanParseAuthoring => textPreprocessor == null && overflowMode != TextOverflowModes.Linked;

        internal int ParseAuthoring(string source)
        {
            base.text = source;
            ParseInputText();
            // textInfo.characterCount belongs to the last generated mesh.
            return m_totalCharacterCount;
        }

        // A callback may queue another update, disable the label or invalidate this mesh.
        internal bool CanBindGeneratedLayout =>
            !_hasPendingText && CanProcessText && !havePropertiesChanged && CanParseAuthoring;

        protected override void Awake()
        {
            base.Awake();
            EnsureOriginalText();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            EnsureOriginalText();
            if (_hasPendingText)
                ProcessPendingText();
            else if (processTextOnEnable)
                SetOriginalText(originalText);
        }

        protected override void OnDisable()
        {
            try { _postprocessor.Interrupt(InterruptReason.Disable); }
            finally { base.OnDisable(); }
        }

        protected override void OnDestroy()
        {
            try { _postprocessor.Dispose(); }
            finally { base.OnDestroy(); }
        }

        private void LateUpdate()
        {
            if (_hasPendingText && !_isProcessing && CanProcessText)
                ProcessPendingText();
        }

        private void EnsureOriginalText()
        {
            if (hasOriginalText) return;
            if (string.IsNullOrEmpty(originalText))
                originalText = base.text ?? string.Empty;
            hasOriginalText = true;
        }

        public void SetOriginalTextSimply(string input) => SetOriginalText(input);
        public void Refresh() => SetOriginalText(originalText);

        /// <summary>就绪时立即处理；未激活或处理重入时保留最新请求。</summary>
        public string SetOriginalText(string input, bool withPreProcessing = true, bool withPostProcessing = true)
        {
            if (this == null) throw new ObjectDisposedException(nameof(TextPipelineUGUI));

            input ??= string.Empty;
            bool changed = !hasOriginalText || originalText != input;
            originalText = input;
            hasOriginalText = true;
            _pendingPreProcessing = withPreProcessing;
            _pendingPostProcessing = withPostProcessing;
            _hasPendingText = true;

            if (_isProcessing)
                _postprocessor.Interrupt(InterruptReason.Replace);
            else if (CanProcessText)
                ProcessPendingText();
            else
            {
                _postprocessor.Interrupt(InterruptReason.Replace);
                base.text = input;
            }

            if (changed)
                OnOriginalTextChange?.Invoke(input);
            return _hasPendingText ? input : _textCache;
        }

        private void ProcessPendingText()
        {
            if (!_hasPendingText || _isProcessing || !CanProcessText) return;
            bool withPreProcessing = _pendingPreProcessing;
            bool withPostProcessing = _pendingPostProcessing;
            _hasPendingText = false;
            _isProcessing = true;
            try
            {
                FindSources();
                _textCache = originalText;
#if UNITY_EDITOR
                temporaryTexts.Clear();
                AddTemporaryResult("First Text", _textCache);
#endif
                if (withPreProcessing)
                {
                    using var sample = TextPipelinePostprocessor.Preprocess.Auto();
                    foreach (var source in _textSources)
                    {
                        if (source == null) continue;
                        _textCache = source.PreProcess(_textCache) ?? string.Empty;
#if UNITY_EDITOR
                        AddTemporaryResult(source.GetType().Name, _textCache);
#endif
                    }
                }

                if (!_hasPendingText && CanProcessText)
                    _postprocessor.Process(this, _textCache, SetTextAndUpdate, withPostProcessing, effectScaling);
            }
            finally
            {
                _isProcessing = false;
            }
        }

        private void SetTextAndUpdate(string displayText)
        {
            // Bypass only our override; TMP still manages input source and all dirty flags.
            base.text = displayText;
            ForceMeshUpdate();
        }

        private void FindSources()
        {
            if (_textSources != null) return;
            var sources = GetComponentsInChildren<Component>(true).OfType<ITextSource>().ToArray();
            foreach (var source in sources)
                source.TextPipeline = this;
            _textSources = sources.Length == 0
                ? Array.Empty<ITextSource>()
                : sources.OrderBy(source => TextPipelineSettings.Instance.TextSources[source.GetType()]).ToArray();
        }

        /// <inheritdoc />
        public float PlaybackSpeed
        {
            get => _postprocessor.PlaybackSpeed;
            set => _postprocessor.PlaybackSpeed = value;
        }

        /// <inheritdoc />
        public bool UseDynamicScaling
        {
            get => effectScaling.useDynamicScaling;
            set => effectScaling.useDynamicScaling = value;
        }

        /// <inheritdoc />
        public float ReferenceFontSize
        {
            get => effectScaling.ReferenceFontSize;
            set => effectScaling.ReferenceFontSize = value;
        }

        /// <summary>停止效果而保持文字可见；Refresh 可以重新启动效果。</summary>
        public void StopEffects() => _postprocessor.Interrupt(InterruptReason.Replace);
        public void SkipEffects() => _postprocessor.Interrupt(InterruptReason.Skip);
        public bool Redraw() => _postprocessor.Redraw();

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            EnsureOriginalText();
        }

        [Serializable]
        private struct TemporaryResult
        {
            public string pipelineTool;
            public string result;
        }

        [SerializeField, InspectorReadOnly] private List<TemporaryResult> temporaryTexts = new();

        private void AddTemporaryResult(string pipelineTool, string result)
            => temporaryTexts.Add(new TemporaryResult { pipelineTool = pipelineTool, result = result });
#endif
    }
}
