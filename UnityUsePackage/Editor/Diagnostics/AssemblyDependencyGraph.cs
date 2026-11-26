#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>程序集依赖图的输入节点（纯数据，headless 单测直接构造）。</summary>
    internal sealed class AssemblyNodeInput
    {
        public string Name = "";
        /// <summary>asmdef references 原文（程序集名或 "GUID:xxxx"）；预定义程序集为空。</summary>
        public List<string> RawReferences = new();
        public bool IsPredefined;
        public bool IsEditorOnly;
        public bool IsTestAssembly;
        /// <summary>asmdef 的 autoReferenced（缺省 true）：预定义程序集是否自动引用它。</summary>
        public bool AutoReferenced = true;
        /// <summary>references 未能完整解析（asmdef 文本损坏/悬空名字引用）——
        /// 消费方不得据此下"缺引用"或"未被上游阻塞"的结论。</summary>
        public bool ReferencesUnknown;
    }

    /// <summary>
    /// 程序集依赖图（NU-56 归因修复，2026-11-25）：asmdef 之间的脚本引用。
    /// UnityEditor.Compilation.Assembly 不暴露它——compiledAssemblyReferences 只列预编译引用
    /// （2022.3 实测：Editor.Tests 的列表里没有它引用的 Runtime/Editor 程序集），只能从 asmdef
    /// 资产的 references 解析。预定义程序集（Assembly-CSharp 系）自动引用全部 autoReferenced
    /// 的 asmdef 程序集。
    /// 两处消费：① 编译错误台账的陈旧归因判定——本轮没被编译的程序集是否因上游失败被跳过；
    /// ② CS0246 归因在下"缺引用"结论前先查引用是否已存在 / 会否成环 / 是否跨 Editor·Tests 边界。
    /// </summary>
    internal sealed class AssemblyGraph
    {
        private readonly Dictionary<string, HashSet<string>> _dependencies;
        private readonly HashSet<string> _unknownReferences;
        private readonly HashSet<string> _editorOnly;
        private readonly HashSet<string> _tests;

        private AssemblyGraph(
            Dictionary<string, HashSet<string>> dependencies,
            HashSet<string> unknownReferences,
            HashSet<string> editorOnly,
            HashSet<string> tests)
        {
            _dependencies = dependencies;
            _unknownReferences = unknownReferences;
            _editorOnly = editorOnly;
            _tests = tests;
        }

        public int Count => _dependencies.Count;

        public bool Contains(string name) => _dependencies.ContainsKey(name);

        /// <summary>该程序集的引用集不完整——任何"没有引用 X / 不依赖 X"的否定结论都不可靠。</summary>
        public bool ReferencesUnknown(string name) => _unknownReferences.Contains(name);

        public bool IsEditorOnly(string name) => _editorOnly.Contains(name);

        public bool IsTestAssembly(string name) => _tests.Contains(name);

        public bool ReferencesDirectly(string from, string to) =>
            _dependencies.TryGetValue(from, out var deps) && deps.Contains(to);

        /// <summary>from 是否（直接或经传递）依赖 to。</summary>
        public bool DependsTransitively(string from, string to)
        {
            if (from == to) return false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<string>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                if (!_dependencies.TryGetValue(stack.Pop(), out var deps)) continue;
                foreach (var dep in deps)
                {
                    if (dep == to) return true;
                    if (seen.Add(dep)) stack.Push(dep);
                }
            }
            return false;
        }

        /// <summary>
        /// 解析引用并建图。名字引用命中已知 asmdef 名 → 脚本依赖；"GUID:" 经 guidToAsmdefName 映射；
        /// 其余命中已加载程序集名 → 合法外部（预编译 DLL）引用；都不是 → 悬空，该节点记为引用未知。
        /// </summary>
        public static AssemblyGraph Build(
            IEnumerable<AssemblyNodeInput> nodes,
            IReadOnlyDictionary<string, string> guidToAsmdefName,
            ISet<string> externalAssemblyNames)
        {
            var inputs = nodes.Where(n => !string.IsNullOrEmpty(n.Name)).ToList();
            var asmdefNames = new HashSet<string>(
                inputs.Where(n => !n.IsPredefined).Select(n => n.Name), StringComparer.Ordinal);
            var autoReferenced = new HashSet<string>(
                inputs.Where(n => !n.IsPredefined && n.AutoReferenced).Select(n => n.Name), StringComparer.Ordinal);

            var dependencies = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var unknown = new HashSet<string>(StringComparer.Ordinal);
            var editorOnly = new HashSet<string>(StringComparer.Ordinal);
            var tests = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in inputs)
            {
                var deps = new HashSet<string>(StringComparer.Ordinal);
                var refsUnknown = node.ReferencesUnknown;
                if (node.IsPredefined)
                {
                    deps.UnionWith(autoReferenced);
                }
                else
                {
                    foreach (var raw in node.RawReferences)
                    {
                        if (string.IsNullOrWhiteSpace(raw)) continue;
                        var resolved = ResolveReference(raw, guidToAsmdefName, asmdefNames, externalAssemblyNames, out var dangling);
                        if (resolved != null) deps.Add(resolved);
                        else if (dangling) refsUnknown = true;
                    }
                }
                deps.Remove(node.Name);
                dependencies[node.Name] = deps;
                if (refsUnknown) unknown.Add(node.Name);
                if (node.IsEditorOnly) editorOnly.Add(node.Name);
                if (node.IsTestAssembly) tests.Add(node.Name);
            }
            return new AssemblyGraph(dependencies, unknown, editorOnly, tests);
        }

        /// <summary>
        /// 单条引用解析：脚本依赖返回程序集名；预编译 DLL 返回 null 且 dangling=false；
        /// 悬空（GUID 指向的 asmdef 不存在、名字既非 asmdef 也非已加载程序集）返回 null 且 dangling=true。
        /// </summary>
        internal static string? ResolveReference(
            string raw,
            IReadOnlyDictionary<string, string> guidToAsmdefName,
            ISet<string> asmdefNames,
            ISet<string> externalAssemblyNames,
            out bool dangling)
        {
            dangling = false;
            var r = raw.Trim();
            if (r.Length == 0) return null;
            if (r.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase))
            {
                if (guidToAsmdefName.TryGetValue(r.Substring(5).Trim(), out var byGuid)) return byGuid;
                dangling = true;
                return null;
            }
            if (asmdefNames.Contains(r)) return r;
            if (!externalAssemblyNames.Contains(r)) dangling = true;
            return null;
        }

        /// <summary>
        /// 解析 asmdef 文本的 references 与 autoReferenced。references 兼容字符串数组与旧式
        /// { GUID } 对象数组；解析失败 ok=false（调用方把节点标记为引用未知，不得猜测）。
        /// </summary>
        internal static (List<string> references, bool autoReferenced, bool ok) ParseAsmdefReferences(string? jsonText)
        {
            if (string.IsNullOrWhiteSpace(jsonText)) return (new List<string>(), true, false);
            try
            {
                var obj = JObject.Parse(jsonText!);
                var references = new List<string>();
                if (obj["references"] is JArray array)
                {
                    foreach (var token in array)
                    {
                        if (token.Type == JTokenType.String)
                        {
                            var value = token.Value<string>();
                            if (!string.IsNullOrWhiteSpace(value)) references.Add(value!);
                        }
                        else if (token.Type == JTokenType.Object && token["GUID"] != null)
                        {
                            references.Add("GUID:" + token["GUID"]!.Value<string>());
                        }
                    }
                }
                var auto = obj["autoReferenced"];
                var autoReferenced = auto == null || auto.Type != JTokenType.Boolean || auto.Value<bool>();
                return (references, autoReferenced, true);
            }
            catch
            {
                return (new List<string>(), true, false);
            }
        }
    }

    /// <summary>
    /// 图的采集与缓存：按编译轮次失效（compilationStarted 清空，本轮首次使用时重建——asmdef 改动
    /// 必然触发编译）。采集失败返回 null，全部消费方按"图未知"降级为修复前的行为。
    /// </summary>
    internal static class AssemblyGraphProvider
    {
        private static AssemblyGraph? _cache;

        /// <summary>测试注入：返回 null 表示图不可用。</summary>
        internal static Func<AssemblyGraph?>? OverrideForTest;

        static AssemblyGraphProvider()
        {
            if (Utils.SessionInfo.IsSubprocess()) return;
            CompilationPipeline.compilationStarted -= OnCompilationStarted;
            CompilationPipeline.compilationStarted += OnCompilationStarted;
        }

        private static void OnCompilationStarted(object _) => _cache = null;

        internal static AssemblyGraph? Current
        {
            get
            {
                if (OverrideForTest != null) return OverrideForTest();
                return _cache ??= Collect();
            }
        }

        /// <summary>测试用：丢弃缓存（不触碰注入）。</summary>
        internal static void ResetForTest() => _cache = null;

        internal static AssemblyGraph? Collect()
        {
            try
            {
                var assemblies = CompilationPipeline.GetAssemblies() ?? Array.Empty<Assembly>();

                var external = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var simpleName = loaded.GetName().Name;
                    if (!string.IsNullOrEmpty(simpleName)) external.Add(simpleName);
                }

                // 第一遍：asmdef 路径表（虚拟 Packages/ 路径 + GUID → 程序集名）
                var pathToName = new Dictionary<string, string>(StringComparer.Ordinal);
                var pathOf = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var assembly in assemblies)
                {
                    var path = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(assembly.name);
                    if (string.IsNullOrEmpty(path)) continue;
                    path = path.Replace('\\', '/');
                    pathToName[path] = assembly.name;
                    pathOf[assembly.name] = path;
                }
                var guidToName = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in pathToName)
                {
                    var guid = AssetDatabase.AssetPathToGUID(kv.Key);
                    if (!string.IsNullOrEmpty(guid)) guidToName[guid] = kv.Value;
                }

                var nodes = new List<AssemblyNodeInput>(assemblies.Length);
                foreach (var assembly in assemblies)
                {
                    var node = new AssemblyNodeInput
                    {
                        Name = assembly.name,
                        IsEditorOnly = (assembly.flags & AssemblyFlags.EditorAssembly) != 0,
                        IsTestAssembly = ReferencesTestFramework(assembly),
                        IsPredefined = !pathOf.ContainsKey(assembly.name),
                    };
                    if (!node.IsPredefined)
                    {
                        // AssemblyDefinitionAsset 派生自 TextAsset——经 TextAsset 读文本，
                        // 虚拟 Packages/ 路径也能解析（File.ReadAllText 不行）
                        var text = AssetDatabase.LoadAssetAtPath<TextAsset>(pathOf[assembly.name])?.text;
                        var (references, autoReferenced, ok) = AssemblyGraph.ParseAsmdefReferences(text);
                        node.RawReferences = references;
                        node.AutoReferenced = autoReferenced;
                        node.ReferencesUnknown = !ok;
                    }
                    nodes.Add(node);
                }
                return AssemblyGraph.Build(nodes, guidToName, external);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UnityUse] assembly graph unavailable (compile attribution degrades to name-only): {ex.Message}");
                return null;
            }
        }

        /// <summary>测试程序集没有专用标志（2022.3 的 AssemblyFlags 只有 EditorAssembly）——
        /// 按是否引用测试框架识别。</summary>
        private static bool ReferencesTestFramework(Assembly assembly) =>
            assembly.compiledAssemblyReferences.Any(reference =>
            {
                var file = Path.GetFileName(reference);
                return file.Equals("nunit.framework.dll", StringComparison.OrdinalIgnoreCase) ||
                       file.Equals("UnityEngine.TestRunner.dll", StringComparison.OrdinalIgnoreCase);
            });
    }
}
