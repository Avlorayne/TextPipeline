using System;
using System.Collections.Generic;

namespace TextPipeline.Postprocess
{
    /// <summary>Shared by all aliases of one sink type in one registration batch.</summary>
    public sealed class MarkupDeclaration
    {
        private readonly IReadOnlyDictionary<string, ExecutionMode> _defaultModes;

        public Type SinkType { get; }
        public IReadOnlyList<string> Names { get; }
        public IReadOnlyList<Property> Properties { get; }
        public IReadOnlyList<Method> Methods { get; }

        internal MarkupDeclaration(Type type, string[] names, IReadOnlyDictionary<string, ExecutionMode> defaultModes,
            Property[] properties, Method[] methods)
        {
            SinkType = type;
            Names = Array.AsReadOnly(names);
            _defaultModes = defaultModes;
            Properties = Array.AsReadOnly(properties);
            Methods = Array.AsReadOnly(methods);
        }

        /// <summary>Returns the default execution mode for a name in <see cref="Names"/>.</summary>
        public ExecutionMode GetDefaultMode(string name) => _defaultModes[name];

        public Property? FindProperty(string name)
        {
            for (int i = 0; i < Properties.Count; i++)
                if (Properties[i].Name == name) return Properties[i];
            return null;
        }

        public Method? FindMethod(string name)
        {
            for (int i = 0; i < Methods.Count; i++)
                if (Methods[i].Name == name) return Methods[i];
            return null;
        }

        public readonly struct Property
        {
            public string Name { get; }
            public MarkupDataType DataType { get; }
            public bool AllowDefault { get; }
            public Func<object, object> Getter { get; }
            public Action<object, object> Setter { get; }

            internal Property(MarkupPropertyAttribute attribute, Func<object, object> getter,
                Action<object, object> setter)
            {
                Name = attribute.Name;
                DataType = attribute.DataType;
                AllowDefault = attribute.AllowDefault;
                Getter = getter;
                Setter = setter;
            }
        }

        public readonly struct Method
        {
            public string Name { get; }
            public IReadOnlyList<Parameter> Parameters { get; }
            public string SingleParameterName => Parameters.Count == 1 ? Parameters[0].Name : null;
            private readonly Action<object, object[]> _invoke;

            internal Method(string name, Parameter[] parameters, Action<object, object[]> invoke)
            {
                Name = name;
                Parameters = Array.AsReadOnly(parameters);
                _invoke = invoke;
            }

            public Parameter? FindParameter(string name)
            {
                if (name == null) return null;
                for (int i = 0; i < Parameters.Count; i++)
                    if (Parameters[i].Name == name) return Parameters[i];
                return null;
            }

            internal object[] CreateArguments()
            {
                if (Parameters.Count == 0) return Array.Empty<object>();
                var arguments = new object[Parameters.Count];
                for (int i = 0; i < arguments.Length; i++) arguments[i] = Parameters[i].DefaultValue;
                return arguments;
            }

            public void Invoke(object sink, object[] arguments)
            {
                if (arguments == null) throw new ArgumentNullException(nameof(arguments));
                if (arguments.Length != Parameters.Count)
                    throw new ArgumentException($"Incorrect argument count for {Name}.", nameof(arguments));
                _invoke(sink, arguments);
            }
        }

        public readonly struct Parameter
        {
            public int Position { get; }
            public Type ParameterType { get; }
            // Unannotated CLR parameters occupy a slot but cannot be addressed by markup.
            public string Name { get; }
            public MarkupDataType? DataType { get; }
            public bool AllowDefault { get; }
            public object DefaultValue { get; }

            internal Parameter(int position, Type type, MarkupParamAttribute attribute, object defaultValue)
            {
                Position = position;
                ParameterType = type;
                Name = attribute?.Name;
                DataType = attribute?.DataType;
                AllowDefault = attribute?.AllowDefault ?? true;
                DefaultValue = defaultValue;
            }
        }
    }
}
