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
    /// 层 2（编译完成时归因）见 <see cref="AsmdefCompileDiagnostics"/>；
    /// 层 3（运行时短名解析失败报错升级）见 ReflectionHelper.BuildShortNameResolutionHint。
    /// </summary>
    public class AsmdefReferenceValidator : AssetPostprocessor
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
                Debug.LogWarning($"{LogTag} asmdef 引用校验失败（不影响导入）：{ex.Message}");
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

            foreach (var rawReference in data.references)
            {
                var reference = rawReference?.Trim();
                if (string.IsNullOrEmpty(reference)) continue;

                if (reference.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase))
                {
                    var guid = reference.Substring(5).Trim();
                    var guidPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(guidPath))
                    {
                        result.Add(
                            $"{LogTag} {fileName} 的 references 中 GUID '{guid}' 解析不到任何资产" +
                            $"（对应的 .asmdef 可能已被删除或移动）。请更新或移除该引用。");
                    }
                    continue;
                }

                if (ReflectionHelper.IsPredefinedScriptAssemblyName(reference))
                {
                    result.Add(
                        $"{LogTag} {fileName} 引用了预定义程序集 '{reference}'。" +
                        $"Unity 的 asmdef 不能引用预定义程序集（该引用会被静默忽略），" +
                        $"随后会出现孤立的 CS0246（找不到类型）。" +
                        $"修复：给目标代码创建自己的 .asmdef，并在此文件的 references 里引用它。");
                    continue;
                }

                if (!AssemblyNameResolves(reference))
                {
                    result.Add(
                        $"{LogTag} {fileName} 引用了不存在的程序集 '{reference}'。" +
                        $"项目里没有该名字的 asmdef 程序集，Unity 会忽略此引用，" +
                        $"依赖它的代码将出现 CS0246。请检查拼写；若目标 .asmdef 已改名/删除，请同步更新 references。");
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
