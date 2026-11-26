#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor
{
    /// <summary>
    /// 层 2（编译完成时归因，2026-10 asmdef 互操作批次）：
    /// asmdef 程序集编译失败且错误含 CS0246 时，把缺失类型与"上次成功编译的类型快照"比对，
    /// 命中则 Debug.LogError 输出归因（[UnityUse][asmdef] 标记，同编译周期去重）。
    /// <para>
    /// 背景：asmdef 不能引用预定义程序集（Assembly-CSharp 系），Unity 会静默丢弃该引用，
    /// 随后产生孤立的 CS0246——真实事故中曾让 agent 项目的编译链条卡死、域永不重载。
    /// 层 1（导入时校验 references）见 <see cref="AsmdefReferenceValidator"/>；
    /// 层 3（运行时短名解析失败报错升级）见 ReflectionHelper.BuildShortNameResolutionHint。
    /// </para>
    /// <para>
    /// 快照策略：域重载后（InitializeOnLoad 时机）当前域内加载的脚本程序集必然是"上一次
    /// 成功编译"的产物（编译失败的程序集不会进入域），据此把 {程序集名 → 类型全名集合}
    /// 持久化到 Library/UnityUse/lastGoodTypes.json。无快照（首次/清库）时本层静默降级。
    /// 报错文本不包含 "error CS" 字样，避免被 headless 测试门的编译错误 grep 误伤。
    /// </para>
    /// <para>
    /// 归因先查程序集图（NU-56，2026-11-25 UnitySandbox 复现）：旧文案无条件断言"缺引用"，
    /// 而引用其实已存在时（真实原因是缺 using——LLM 写代码最常见的 CS0246 形态）它把 agent
    /// 派去翻 .asmdef；短名在多个程序集各有定义时只报 first-match 一个所有者。现在：
    /// 引用已存在 → 直接给 using 行/全限定名；多候选 → 列全并标明哪个可加；加不了（成环 /
    /// 跨 Editor·Tests 边界）→ 说明结构性原因与正路。图未知时退回修复前的名字归因。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class AsmdefCompileDiagnostics
    {
        private const string LogTag = "[UnityUse][asmdef]";
        internal const string SnapshotFileName = "lastGoodTypes.json";

        // CS0246 消息形如 "error CS0246: The type or namespace name 'Foo' could not be found ..."
        private static readonly Regex Cs0246TypeNameRegex =
            new Regex(@"CS0246[^\r\n]*?'([^']+)'", RegexOptions.Compiled);

        // 同一编译周期内已报过的 (程序集, 类型)，防重复刷屏；compilationStarted 时清空
        private static readonly HashSet<string> _reportedThisCompilation = new HashSet<string>();

        // 快照缓存（域内单次加载，路径变更时失效）
        private static Dictionary<string, List<string>>? _snapshotCache;
        private static string? _snapshotCachePath;

        /// <summary>测试注入用：覆盖快照读写路径。null 时用工程默认路径。</summary>
        internal static string? SnapshotPathOverride;

        static AsmdefCompileDiagnostics()
        {
            // 子进程（AssetImportWorker / batchmode）不订阅、不落盘，避免与主进程竞争
            if (Utils.SessionInfo.IsSubprocess()) return;

            CompilationPipeline.assemblyCompilationFinished -= HandleAssemblyCompilationFinished;
            CompilationPipeline.assemblyCompilationFinished += HandleAssemblyCompilationFinished;
            CompilationPipeline.compilationStarted += OnCompilationStarted;

            // 当前域 = 上次成功编译的产物 → 刷新快照
            WriteSnapshotFromLoadedDomain();
        }

        internal static string SnapshotPath =>
            SnapshotPathOverride ?? Path.Combine(
                Directory.GetParent(Application.dataPath)!.FullName, "Library", "UnityUse", SnapshotFileName);

        private static void OnCompilationStarted(object _)
        {
            _reportedThisCompilation.Clear();
        }

        /// <summary>
        /// assemblyCompilationFinished 处理器。首个参数是程序集输出路径（Library/ScriptAssemblies/Foo.dll）。
        /// </summary>
        internal static void HandleAssemblyCompilationFinished(string assemblyPath, CompilerMessage[] messages)
        {
            try
            {
                if (messages == null || messages.Length == 0) return;
                var assemblyName = Path.GetFileNameWithoutExtension(assemblyPath ?? string.Empty);
                if (string.IsNullOrEmpty(assemblyName)) return;

                // Assembly-CSharp 系没有 asmdef 引用语义，CS0246 是普通缺 using/拼写问题
                if (ReflectionHelper.IsPredefinedScriptAssemblyName(assemblyName)) return;

                var missingTypes = ExtractCs0246TypeNames(messages);
                if (missingTypes.Count == 0) return;

                var snapshot = LoadSnapshotFromPath(SnapshotPath);
                if (snapshot == null || snapshot.Count == 0) return; // 无快照：静默降级

                foreach (var typeName in missingTypes)
                {
                    if (!_reportedThisCompilation.Add(assemblyName + "|" + typeName)) continue;

                    var candidates = FindSnapshotSourceCandidates(snapshot, typeName);
                    if (candidates.Count == 0) continue; // 快照中不存在 → 新类型/拼写错误，不制造噪音

                    Debug.LogError(BuildAttributionMessage(assemblyName, typeName, candidates, AssemblyGraphProvider.Current));
                }
            }
            catch (Exception ex)
            {
                // 诊断自身永不影响编译结果
                Debug.LogWarning($"{LogTag} CS0246 attribution check failed (compile result unaffected): {ex.Message}");
            }
        }

        /// <summary>
        /// 从编译错误消息中提取 CS0246 缺失类型名（去重保序）。
        /// 注：CompilerMessage 的 severity 字段在 2022.3 不存在（2023+ 才有），跨版本只依赖
        /// message 字段——CS0246 本身只以错误级出现，按消息文本判定即可。
        /// </summary>
        internal static List<string> ExtractCs0246TypeNames(CompilerMessage[] messages)
        {
            var result = new List<string>();
            foreach (var msg in messages)
            {
                var text = msg.message;
                if (string.IsNullOrEmpty(text) || text.IndexOf("CS0246", StringComparison.Ordinal) < 0) continue;

                var match = Cs0246TypeNameRegex.Match(text);
                if (!match.Success) continue;

                var typeName = match.Groups[1].Value;
                if (!result.Contains(typeName)) result.Add(typeName);
            }
            return result;
        }

        /// <summary>
        /// 在快照中查找类型来源程序集：全名精确匹配，或以 ".短名"/"+短名" 结尾
        /// （CS0246 提取到的是短名，快照里是全名）。first-match-wins。
        /// </summary>
        internal static string? FindSnapshotSourceAssembly(Dictionary<string, List<string>> snapshot, string typeName)
        {
            if (snapshot == null || string.IsNullOrEmpty(typeName)) return null;
            var dotSuffix = "." + typeName;
            var plusSuffix = "+" + typeName;

            foreach (var kv in snapshot)
            {
                foreach (var fullName in kv.Value)
                {
                    if (fullName == typeName ||
                        fullName.EndsWith(dotSuffix, StringComparison.Ordinal) ||
                        fullName.EndsWith(plusSuffix, StringComparison.Ordinal))
                    {
                        return kv.Key;
                    }
                }
            }
            return null;
        }

        /// <summary>CS0246 短名在快照里的一个候选来源（程序集 + 类型全名）。</summary>
        internal sealed class SourceCandidate
        {
            public string Assembly = "";
            public string FullName = "";
        }

        /// <summary>
        /// 快照里名字匹配的全部候选（全名精确，或以 ".短名"/"+短名" 结尾），按快照顺序。
        /// </summary>
        internal static List<SourceCandidate> FindSnapshotSourceCandidates(
            Dictionary<string, List<string>> snapshot, string typeName)
        {
            var result = new List<SourceCandidate>();
            if (snapshot == null || string.IsNullOrEmpty(typeName)) return result;
            var dotSuffix = "." + typeName;
            var plusSuffix = "+" + typeName;
            foreach (var kv in snapshot)
            {
                foreach (var fullName in kv.Value)
                {
                    if (string.IsNullOrEmpty(fullName)) continue;
                    if (fullName == typeName ||
                        fullName.EndsWith(dotSuffix, StringComparison.Ordinal) ||
                        fullName.EndsWith(plusSuffix, StringComparison.Ordinal))
                    {
                        result.Add(new SourceCandidate { Assembly = kv.Key, FullName = fullName });
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 归因报错（现象 → 原因 → 修复步骤），按程序集图分四路（NU-56）。图未知（采集失败 /
        /// 失败程序集不在编译清单 / 其引用集不完整）时不下"已引用/成环"的结论，退回名字归因。
        /// 注意：不写 "error CS" 字面量（headless 测试门按此 grep 编译失败）。
        /// </summary>
        internal static string BuildAttributionMessage(
            string failingAssembly, string typeName, IReadOnlyList<SourceCandidate> candidates, AssemblyGraph? graph)
        {
            if (graph == null || !graph.Contains(failingAssembly) || graph.ReferencesUnknown(failingAssembly))
                return BuildMissingReferenceMessage(failingAssembly, typeName, candidates[0].Assembly);

            // 引用已存在：缺的是命名空间，不是程序集引用
            var referenced = candidates
                .Where(c => graph.ReferencesDirectly(failingAssembly, c.Assembly))
                .ToList();
            if (referenced.Count > 0)
                return BuildReferenceExistsMessage(failingAssembly, typeName, referenced);

            // 未引用：逐候选看"加引用"是否可行
            var addable = new List<SourceCandidate>();
            var obstacles = new Dictionary<SourceCandidate, (string description, string fix)>();
            foreach (var candidate in candidates)
            {
                if (ReflectionHelper.IsPredefinedScriptAssemblyName(candidate.Assembly)) continue;
                var obstacle = DescribeObstacle(failingAssembly, candidate, graph);
                if (obstacle.HasValue) obstacles[candidate] = obstacle.Value;
                else addable.Add(candidate);
            }

            if (addable.Count > 0)
            {
                // 恰有一个可加的 asmdef 候选且无歧义 → "缺引用"结论成立，沿用原文案
                if (candidates.Count == 1)
                    return BuildMissingReferenceMessage(failingAssembly, typeName, addable[0].Assembly);
                return BuildAmbiguousMessage(failingAssembly, typeName, candidates, obstacles);
            }

            // 没有任何候选能靠加引用解决
            var onlyPredefined = candidates.Where(c => ReflectionHelper.IsPredefinedScriptAssemblyName(c.Assembly)).ToList();
            if (onlyPredefined.Count > 0)
                return BuildMissingReferenceMessage(failingAssembly, typeName, onlyPredefined[0].Assembly);

            var parts = obstacles.Select(kv =>
                $"'{kv.Key.FullName}' in '{kv.Key.Assembly}': {kv.Value.description}. {kv.Value.fix}");
            return
                $"{LogTag} CS0246 '{typeName}': '{failingAssembly}' cannot fix this by adding an assembly reference — " +
                $"{string.Join(" / ", parts)}";
        }

        /// <summary>
        /// "缺引用"文案。来源程序集是预定义程序集与 asmdef 程序集时原因不同，分开措辞。
        /// </summary>
        internal static string BuildMissingReferenceMessage(string failingAssembly, string typeName, string sourceAssembly)
        {
            if (ReflectionHelper.IsPredefinedScriptAssemblyName(sourceAssembly))
            {
                return
                    $"{LogTag} CS0246 '{typeName}': the type existed in '{sourceAssembly}' in the last successful " +
                    $"compilation but cannot be resolved in asmdef assembly '{failingAssembly}' now. " +
                    $"Most likely cause: '{failingAssembly}' (or an asmdef in its dependency chain) references a " +
                    "predefined assembly (Unity silently drops such references), or the type was moved/renamed. " +
                    "Check the references of recently changed .asmdef files. " +
                    "Fix: give the target code its own asmdef and add it to the referencing assembly's references; " +
                    "if the type was moved/renamed, update the references accordingly.";
            }

            return
                $"{LogTag} CS0246 '{typeName}': the type existed in asmdef assembly '{sourceAssembly}' in the last " +
                $"successful compilation but cannot be resolved in '{failingAssembly}' now. " +
                $"Most likely cause: '{failingAssembly}' is missing a reference to '{sourceAssembly}' " +
                "(or that .asmdef was renamed/deleted). " +
                "Check the references of recently changed .asmdef files.";
        }

        /// <summary>引用已存在——真实原因在命名空间层。快照里有全名，直接给 using 行。</summary>
        internal static string BuildReferenceExistsMessage(
            string failingAssembly, string typeName, IReadOnlyList<SourceCandidate> referenced)
        {
            var sources = string.Join(" and ", referenced.Select(c => $"'{c.Assembly}'").Distinct());
            var matches = string.Join("; ", referenced.Select(c => $"'{c.FullName}' in '{c.Assembly}'"));
            var first = referenced[0];
            var ns = NamespaceOf(first.FullName);
            string fix;
            if (ns.Length == 0)
            {
                fix = $"It sits in the global namespace there (no using needed) — check the spelling, the generic " +
                      $"type arguments (e.g. 'Foo<T>' when 'Foo' is generic) and whether the type is nested in " +
                      $"another type.";
            }
            else if (first.FullName.IndexOf('+') >= 0)
            {
                fix = $"Fix: add 'using {ns};' and qualify it through the outer type — " +
                      $"'{first.FullName.Replace('+', '.')}'.";
            }
            else
            {
                fix = $"Fix: add 'using {ns};' to the file, or write the fully-qualified name '{first.FullName}'.";
            }
            return
                $"{LogTag} CS0246 '{typeName}': '{failingAssembly}' already references {sources} — the assembly " +
                $"reference is NOT the problem. The name matches: {matches}. {fix}";
        }

        /// <summary>短名命中多个程序集：列全候选并标明哪个能加、哪个加不了——不再只报 first-match。</summary>
        internal static string BuildAmbiguousMessage(
            string failingAssembly, string typeName, IReadOnlyList<SourceCandidate> candidates,
            IReadOnlyDictionary<SourceCandidate, (string description, string fix)> obstacles)
        {
            var listed = candidates.Select(c =>
                obstacles.TryGetValue(c, out var obstacle)
                    ? $"'{c.FullName}' in '{c.Assembly}' (cannot be referenced: {obstacle.description})"
                    : $"'{c.FullName}' in '{c.Assembly}'");
            return
                $"{LogTag} CS0246 '{typeName}': the short name matches {candidates.Count} types from the last " +
                $"successful compilation — {string.Join("; ", listed)} — and '{failingAssembly}' references none " +
                $"of them. Most likely cause: '{failingAssembly}' is missing a reference to the one you mean (or " +
                "that .asmdef was renamed/deleted). Decide by the type's namespace and owner, not by the name " +
                $"alone, then add that assembly to '{failingAssembly}''s .asmdef references.";
        }

        /// <summary>
        /// "给 failing 加上对 candidate 所在程序集的引用"行不通的结构性原因；可行返回 null。
        /// </summary>
        internal static (string description, string fix)? DescribeObstacle(
            string failingAssembly, SourceCandidate candidate, AssemblyGraph graph)
        {
            var source = candidate.Assembly;
            if (graph.DependsTransitively(source, failingAssembly))
            {
                return ($"'{source}' already depends on '{failingAssembly}' (directly or through its references), " +
                        "so the reference would be circular and Unity drops it",
                        $"Fix: move the code in '{source}' that needs '{failingAssembly}' into '{failingAssembly}' " +
                        $"or into a third assembly both can reference, or move '{candidate.FullName}' into " +
                        $"'{failingAssembly}'.");
            }
            if (graph.IsEditorOnly(source) && !graph.IsEditorOnly(failingAssembly))
            {
                return ($"'{source}' is Editor-only while '{failingAssembly}' builds for all platforms — the " +
                        "reference would compile in the Editor but break Player builds",
                        $"Fix: move this code into an Editor-only assembly, or move '{candidate.FullName}' into a " +
                        "runtime assembly.");
            }
            if (graph.IsTestAssembly(source) && !graph.IsTestAssembly(failingAssembly))
            {
                return ($"'{source}' is a test assembly (it references the test framework) — production " +
                        "assemblies must not reference it",
                        $"Fix: move '{candidate.FullName}' into a non-test assembly.");
            }
            return null;
        }

        /// <summary>
        /// 全名 = 命名空间 . 外层类型 (+ 嵌套类型)*：命名空间是最外层类型名之前的全部点分段
        /// （"Nu56.Ns.MarkerB" → "Nu56.Ns"；"Game.Outer+Inner" → "Game"；"PlainType" → ""）。
        /// </summary>
        private static string NamespaceOf(string fullName)
        {
            var outerEnd = fullName.IndexOf('+');
            var outerDeclaration = outerEnd >= 0 ? fullName.Substring(0, outerEnd) : fullName;
            var lastDot = outerDeclaration.LastIndexOf('.');
            return lastDot > 0 ? outerDeclaration.Substring(0, lastDot) : "";
        }

        /// <summary>
        /// 用当前域内已加载的脚本程序集刷新快照。编译失败的程序集不会进入域，
        /// 因此"当前已加载"即"上次成功编译"。内容未变化时跳过写入。
        /// </summary>
        internal static void WriteSnapshotFromLoadedDomain()
        {
            try
            {
                var scriptAssemblies = CompilationPipeline.GetAssemblies();
                if (scriptAssemblies == null || scriptAssemblies.Length == 0) return;

                var loadedByName = new Dictionary<string, System.Reflection.Assembly>();
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var name = asm.GetName().Name;
                    if (!loadedByName.ContainsKey(name)) loadedByName[name] = asm;
                }

                var entries = new List<AssemblyTypesEntry>();
                foreach (var scriptAssembly in scriptAssemblies)
                {
                    if (!loadedByName.TryGetValue(scriptAssembly.name, out var loaded)) continue;
                    var types = GetTypeFullNames(loaded);
                    if (types.Count == 0) continue;
                    entries.Add(new AssemblyTypesEntry { name = scriptAssembly.name, types = types.ToArray() });
                }
                if (entries.Count == 0) return;

                SaveSnapshot(BuildLookup(entries), SnapshotPath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogTag} failed to write lastGoodTypes snapshot (compilation unaffected): {ex.Message}");
            }
        }

        /// <summary>序列化并写入快照；内容未变化时跳过写入。</summary>
        internal static void SaveSnapshot(Dictionary<string, List<string>> lookup, string path)
        {
            var entries = new List<AssemblyTypesEntry>(lookup.Count);
            foreach (var kv in lookup)
            {
                entries.Add(new AssemblyTypesEntry { name = kv.Key, types = kv.Value.ToArray() });
            }
            var json = JsonUtility.ToJson(new LastGoodTypesFile { assemblies = entries.ToArray() });

            if (File.Exists(path))
            {
                try
                {
                    if (File.ReadAllText(path) == json) return; // 无变化不碰盘
                }
                catch
                {
                    // 读取失败按"需要重写"处理
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, json);
        }

        /// <summary>读取并解析快照。文件缺失/解析失败返回 null（调用方按无快照静默降级）。</summary>
        internal static Dictionary<string, List<string>>? LoadSnapshotFromPath(string path)
        {
            if (_snapshotCache != null && _snapshotCachePath == path) return _snapshotCache;
            _snapshotCache = null;
            _snapshotCachePath = null;

            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var file = JsonUtility.FromJson<LastGoodTypesFile>(File.ReadAllText(path));
                var lookup = BuildLookup(file?.assemblies);
                if (lookup == null || lookup.Count == 0) return null;

                _snapshotCache = lookup;
                _snapshotCachePath = path;
                return lookup;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogTag} failed to read lastGoodTypes snapshot (degrading to no snapshot): {ex.Message}");
                return null;
            }
        }

        /// <summary>测试用：清空周期去重集与快照缓存，恢复注入前状态。</summary>
        internal static void ResetForTests()
        {
            _reportedThisCompilation.Clear();
            _snapshotCache = null;
            _snapshotCachePath = null;
        }

        private static Dictionary<string, List<string>>? BuildLookup(AssemblyTypesEntry[]? entries)
        {
            if (entries == null) return null;
            var lookup = new Dictionary<string, List<string>>();
            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.name) || entry.types == null) continue;
                lookup[entry.name] = new List<string>(entry.types);
            }
            return lookup;
        }

        private static Dictionary<string, List<string>> BuildLookup(List<AssemblyTypesEntry> entries)
        {
            // entries 非空 → 数组重载仅在入参 null 时返回 null，此处断言非空
            return BuildLookup(entries.ToArray())!;
        }

        private static List<string> GetTypeFullNames(System.Reflection.Assembly assembly)
        {
            var result = new List<string>();
            try
            {
                foreach (var type in assembly.GetTypes())
                {
                    if (!string.IsNullOrEmpty(type.FullName)) result.Add(type.FullName);
                }
            }
            catch (System.Reflection.ReflectionTypeLoadException ex)
            {
                // 部分类型加载失败时抢救可用部分
                if (ex.Types != null)
                {
                    foreach (var type in ex.Types)
                    {
                        if (type != null && !string.IsNullOrEmpty(type.FullName)) result.Add(type.FullName);
                    }
                }
            }
            catch
            {
                // 无法访问的程序集整包跳过
            }
            return result;
        }

        [Serializable]
        public class LastGoodTypesFile
        {
            // JsonUtility 反序列化会整体替换数组/字符串字段，初始化器只为可空流分析服务
            public AssemblyTypesEntry[] assemblies = Array.Empty<AssemblyTypesEntry>();
        }

        [Serializable]
        public class AssemblyTypesEntry
        {
            public string name = "";
            public string[] types = Array.Empty<string>();
        }
    }
}
