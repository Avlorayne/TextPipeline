using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using UnityEngine;

namespace TextPipeline.Postprocess
{
    public static class MarkupRegistry
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // Both indexes are published together. Readers never observe a partially built batch.
        internal sealed class Batch
        {
            private readonly Dictionary<string, MarkupDeclaration> _names = new(StringComparer.Ordinal);
            private readonly Dictionary<Type, MarkupDeclaration> _types = new();

            internal Batch(IEnumerable<Assembly> assemblies)
            {
                foreach (var assembly in assemblies)
                {
                    if (assembly == null || assembly.IsDynamic) continue;
                    foreach (var type in GetLoadableTypes(assembly))
                    {
                        if (type.IsAbstract || type.ContainsGenericParameters ||
                            !typeof(ITextSink).IsAssignableFrom(type) || _types.ContainsKey(type)) continue;

                        var names = new List<string>();
                        var defaultModes = new Dictionary<string, ExecutionMode>(StringComparer.Ordinal);
                        foreach (var attribute in type.GetCustomAttributes<MarkupAttribute>(false))
                        {
                            if (!ValidName(attribute.Name))
                            {
                                Debug.LogError($"Invalid markup name \"{attribute.Name}\" on {type.FullName}.");
                                continue;
                            }
                            if (!Enum.IsDefined(typeof(ExecutionMode), attribute.DefaultMode))
                            {
                                Debug.LogError($"Invalid default mode \"{attribute.DefaultMode}\" for markup \"{attribute.Name}\" on {type.FullName}.");
                                continue;
                            }
                            if (_names.TryGetValue(attribute.Name, out var previous))
                                throw new InvalidOperationException(
                                    $"Duplicate markup '{attribute.Name}' on {previous.SinkType} and {type}.");
                            if (!defaultModes.TryAdd(attribute.Name, attribute.DefaultMode))
                                throw Duplicate(type, "markup", attribute.Name);
                            names.Add(attribute.Name);
                        }
                        if (names.Count == 0) continue;

                        var declaration = new MarkupDeclaration(type, names.ToArray(), defaultModes,
                            RegisterProperties(type), RegisterMethods(type));
                        _types.Add(type, declaration);
                        foreach (string name in names) _names.Add(name, declaration);
                    }
                }
            }

            internal MarkupDeclaration Find(string name) => _names.GetValueOrDefault(name);
            internal MarkupDeclaration Find(Type type) => _types.GetValueOrDefault(type);
        }

        private static volatile Batch _current = new(Array.Empty<Assembly>());
        internal static Batch Current => _current;

        public static MarkupDeclaration Find(string name) => Current.Find(name);
        public static MarkupDeclaration Find(Type type) => Current.Find(type);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterMarkups()
        {
            string runtime = typeof(ITextSink).Assembly.GetName().Name;
            RegisterMarkups(AppDomain.CurrentDomain.GetAssemblies().Where(assembly =>
                !assembly.IsDynamic && (assembly.GetName().Name == "Assembly-CSharp" ||
                                        assembly.GetName().Name == runtime)));
        }

        public static void RegisterMarkups(IEnumerable<Assembly> assemblies)
        {
            if (assemblies == null) throw new ArgumentNullException(nameof(assemblies));
            _current = new Batch(assemblies);
        }

        private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Where(type => type != null); }
        }

        private static InvalidOperationException Duplicate(Type type, string kind, string name) =>
            new($"Duplicate {kind} '{name}' on {type}.");

        private static MarkupDeclaration.Property[] RegisterProperties(Type type)
        {
            var properties = new List<MarkupDeclaration.Property>();
            foreach (var property in type.GetProperties(Members))
            {
                var attribute = property.GetCustomAttribute<MarkupPropertyAttribute>();
                if (attribute == null) continue;
                if (!ValidName(attribute.Name) || property.GetIndexParameters().Length != 0 ||
                    property.GetGetMethod(true) == null || property.GetSetMethod(true) == null ||
                    !attribute.DataType.TypeValid(property.PropertyType))
                {
                    Debug.LogError($"Invalid [MarkupProperty(\"{attribute.Name}\")] on {type.FullName}.{property.Name}.");
                    continue;
                }
                if (properties.Exists(p => p.Name == attribute.Name))
                    throw Duplicate(type, "property", attribute.Name);

                var sink = Expression.Parameter(typeof(object), "sink");
                var value = Expression.Parameter(typeof(object), "value");
                var access = Expression.Property(Expression.Convert(sink, property.DeclaringType), property);
                var getter = Expression.Lambda<Func<object, object>>(
                    Expression.Convert(access, typeof(object)), sink).Compile();
                var setter = Expression.Lambda<Action<object, object>>(
                    Expression.Assign(access, Expression.Convert(value, property.PropertyType)), sink, value).Compile();
                properties.Add(new MarkupDeclaration.Property(attribute, getter, setter));
            }
            return properties.ToArray();
        }

        private static MarkupDeclaration.Method[] RegisterMethods(Type type)
        {
            var methods = new List<MarkupDeclaration.Method>();
            foreach (var method in type.GetMethods(Members))
            {
                var attribute = method.GetCustomAttribute<MarkupMethodAttribute>();
                if (attribute == null) continue;
                if (!ValidName(attribute.Name) || method.ContainsGenericParameters || method.ReturnType != typeof(void))
                {
                    Debug.LogError($"Invalid [MarkupMethod(\"{attribute.Name}\")] on {type.FullName}.{method.Name}.");
                    continue;
                }
                if (methods.Exists(m => m.Name == attribute.Name))
                    throw Duplicate(type, "method", attribute.Name);

                var parameters = RegisterParameters(method);
                if (parameters == null) continue;
                var sink = Expression.Parameter(typeof(object), "sink");
                var arguments = Expression.Parameter(typeof(object[]), "arguments");
                var inputs = new Expression[parameters.Length];
                for (int i = 0; i < inputs.Length; i++)
                    inputs[i] = Expression.Convert(Expression.ArrayIndex(arguments, Expression.Constant(i)),
                        parameters[i].ParameterType);
                var call = Expression.Call(Expression.Convert(sink, method.DeclaringType), method, inputs);
                var invoke = Expression.Lambda<Action<object, object[]>>(call, sink, arguments).Compile();
                methods.Add(new MarkupDeclaration.Method(attribute.Name, parameters, invoke));
            }
            return methods.ToArray();
        }

        private static MarkupDeclaration.Parameter[] RegisterParameters(MethodInfo method)
        {
            var source = method.GetParameters();
            var result = new MarkupDeclaration.Parameter[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                var parameter = source[i];
                var attribute = parameter.GetCustomAttribute<MarkupParamAttribute>();
                var type = parameter.ParameterType;
                if (parameter.IsOut || type.IsByRef || attribute != null &&
                    (!ValidName(attribute.Name) || !attribute.DataType.TypeValid(type)))
                {
                    Debug.LogError($"Invalid parameter {parameter.Name} on {method.DeclaringType}.{method.Name}.");
                    return null;
                }
                if (attribute != null)
                    for (int j = 0; j < i; j++)
                        if (result[j].Name == attribute.Name)
                            throw Duplicate(method.DeclaringType, $"parameter of {method.Name}", attribute.Name);

                object fallback = parameter.HasDefaultValue ? parameter.DefaultValue :
                    type.IsValueType ? Activator.CreateInstance(type) : null;
                result[i] = new MarkupDeclaration.Parameter(i, type, attribute, fallback);
            }
            return result;
        }

        private static bool ValidName(string name)
        {
            if (string.IsNullOrEmpty(name) || name[0] < 'a' || name[0] > 'z') return false;
            foreach (char c in name)
                if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_' || c == '-')) return false;
            return true;
        }
    }
}
