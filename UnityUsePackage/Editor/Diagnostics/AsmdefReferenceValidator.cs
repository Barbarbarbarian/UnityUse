using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor
{
    /// <summary>
    /// 层 1（asmdef 资产导入时校验，2026-10 asmdef 互操作批次）：
    /// 新增/变更的 .asmdef 的 references 解析不到目标时，导入即 Debug.LogError（[UnityUse][asmdef] 标记）。
    /// 重点场景：asmdef 引用预定义程序集（Assembly-CSharp 系）——Unity 静默丢弃该引用，
    /// 孤立 CS0246 随之而来；这里把错误推到最早的感知时机。
    /// 路径门控（2026-10-08 Unity Recorder 误报修复）：名字/GUID 解析检查只针对 Assets/ 下
    /// 用户手写的 asmdef；包供应商（Packages/、Library/PackageCache/）的悬空引用是合法的
    /// 可选依赖语义，不检查。预定义程序集检查（固定字面量，零误报）对全部路径生效。
    /// 报错文案为英文。层 2（编译完成时归因）见 <see cref="AsmdefCompileDiagnostics"/>；
    /// 层 3（运行时短名解析失败报错升级）见 ReflectionHelper.BuildShortNameResolutionHint。
    /// </summary>
    internal class AsmdefReferenceValidator : AssetPostprocessor
    {
        private const string LogTag = "[UnityUse][asmdef]";

        private static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            try
            {
                if (importedAssets == null) return;
                foreach (var path in importedAssets)
                {
                    if (path == null || !path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)) continue;
                    ValidateAsmdefAsset(path);
                }
            }
            catch (Exception ex)
            {
                // 校验自身永不阻塞导入
                Debug.LogWarning($"{LogTag} asmdef reference validation failed (import unaffected): {ex.Message}");
            }
        }

        /// <summary>校验单个 .asmdef 资产的 references，问题引用经 Debug.LogError 输出。</summary>
        internal static void ValidateAsmdefAsset(string assetPath)
        {
            foreach (var error in ValidateAsmdefText(assetPath, LoadAsmdefText(assetPath)))
            {
                Debug.LogError(error);
            }
        }

        /// <summary>
        /// 纯校验逻辑（不落日志，供测试）：解析 references 并逐个判定可解析性。
        /// 名字引用用 CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName + asmdef 资产扫描兜底
        /// （同批导入的新 asmdef 可能尚未进入 pipeline 映射）；GUID 引用用 AssetDatabase.GUIDToAssetPath。
        /// </summary>
        internal static List<string> ValidateAsmdefText(string assetPath, string jsonText)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(jsonText)) return result;

            AsmdefData data;
            try
            {
                data = JsonUtility.FromJson<AsmdefData>(jsonText);
            }
            catch
            {
                return result; // 非法 JSON 交给 Unity 自己的导入报错
            }
            if (data?.references == null) return result;

            var fileName = string.IsNullOrEmpty(assetPath) ? "(unknown.asmdef)" : Path.GetFileName(assetPath);

            // 名字/GUID 解析检查只针对用户手写的 asmdef（Assets/ 下——agent 生成代码也在这里）。
            // 包供应商的 asmdef（Packages/、Library/PackageCache/）大量使用悬空引用表达可选集成
            // （如 Unity Recorder 引用未安装的 HDRP/collections——Unity 静默丢弃是预期语义），
            // 对它们报错全是误报（2026-10-08 用户装 Recorder 后实测）。
            // 预定义程序集引用是固定字面量、对任何路径都是真错误，不受此门控限制。
            var isUserAuthored = assetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase);

            foreach (var rawReference in data.references)
            {
                var reference = rawReference?.Trim();
                if (string.IsNullOrEmpty(reference)) continue;

                if (reference.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase))
                {
                    if (!isUserAuthored) continue; // 包 asmdef 的悬空 GUID 同属合法可选依赖
                    var guid = reference.Substring(5).Trim();
                    var guidPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(guidPath))
                    {
                        result.Add(
                            $"{LogTag} {fileName} references GUID '{guid}' which resolves to no asset " +
                            "(the target .asmdef may have been deleted or moved). " +
                            "Fix: update or remove the reference.");
                    }
                    continue;
                }

                if (ReflectionHelper.IsPredefinedScriptAssemblyName(reference))
                {
                    result.Add(
                        $"{LogTag} {fileName} references predefined assembly '{reference}'. " +
                        "Unity asmdefs cannot reference predefined assemblies (the reference is silently dropped) " +
                        "and orphaned CS0246 'type not found' errors will follow. " +
                        "Fix: give the target code its own asmdef and reference that instead.");
                    continue;
                }

                if (isUserAuthored && !AssemblyNameResolves(reference))
                {
                    result.Add(
                        $"{LogTag} {fileName} references assembly '{reference}' which does not exist in this project; " +
                        "Unity silently drops the reference and code depending on it will hit CS0246. " +
                        "Check the spelling, or update the references if the target .asmdef was renamed/removed. " +
                        "(If this is an intentional optional dependency — a package not installed in this project — it can be ignored.)");
                }
            }
            return result;
        }

        private static string LoadAsmdefText(string assetPath)
        {
            // AssemblyDefinitionAsset 派生自 TextAsset 且位于 UnityEditorInternal——
            // 用 TextAsset 读文本即可，避免命名空间差异
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath);
            return asset != null ? asset.text : null;
        }

        /// <summary>
        /// 名字引用是否可解析：pipeline 的 asmdef 名字映射 → 项目内 asmdef 资产扫描兜底
        /// → 已加载程序集（预编译 DLL 的名字引用，如 "Newtonsoft.Json"）。
        /// </summary>
        private static bool AssemblyNameResolves(string assemblyName)
        {
            var asmdefPath = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(assemblyName);
            if (!string.IsNullOrEmpty(asmdefPath)) return true;

            foreach (var guid in AssetDatabase.FindAssets("t:AssemblyDefinitionAsset"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                if (asset == null) continue;
                try
                {
                    var data = JsonUtility.FromJson<AsmdefData>(asset.text);
                    if (data != null && string.Equals(data.name, assemblyName, StringComparison.Ordinal)) return true;
                }
                catch
                {
                    // 单个坏文件不阻塞整体校验
                }
            }

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(assembly.GetName().Name, assemblyName, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        [Serializable]
        public class AsmdefData
        {
            public string name;
            public string[] references;
        }
    }
}
