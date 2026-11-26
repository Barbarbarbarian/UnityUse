#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Models;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 无头 addon 实测入口（batchmode -executeMethod UnityUse.Test.Editor.AddonSmokeRunner.RunHeadless）。
    /// batchMode 下管道服务主动跳过（无法 execute_script），因此走 ScriptRunner.DoFile 直接驱动
    /// UnityUsePackage/Addons/ 下的 UCMD addon，并按各 addon 的预期行为断言：
    /// - frame_frozen_probe：reset=1 → 配对调用 → 判定路径（FROZEN/ADVANCING 都是合法判定）+ 状态机复位
    /// - mesh_renderer_inventory：无 Scene 视图时优雅降级（headless 无 SceneView）
    /// - read_render_texture：全局纹理不存在时优雅降级（-nographics 无渲染 → 纹理为 null）
    /// - ssao_settings：无 URP renderer 资产时空集 + 全脚本可解析执行（不崩）
    /// - unowned_mesh_audit：destroy 安全门——真实构造三种匹配网格（无归属克隆 / 磁盘资产 / 场景引用），
    ///   只有第一种被销毁，资产与场景引用网格必须 SKIPPED（对 "资产与场景网格永不触碰" 承诺的实测）
    /// 结果写文件（-unityuseResults，缺省 Temp/unityuse-addon-results.txt），任何断言失败退出码 1。
    /// 测试辅助代码：不改用户可见行为，CHANGELOG 不记。
    /// </summary>
    public static class AddonSmokeRunner
    {
        private static int _passed;
        private static int _failed;
        private static readonly StringBuilder _failures = new StringBuilder();

        public static void RunHeadless()
        {
            var resultsPath = ParseArg("unityuseResults")
                ?? Path.Combine(Directory.GetParent(Application.dataPath)!.FullName,
                    "Temp", "unityuse-addon-results.txt");

            var addonsDir = ParseArg("unityuseAddonsDir")
                ?? Path.Combine(Directory.GetParent(Application.dataPath)!.FullName,
                    "Packages", "unity_use_package", "Addons");

            try
            {
                RunAll(addonsDir);
            }
            finally
            {
                WriteResults(resultsPath);
            }

            EditorApplication.Exit(_failed > 0 ? 1 : 0);
        }

        private static void RunAll(string addonsDir)
        {
            Check(File.Exists(Path.Combine(addonsDir, "frame_frozen_probe.ucmd")),
                "addons dir resolves", $"addons dir not found: {addonsDir}");

            FrameFrozenProbe(Path.Combine(addonsDir, "frame_frozen_probe.ucmd"));
            MeshRendererInventory(Path.Combine(addonsDir, "mesh_renderer_inventory.ucmd"));
            ReadRenderTexture(Path.Combine(addonsDir, "read_render_texture.ucmd"));
            SsaoSettings(Path.Combine(addonsDir, "ssao_settings.ucmd"));
            UnownedMeshAudit(Path.Combine(addonsDir, "unowned_mesh_audit.ucmd"));
        }

        // ── frame_frozen_probe：reset=1 → 记录 → 判定 → 状态机复位（再次记录） ──
        private static void FrameFrozenProbe(string path)
        {
            var r0 = ScriptRunner.DoFile(path, new Dictionary<string, object> { { "reset", 1f } });
            Check(r0.success && AsString(r0).Contains("baseline cleared"),
                "ffp reset=1 clears baseline", Describe(r0));

            var r1 = ScriptRunner.DoFile(path);
            Check(r1.success && AsString(r1).Contains("baseline recorded"),
                "ffp call 1 records baseline", Describe(r1));

            var r2 = ScriptRunner.DoFile(path);
            var verdict = AsString(r2);
            var frozen = verdict.Contains("FROZEN");
            var advancing = verdict.Contains("ADVANCING");
            Check(r2.success && (frozen || advancing) && verdict.Contains("frame"),
                $"ffp call 2 gives verdict (headless got {(frozen ? "FROZEN" : advancing ? "ADVANCING" : "NONE")} — both are valid verdicts)",
                Describe(r2));

            var r3 = ScriptRunner.DoFile(path);
            Check(r3.success && AsString(r3).Contains("baseline recorded"),
                "ffp state machine flipped back to record", Describe(r3));
        }

        // ── mesh_renderer_inventory：headless 无 SceneView → 优雅降级 ──
        private static void MeshRendererInventory(string path)
        {
            var r = ScriptRunner.DoFile(path, new Dictionary<string, object> { { "name_filter", "" } });
            Check(r.success && AsString(r).Contains("no active Scene view"),
                "mri degrades gracefully without Scene view", Describe(r));
        }

        // ── read_render_texture：无全局纹理 → 优雅降级（真实回读需 GPU，活体验证） ──
        private static void ReadRenderTexture(string path)
        {
            var r = ScriptRunner.DoFile(path, new Dictionary<string, object> { { "texture_name", "_Smoke_Nonexistent_RT" } });
            Check(r.success && AsString(r).Contains("no global texture"),
                "rrt degrades gracefully for missing global texture", Describe(r));

            var rDefault = ScriptRunner.DoFile(path);
            // -nographics 下 _ScreenSpaceOcclusionTexture 也不存在；若项目渲染过则应输出网格摘要——两者都合法
            var ok = rDefault.success &&
                     (AsString(rDefault).Contains("no global texture") ||
                      AsString(rDefault).Contains("grid rows"));
            Check(ok, "rrt default param runs without crash", Describe(rDefault));
        }

        // ── ssao_settings：无 URP renderer 资产 → 空集不崩（写入路径需活体 URP 项目） ──
        private static void SsaoSettings(string path)
        {
            var r = ScriptRunner.DoFile(path); // 全默认 → 只读
            Check(r.success && AsString(r).Contains("focused="),
                "ssao read-only runs without crash (empty set expected without URP)", Describe(r));
        }

        // ── unowned_mesh_audit：destroy 安全门实测（三种匹配网格，只该销毁无归属克隆） ──
        private static void UnownedMeshAudit(string path)
        {
            // 1) 无归属克隆：非持久化、无场景引用 → destroy=1 唯一合法销毁目标
            var orphan = Object.Instantiate(CreateProbeMesh());
            orphan.name = "smoke_surface (Clone)";
            orphan.hideFlags = HideFlags.None;

            // 2) 磁盘资产：名字匹配 (Clone) 判据但 IsPersistent=true → 必须跳过（本插件的资产保护承诺）
            const string assetPath = "Assets/smoke_persistent_surface (Clone).asset";
            var persistent = CreateProbeMesh();
            persistent.name = "smoke_persistent_surface (Clone)";
            AssetDatabase.CreateAsset(persistent, assetPath);

            // 3) 场景引用网格：非持久化但被场景 MeshFilter 引用 → 必须跳过
            var sceneMesh = Object.Instantiate(CreateProbeMesh());
            sceneMesh.name = "smoke_scene_surface (Clone)";
            var go = new GameObject("smoke_surface_host");
            go.AddComponent<MeshFilter>().sharedMesh = sceneMesh;

            try
            {
                // 只读模式先跑（默认参数，同时覆盖 @param 默认值注入）：
                // 断言用 >=3——默认过滤词 "surface" 理论上可能撞上宿主工程里的其他网格
                var rReadonly = ScriptRunner.DoFile(path);
                var msg2 = AsString(rReadonly);
                Check(rReadonly.success && msg2.Contains("matched=") && !msg2.Contains("DESTROYED"),
                    "uma readonly mode with default args lists without destroying", msg2);

                // 销毁模式：过滤词 "smoke" 锁定恰好三个构造网格 → 断言可以做到精确
                var r = ScriptRunner.DoFile(path, new Dictionary<string, object>
                {
                    { "name_contains", "smoke" },
                    { "destroy", 1f },
                });
                var msg = AsString(r);
                Check(r.success, "uma destroy run succeeds", Describe(r));
                Check(msg.Contains("matched=3"), "uma matches exactly the three constructed meshes", msg);
                Check(msg.Contains("destroyed=1"), "uma destroyed exactly the orphan clone", msg);
                Check(msg.Contains("skipped=2"), "uma skipped both protected matches", msg);
                Check(msg.Contains("PERSISTENT-ASSET"), "uma labels the disk asset", msg);
                Check(msg.Contains("SCENE-REFERENCED"), "uma labels the scene mesh", msg);
                Check(msg.Contains("DESTROYED") && msg.Contains("SKIPPED (protected)"),
                    "uma reports per-mesh disposition", msg);

                Check(orphan == null, "orphan clone really destroyed", "orphan still alive");
                Check(persistent != null, "persistent asset untouched", "asset mesh was destroyed!");
                Check(sceneMesh != null, "scene-referenced mesh untouched", "scene mesh was destroyed!");
            }
            finally
            {
                Object.DestroyImmediate(go);
                if (AssetDatabase.LoadAssetAtPath<Object>(assetPath) != null)
                    AssetDatabase.DeleteAsset(assetPath);
                if (persistent != null) Object.DestroyImmediate(persistent);
                if (sceneMesh != null) Object.DestroyImmediate(sceneMesh);
            }
        }

        private static Mesh CreateProbeMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) };
            mesh.triangles = new[] { 0, 1, 2 };
            return mesh;
        }

        // ── 公共断言/工具 ──

        private static void Check(bool ok, string what, string detail)
        {
            if (ok)
            {
                _passed++;
                Debug.Log($"[AddonSmokeRunner] PASS: {what}");
            }
            else
            {
                _failed++;
                _failures.AppendLine($"[FAIL] {what}");
                _failures.AppendLine($"       {detail?.Replace("\n", " | ")}");
                Debug.LogError($"[AddonSmokeRunner] FAIL: {what}\n{detail}");
            }
        }

        private static string AsString(ScriptResult r)
        {
            return r.result?.return_value?.ToString() ?? r.result?.message ?? "";
        }

        private static string Describe(ScriptResult r)
        {
            if (r == null) return "null result";
            if (r.success) return AsString(r);
            var err = r.error;
            return err != null ? $"FAIL L{err.line}C{err.column}: {err.message}" : "FAIL (no error info)";
        }

        private static void WriteResults(string resultsPath)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(resultsPath)!);
                var sb = new StringBuilder();
                sb.AppendLine("# NovaUnityUse headless addon smoke run");
                sb.AppendLine($"# finished: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"passed={_passed} failed={_failed}");
                sb.AppendLine();
                sb.Append(_failures.Length > 0 ? _failures.ToString() : "all addon smoke checks passed\n");
                File.WriteAllText(resultsPath, sb.ToString());
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AddonSmokeRunner] failed to write results file '{resultsPath}': {ex.Message}");
            }

            Debug.Log($"[AddonSmokeRunner] finished: {_passed} checks passed, {_failed} failed -> {resultsPath}");
        }

        /// <summary>解析 Unity 命令行参数 -key=value（前缀 '-' 不区分）。</summary>
        private static string? ParseArg(string key)
        {
            var prefix = "-" + key + "=";
            foreach (var arg in Environment.GetCommandLineArgs())
            {
                if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return arg.Substring(prefix.Length);
            }

            return null;
        }
    }
}
