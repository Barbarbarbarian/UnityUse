#nullable enable
using System;
using System.Collections.Generic;
using System.IO;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// UCMD scratch 文件写管道（NU-182 v1 裁决）：writeText/writeBytes 两个内建的唯一实现面。
    /// 设计契约（裁决记录在 Casier NU-182，勿单点放宽）：
    ///   唯一写根 &lt;project&gt;/Temp/UnityUse（ephemeral：编辑器重启即清；Assets 外无导入/编译
    ///   触发；.git/Packages/Library 外无完整性攻击面）；Editor-only 显式门；检查管道逐步
    ///   fail-closed（形态→解析→包含→reparse→名称→预算）；每次成功写都有审计日志行。
    /// 内建为名字分发不经反射漏斗——SafetyChecker/RuntimeTypeGuard 拦截面不随本能力扩张。
    /// </summary>
    internal static class ScratchFileWriter
    {
        // 可执行/代码承载扩展名 deny：minting policy 而非 execution assessment——Temp 里本无
        // 自动执行触发器，这张表防的是"文件旅行"（harness 复制带出、网络共享、未来重构出新
        // 写根）。前四项与 RuntimeTypeGuard.CodeAssetExtensions 同源引用（单一事实源）。
        private static readonly string[] DeniedExtensions = BuildDeniedExtensions();

        private static string[] BuildDeniedExtensions()
        {
            var list = new List<string>(RuntimeTypeGuard.CodeAssetExtensions);
            list.AddRange(new[]
            {
                ".so", ".dylib", ".bundle", // native plugins (cross-platform hosts)
                ".unitypackage",            // import executes the embedded asset pipeline (supply-chain primitive)
                ".exe", ".bat", ".cmd", ".ps1", ".sh", ".jar",
                ".msi", ".reg", ".lnk", ".scr", ".com",
                ".pif",                     // 16-bit launcher: direct path dead on x64 (no NTVDM) but 32-bit
                                            // hosts / otvdm-winevdm revive it and files travel — zero cost, kept (NU-182)
            });
            return list.ToArray();
        }

        /// <summary>writeText(path, text)：UTF-8 无 BOM——File.ReadAllText 可原样读回。</summary>
        public static string WriteText(ExecutionContext context, object[] args)
        {
            if (args.Length != 2 || args[0] is not string)
                throw Usage("writeText", "writeText(path, text)");
            if (args[1] is not string)
                throw TypeMismatch("writeText", "a text string", args[1], "writeBytes(path, bytes)");
            return Write(context, (string)args[0],
                System.Text.Encoding.UTF8.GetBytes((string)args[1]));
        }

        /// <summary>writeBytes(path, bytes)：原始字节面（EncodeToPNG 等）。只收 byte[]。</summary>
        public static string WriteBytes(ExecutionContext context, object[] args)
        {
            if (args.Length != 2 || args[0] is not string)
                throw Usage("writeBytes", "writeBytes(path, bytes)");
            if (args[1] is not byte[] raw)
                throw TypeMismatch("writeBytes", "a byte array", args[1], "writeText(path, text)",
                    listHint: args[1] is List<byte> ? " (for a List<byte> call .ToArray() first)" : null);
            return Write(context, (string)args[0], raw);
        }

        /// <summary>
        /// 共用落盘管道。检查顺序即语义（逐步 fail-closed）：
        /// Editor 门 → 形态拒绝（UNC/设备/ADS）→ 解析 → scratch 根包含 → reparse fail-closed
        /// → 名称策略 → 预算 → 落盘 + 审计行。
        /// </summary>
        public static string Write(ExecutionContext context, string path, byte[] payload)
        {
            // ① Editor-only 显式门：不能用 projectRoot==null 判定——player 上 dataPath 推导到
            //    构建产物目录旁（streamingAssets 类危害会凭空多出一条写通道）
            if (!UnityEngine.Application.isEditor)
                throw new ScriptRuntimeException(
                    "writeText/writeBytes are unavailable in Player builds — scratch writes are an " +
                    "Editor-only capability. Run the operation in the Unity Editor, or ask the user.");

            if (string.IsNullOrWhiteSpace(path))
                throw new ScriptRuntimeException("writeText/writeBytes: path must be a non-empty string.");

            var root = Path.GetFullPath(GetScratchRoot());

            // ② 形态拒绝：UNC（\\server\share）与设备路径（\\?\、\\.\）同以 \\ 开头；
            //    NTFS ADS（file:stream）= 盘符冒号之外的任何冒号（盘符后必须紧跟分隔符）
            if (path.StartsWith("\\\\", StringComparison.Ordinal))
                throw new ScriptRuntimeException(
                    $"writeText/writeBytes: UNC/device path forms are rejected — scratch writes are " +
                    $"confined to {root}");
            var colon = path.IndexOf(':');
            if (colon >= 0)
            {
                var isDriveSpec = colon == 1 && path.Length > 2 &&
                                  (path[2] == '/' || path[2] == '\\') &&
                                  path.IndexOf(':', 2) < 0;
                if (!isDriveSpec)
                    throw new ScriptRuntimeException(
                        $"writeText/writeBytes: path '{path}' contains a colon beyond a drive spec " +
                        "(NTFS alternate data stream form?) — rejected. Plain paths inside the scratch " +
                        $"directory only ({root})");
            }

            // ③ 解析：相对路径按 scratch 根解析（writeText("a.txt") 即落 scratch——沙箱便利面，
            // 与读白名单的工程根语义刻意不同；绝对路径仍须落在 scratch 内，由 ④ 收口）；
            // GetFullPath 抛出 = 拒绝
            string full;
            try
            {
                var combined = Path.IsPathRooted(path) ? path : Path.Combine(root, path);
                full = Path.GetFullPath(combined);
            }
            catch
            {
                throw new ScriptRuntimeException(
                    $"writeText/writeBytes: path '{path}' could not be resolved to an absolute path.");
            }

            // ④ 包含：仅对 scratch 根（比五个读根更窄）
            if (!BuiltinFunctions.IsWithinRoot(full, root))
                throw new ScriptRuntimeException(
                    $"writeText/writeBytes: path '{path}' is outside the scratch directory. Scratch writes " +
                    $"are confined to {root} (ephemeral — wiped on editor restart). For durable project " +
                    "artifacts use ProjectWindowUtil.CreateAssetWithContent (non-code assets) or your " +
                    "host-side file tools; for anything outside the project, ask the user.");

            // ⑤ reparse fail-closed：已存在路径的任一组件（含 scratch 根自身与被覆盖的目标文件）
            //    带 ReparsePoint 即拒——GetFullPath 不解析 junction/symlink，包含判定是字符串级的；
            //    .NET Standard 2.1 无 ResolveLinkTarget，故拒绝穿过而非解析（TOCTOU 残余已记录接受）
            ThrowIfReparsePointOnPath(root, full);

            // ⑥ 名称策略：dotfile + 可执行/代码承载扩展名（大小写不敏感）
            var fileName = Path.GetFileName(full);
            if (fileName.StartsWith(".", StringComparison.Ordinal))
                throw new ScriptRuntimeException(
                    $"writeText/writeBytes: dotfiles are rejected ('{fileName}') — write regular named files.");
            var ext = Path.GetExtension(fileName);
            if (!string.IsNullOrEmpty(ext))
            {
                foreach (var denied in DeniedExtensions)
                {
                    if (string.Equals(ext, denied, StringComparison.OrdinalIgnoreCase))
                        throw new ScriptRuntimeException(
                            $"writeText/writeBytes: extension '{ext}' is code/executable-bearing — content " +
                            "written there can compile and run when it travels out of the scratch directory. " +
                            "Write data files (.txt/.json/.png/...); for anything that must be executable, " +
                            "use your host-side file tools or ask the user.");
                }
            }

            // ⑦ 预算：单次 + 脚本累计（护栏——脚本不得自抬，见 RuntimeTypeGuard 的 ExecutorSettings 封禁）
            if (payload.Length > context.MaxScratchWriteBytes)
                throw new ScriptRuntimeException(
                    $"writeText/writeBytes: {payload.Length} bytes exceeds the per-write limit " +
                    $"({context.MaxScratchWriteBytes}). Split the artifact, or ask the user to raise " +
                    "'Max Scratch Write Bytes' in the UnityUse Control Panel.");
            if (context.ScratchWriteByteCount + payload.Length > context.MaxScratchWriteBytesPerScript)
                throw new ScriptRuntimeException(
                    $"writeText/writeBytes: cumulative scratch writes would exceed the per-script limit " +
                    $"({context.MaxScratchWriteBytesPerScript} bytes). Write less in one script, or ask the " +
                    "user to raise 'Max Scratch Write Bytes Per Script' in the UnityUse Control Panel.");

            // ⑧ 落盘 + 审计行（刻意不含内容预览：换行注入可伪造日志行，而日志通道与系统消息共享）
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(full, payload);
            context.ScratchWriteByteCount += payload.Length;
            var rel = full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            UnityEngine.Debug.Log($"[UnityUse] scratch write: {rel} ({payload.Length} bytes)");
            return full;
        }

        /// <summary>scratch 根：&lt;project&gt;/Temp/UnityUse（宿主侧首用即建，编辑器重启随 Temp 清空）。</summary>
        internal static string GetScratchRoot()
        {
            var projectRoot = BuiltinFunctions.GetProjectRoot();
            return Path.Combine(projectRoot ?? "", "Temp", "UnityUse");
        }

        /// <summary>
        /// 从 scratch 根向下逐组件检查 reparse（含根自身与已存在的目标文件）：任一已存在组件
        /// 是 junction/symlink 即拒。首个不存在的组件之后必然全是新路径，停止检查。
        /// </summary>
        private static void ThrowIfReparsePointOnPath(string root, string full)
        {
            CheckNotReparse(root);
            var cur = root;
            var rel = full.Substring(root.Length)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parts = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (var p in parts)
            {
                if (string.IsNullOrEmpty(p)) continue;
                cur = Path.Combine(cur, p);
                if (Directory.Exists(cur) || File.Exists(cur))
                    CheckNotReparse(cur);
                else
                    break;
            }
        }

        private static void CheckNotReparse(string path)
        {
            FileAttributes attr;
            try { attr = File.GetAttributes(path); }
            catch { return; } // 竞态中消失 = 后续 IO 自然失败，无需在此拦截
            if ((attr & FileAttributes.ReparsePoint) != 0)
                throw new ScriptRuntimeException(
                    $"writeText/writeBytes: path '{path}' passes through a junction/symlink (reparse " +
                    "point) — writes must stay physically inside the scratch directory. Write to a " +
                    "real path inside it.");
        }

        private static ScriptRuntimeException Usage(string fn, string signature) => new(
            $"{fn} expects exactly {signature}. Example: {fn}(\"subdir/name.ext\", data)");

        private static ScriptRuntimeException TypeMismatch(
            string fn, string expected, object? actual, string sibling, string? listHint = null) => new(
            $"{fn} expects {expected} as its second argument, got " +
            $"{actual?.GetType().Name ?? "null"}. For the other channel use {sibling}{listHint}");
    }
}
