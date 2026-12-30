using System;
using TextPipeline.Postprocess;

namespace TextPipeline
{
    /// <summary>
    /// 为 <see cref="ITextSink"/> 声明其在文本语法中的标签名和默认执行阶段。
    /// 例如 <c>[Markup("wave")]</c> 对应 <c>&lt;wave&gt;...&lt;/wave&gt;</c>。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class MarkupAttribute : Attribute
    {
        internal string Name { get; }
        public ExecutionMode DefaultMode { get; }

        public MarkupAttribute(string name) : this(name, ExecutionMode.Persistence) { }

        public MarkupAttribute(string name, ExecutionMode defaultMode)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("标记名不能为空。", nameof(name));
            Name = name;
            DefaultMode = defaultMode;
        }
    }
}
