using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>示例运行日志的分类标签，便于在 Execution Trace 面板快速区分来源。</summary>
    public enum DemoTraceCategory
    {
        System,
        Source,
        Sink,
        Lifetime,
        Diagnostic
    }

    /// <summary>
    /// 示例工程的运行时跟踪缓冲与事件总线。
    /// 使用有界队列防止长时播放产生无限内存增长，并可按需同步输出到 Unity Console。
    /// </summary>
    public static class DemoTrace
    {
        private const int DefaultCapacity = 120;

        private static readonly List<string> Lines = new(DefaultCapacity);
        private static float _startedAt;
        private static string _cachedText = string.Empty;
        private static bool _dirty;

        public static bool LogToConsole { get; set; }
        public static event Action Changed;

        public static string Text
        {
            get
            {
                if (_dirty)
                {
                    _cachedText = string.Join("\n", Lines);
                    _dirty = false;
                }
                return _cachedText;
            }
        }

        public static int LineCount => Lines.Count;

        public static void Clear()
        {
            Lines.Clear();
            _startedAt = Time.realtimeSinceStartup;
            _cachedText = string.Empty;
            _dirty = false;
            Changed?.Invoke();
        }

        public static void Record(string message, DemoTraceCategory category = DemoTraceCategory.Sink)
        {
            if (Lines.Count >= DefaultCapacity)
                Lines.RemoveAt(0);

            var tag = category switch
            {
                DemoTraceCategory.System => "SYS ",
                DemoTraceCategory.Source => "SRC ",
                DemoTraceCategory.Sink => "SINK",
                DemoTraceCategory.Lifetime => "LIFE",
                DemoTraceCategory.Diagnostic => "DIAG",
                _ => "INFO"
            };

            Lines.Add($"+{Time.realtimeSinceStartup - _startedAt:0.00}s [{tag}] {message}");
            _dirty = true;
            Changed?.Invoke();

            if (LogToConsole)
                Debug.Log($"[Effects Demo][{tag.Trim()}] {message}");
        }
    }

    /// <summary>
    /// 动态记录任意 <c>LifetimeSink</c> 实例的编号、启动次数、累计存活时长与运行状态。
    /// 相比旧示例硬编码 <c>scope 0</c> / <c>scope 1</c>，这里支持任意标签动态登记，并按脏标记构建展示文本。
    /// </summary>
    public static class DemoLifetimeTracker
    {
        private struct Entry
        {
            public int InstanceId;
            public int Run;
            public float Age;
            public bool Running;
        }

        private static readonly List<string> Order = new();
        private static readonly Dictionary<string, Entry> Entries = new(StringComparer.Ordinal);
        private static readonly StringBuilder Builder = new(256);
        private static string _cachedSummary = "No lifetime instances active yet.";
        private static bool _dirty;

        public static int Version { get; private set; }

        public static void Clear()
        {
            Order.Clear();
            Entries.Clear();
            _cachedSummary = "No lifetime instances active yet.";
            _dirty = false;
            Version++;
        }

        public static void MarkAllStopped()
        {
            for (var i = 0; i < Order.Count; i++)
            {
                var key = Order[i];
                var entry = Entries[key];
                if (!entry.Running) continue;
                entry.Running = false;
                Entries[key] = entry;
            }
            MarkDirty();
        }

        public static void Report(string label, int instanceId, int run, float age, bool running)
        {
            if (string.IsNullOrEmpty(label))
                label = "default";

            if (!Entries.ContainsKey(label))
                Order.Add(label);

            Entries[label] = new Entry
            {
                InstanceId = instanceId,
                Run = run,
                Age = age,
                Running = running
            };
            MarkDirty();
        }

        public static string BuildSummary()
        {
            if (!_dirty) return _cachedSummary;

            if (Order.Count == 0)
            {
                _cachedSummary = "No lifetime instances active yet.";
                _dirty = false;
                return _cachedSummary;
            }

            Builder.Clear();
            for (var i = 0; i < Order.Count; i++)
            {
                var label = Order[i];
                var entry = Entries[label];
                if (i > 0) Builder.Append('\n');

                var status = entry.Running ? "<color=#5EEAD4>RUNNING</color>" : "<color=#FDA4AF>STOPPED</color>";
                Builder.Append("<b>").Append(label).Append("</b>  #")
                    .Append(entry.InstanceId)
                    .Append("   run ").Append(entry.Run)
                    .Append("   age ").Append(entry.Age.ToString("0.0")).Append("s   ")
                    .Append(status);
            }

            _cachedSummary = Builder.ToString();
            _dirty = false;
            return _cachedSummary;
        }

        private static void MarkDirty()
        {
            _dirty = true;
            Version++;
        }
    }
}
