using System;
using System.Collections.Generic;
using System.IO;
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
        private static Dictionary<string, List<string>> _snapshotCache;
        private static string _snapshotCachePath;

        /// <summary>测试注入用：覆盖快照读写路径。null 时用工程默认路径。</summary>
        internal static string SnapshotPathOverride;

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

                    var sourceAssembly = FindSnapshotSourceAssembly(snapshot, typeName);
                    if (sourceAssembly == null) continue; // 快照中不存在 → 新类型/拼写错误，不制造噪音

                    Debug.LogError(BuildAttributionMessage(assemblyName, typeName, sourceAssembly));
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
        internal static string FindSnapshotSourceAssembly(Dictionary<string, List<string>> snapshot, string typeName)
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

        /// <summary>
        /// 归因报错（现象 → 原因 → 修复步骤）。来源程序集是预定义程序集与 asmdef 程序集时
        /// 原因不同，分开措辞。注意：不写 "error CS" 字面量（headless 测试门按此 grep 编译失败）。
        /// </summary>
        internal static string BuildAttributionMessage(string failingAssembly, string typeName, string sourceAssembly)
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
        internal static Dictionary<string, List<string>> LoadSnapshotFromPath(string path)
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

        private static Dictionary<string, List<string>> BuildLookup(AssemblyTypesEntry[] entries)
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
            return BuildLookup(entries.ToArray());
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
            public AssemblyTypesEntry[] assemblies;
        }

        [Serializable]
        public class AssemblyTypesEntry
        {
            public string name;
            public string[] types;
        }
    }
}
