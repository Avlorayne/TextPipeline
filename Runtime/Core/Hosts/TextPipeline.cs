using System;
using System.Collections.Generic;
using System.Linq;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline
{
    public class TextPipeline : MonoBehaviour, ITextPipeline
    {
        private static TextPipelineSettings Settings => TextPipelineSettings.Instance;

        [SerializeField, Tooltip("文本母本，Editor 保存时与 TMP 中 Text 内容同步")]
        private string originalText = string.Empty;

        public string OriginalText
        {
            get => originalText;
            private set
            {
                SetOriginalText(value);
                OnOriginalTextChange?.Invoke(value);
            }
        }

        [Tooltip("在组件开启时处理文本")] public bool processTextOnEnable = true;

        public TMP_Text textMesh;
        TMP_Text ITextPipeline.textMesh => textMesh;
        private ITextSource[] _textSources;
        [SerializeField] private EffectScaling effectScaling = new();
        private readonly TextPipelinePostprocessor _postprocessor = new();
        private long _request;

        private string _textCache;
        public Action<string> OnOriginalTextChange;


        void Awake()
        {
            FindAllComponents();
        }

        void OnEnable()
        {
            FindAllComponents();
            if (processTextOnEnable)
                SetOriginalText(originalText, withPreProcessing: true, withPostProcessing: true);
        }

        void OnDisable()
        {
            ++_request;
            _postprocessor.Interrupt(InterruptReason.Disable);
        }

        void OnDestroy()
        {
            ++_request;
            _postprocessor.Dispose();
        }

        /// <summary>
        /// 外部请求注入，设置后会立即开始文本处理并显示
        /// </summary>
        /// <param name="text">注入文本</param>
        public void SetOriginalTextSimply(string text)
        {
            SetOriginalText(text);
        }

        /// <summary>
        /// 外部请求刷新处理，文本从TMP获取
        /// </summary>
        public void Refresh()
        {
            SetOriginalText(originalText);
        }

        /// <summary>
        /// 外部请求注入文本，设置后会开始文本处理
        /// </summary>
        /// <param name="text">注入文本</param>
        /// <param name="withPreProcessing">是否在设置后对文本进行预处理</param>
        /// <param name="withPostProcessing">是否在设置后对文本进行后处理</param>
        public string SetOriginalText(
            string text,
            bool withPreProcessing = true,
            bool withPostProcessing = true)
        {
            if (this == null) throw new ObjectDisposedException(nameof(TextPipeline));

            long request = ++_request;
            if (_textSources == null || textMesh == null)
                FindAllComponents();

            originalText = text ?? string.Empty;
            _textCache = originalText;

#if UNITY_EDITOR
            temporaryTexts.Clear();
            AddTemporaryResult("First Text", _textCache);
#endif

            if (withPreProcessing && _textSources != null)
                Preprocess(request);

            if (request == _request)
                _postprocessor.Process(this, _textCache, SetTextAndUpdate, withPostProcessing, effectScaling);

            return _textCache;
        }

        private void Preprocess(long request)
        {
            using var sample = TextPipelinePostprocessor.Preprocess.Auto();
            foreach (var source in _textSources)
            {
                if (source == null) continue;
                var result = source.PreProcess(_textCache);
                if (request != _request) return;
                _textCache = result ?? string.Empty;
#if UNITY_EDITOR
                AddTemporaryResult(source.GetType().Name, _textCache);
#endif
            }
        }

        private void SetTextAndUpdate(string text)
        {
            textMesh.text = text;
            textMesh.ForceMeshUpdate();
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

        public void StopEffects() => _postprocessor.Interrupt(InterruptReason.Replace);
        public void SkipEffects() => _postprocessor.Interrupt(InterruptReason.Skip);
        public bool Redraw() => _postprocessor.Redraw();

        private void FindAllComponents()
        {
            textMesh ??= GetComponentInChildren<TMP_Text>();

            if (_textSources != null) return;
            var components = GetComponentsInChildren<Component>(true);

            var sources = components.OfType<ITextSource>().ToArray();
            foreach (var source in sources) source.TextPipeline = this;

            _textSources = SortSources(sources);
        }

        private ITextSource[] SortSources(ITextSource[] sources)
        {
            if (sources == null || sources.Length == 0) return Array.Empty<ITextSource>();
            return sources.OrderBy(t => Settings.TextSources[t.GetType()]).ToArray();
        }


#if UNITY_EDITOR
        void OnValidate()
        {
            textMesh ??= GetComponentInChildren<TMP_Text>();
            if (textMesh != null && string.IsNullOrEmpty(originalText))
                originalText = textMesh.text;
        }

        [Serializable]
        struct TemporaryResult
        {
            public string pipelineTool;
            public string result;
        }

        [SerializeField, InspectorReadOnly] List<TemporaryResult> temporaryTexts = new();

        void AddTemporaryResult(string pipelineTool, string result)
            => temporaryTexts.Add(new TemporaryResult { pipelineTool = pipelineTool, result = result });
#endif
    }
}
