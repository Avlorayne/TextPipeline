using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TextPipeline.Postprocess;
using UnityEditor;
using UnityEngine;

namespace TextPipeline.Editor
{
    /// <summary>
    /// Discovers and refreshes registered <see cref="MarkupDeclaration"/> entries in Edit Mode
    /// using public runtime APIs so the Text Pipeline parser and semantic analyzer run live in the Unity Editor.
    /// </summary>
    public static class MarkupEditorRegistryHelper
    {
        [InitializeOnLoadMethod]
        private static void InitializeOnEditorLoad()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            EnsureInitialized();
        }

        public static IReadOnlyList<MarkupDeclaration> GetRegisteredDeclarations()
        {
            var sinkTypes = TypeFinder.FindDerivedTypes<ITextSink>();
            var seen = new HashSet<MarkupDeclaration>();
            var list = new List<MarkupDeclaration>();

            foreach (var type in sinkTypes)
            {
                if (type == null || type.IsAbstract) continue;
                var decl = MarkupRegistry.Find(type);
                if (decl != null && seen.Add(decl))
                    list.Add(decl);
            }

            list.Sort((a, b) =>
            {
                string nameA = a.Names.Count > 0 ? a.Names[0] : string.Empty;
                string nameB = b.Names.Count > 0 ? b.Names[0] : string.Empty;
                return string.CompareOrdinal(nameA, nameB);
            });
            return list;
        }

        public static void EnsureInitialized()
        {
            if (GetRegisteredDeclarations().Count > 0) return;
            try
            {
                if (IsUnityPlaying()) return;
            }
            catch (Exception)
            {
                // Headless CLR runner without Unity native runtime
            }
            RefreshAllUserAssemblies();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool IsUnityPlaying() => Application.isPlaying;

        public static int RefreshDefaultAssemblies()
        {
            string runtimeAssembly = typeof(ITextSink).Assembly.GetName().Name;
            var assemblies = AppDomain.CurrentDomain.GetAssemblies().Where(assembly =>
                !assembly.IsDynamic &&
                (assembly.GetName().Name == "Assembly-CSharp" ||
                 assembly.GetName().Name == runtimeAssembly));
            MarkupRegistry.RegisterMarkups(assemblies);
            return GetRegisteredDeclarations().Count;
        }

        public static int RefreshAllUserAssemblies()
        {
            var candidates = AppDomain.CurrentDomain.GetAssemblies()
                .Where(IsCandidateMarkupAssembly)
                .ToArray();

            try
            {
                MarkupRegistry.RegisterMarkups(candidates);
            }
            catch (InvalidOperationException)
            {
                // If an external assembly defines a duplicate markup name, register conflict-free assemblies incrementally.
                var accepted = new List<Assembly>();
                foreach (var asm in candidates)
                {
                    accepted.Add(asm);
                    try
                    {
                        MarkupRegistry.RegisterMarkups(accepted);
                    }
                    catch (InvalidOperationException)
                    {
                        accepted.RemoveAt(accepted.Count - 1);
                    }
                }
            }

            return GetRegisteredDeclarations().Count;
        }

        private static bool IsCandidateMarkupAssembly(Assembly assembly)
        {
            if (assembly == null || assembly.IsDynamic) return false;
            string name = assembly.GetName().Name ?? string.Empty;
            if (string.IsNullOrEmpty(name)) return false;

            string runtimeName = typeof(ITextSink).Assembly.GetName().Name;
            if (string.Equals(name, runtimeName, StringComparison.Ordinal))
                return true;

            if (name.StartsWith("System", StringComparison.Ordinal) ||
                name.StartsWith("Microsoft", StringComparison.Ordinal) ||
                name.StartsWith("Unity", StringComparison.Ordinal) ||
                name.StartsWith("UnityEngine", StringComparison.Ordinal) ||
                name.StartsWith("UnityEditor", StringComparison.Ordinal) ||
                name.StartsWith("mscorlib", StringComparison.Ordinal) ||
                name.StartsWith("netstandard", StringComparison.Ordinal) ||
                name.StartsWith("Mono.", StringComparison.Ordinal) ||
                name.StartsWith("nunit", StringComparison.OrdinalIgnoreCase) ||
                name.Contains(".Tests", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("Tests", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                var refs = assembly.GetReferencedAssemblies();
                for (int i = 0; i < refs.Length; i++)
                {
                    if (string.Equals(refs[i].Name, runtimeName, StringComparison.Ordinal))
                        return true;
                }
            }
            catch (Exception)
            {
                return false;
            }

            return false;
        }
    }
}
