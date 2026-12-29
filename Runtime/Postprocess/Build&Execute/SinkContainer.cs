using System;
using System.Collections.Generic;

namespace TextPipeline.Postprocess
{
    /// <summary>Owns the instances for one bound document on one TMP host.</summary>
    internal sealed class SinkContainer : IDisposable
    {
        private readonly Dictionary<(Type Type, int Scope, ExecutionMode Mode), ITextSink> _instances = new();
        private readonly HashSet<ITextSink> _owned = new(IdentityComparer<ITextSink>.Instance);
        private readonly Func<Type, ITextSink> _create;
        private bool _disposed;

        internal SinkContainer(Func<Type, ITextSink> create)
        {
            _create = create ?? throw new ArgumentNullException(nameof(create));
        }

        internal ITextSink GetOrCreate(Type type, int scope, ExecutionMode mode)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SinkContainer));
            if (type == null) throw new ArgumentNullException(nameof(type));

            var key = (type, scope, mode);
            if (_instances.TryGetValue(key, out var existing)) return existing;

            var sink = _create(type);
            if (sink != null && _owned.Contains(sink))
                throw new InvalidOperationException("A sink cannot belong to multiple instance keys.");
            if (sink == null || sink.GetType() != type)
            {
                sink?.Dispose();
                throw new InvalidOperationException($"Expected an instance of {type}.");
            }

            _instances.Add(key, sink);
            _owned.Add(sink);
            return sink;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            List<Exception> errors = null;
            foreach (var sink in _instances.Values)
            {
                try { sink.Dispose(); }
                catch (Exception e) { (errors ??= new List<Exception>()).Add(e); }
            }

            _instances.Clear();
            _owned.Clear();
            if (errors != null) throw new AggregateException(errors);
        }
    }
}
