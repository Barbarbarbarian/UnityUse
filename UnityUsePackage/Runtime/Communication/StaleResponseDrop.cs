#nullable enable
using System.Collections.Generic;

namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// NU-144 B 半条：被丢的迟到响应按命令性质分级。只读命令的丢弃是例行内部簿记
    /// （Log 级——重连/域重载窗口里必然发生，不占用户的警告通道，A 半条已落地）；
    /// 副作用命令的丢弃是可操作信息（Warning 级）：命令已在 Unity 侧执行完——响应
    /// 都生成了——而发起它的那条连接已被替换，客户端只会看到超时/断连，盲目重试
    /// 会把非幂等脚本再跑一遍。未知命令按副作用处置（fail-closed：漏一条比多一条
    /// 噪声贵）。按 id 查"这个请求执行了没有"的入口由本日志承担：Warning 携带
    /// request id，get_logs --filter &lt;id&gt; 即查（不另开命令面）。
    /// </summary>
    internal static class StaleResponseDrop
    {
        /// <summary>
        /// 纯读取/查询命令：重试不可能重复任何有意义的工作。判据是"对状态的零写入"
        /// ——capture_screenshot 写 PNG、scan_test 落盘 stub 并触发编译，都按副作用
        /// 处置。新命令默认落入副作用桶，加只读命令时来这里登记。
        /// </summary>
        private static readonly HashSet<string> ReadOnlyCommands = new()
        {
            "ping", "status", "usl_status", "get_logs", "get_object",
            "list_hierarchy", "list_addons", "find_objects", "find_references",
            "debug_get_state", "profile_analyze",
        };

        public static bool IsReadOnly(string? commandLabel) =>
            commandLabel != null && ReadOnlyCommands.Contains(commandLabel);

        /// <summary>
        /// 组装被丢响应的日志行（不带 [UnityUse] 前缀，调用方自加）。
        /// 返回 (是否 Warning 级, 文本)。
        /// </summary>
        public static (bool warning, string message) Compose(
            string? commandLabel, long staleGeneration, long currentGeneration, string responseJson)
        {
            var tag = ResponseTrace.Tag(responseJson);
            var label = commandLabel ?? "unknown";
            if (IsReadOnly(label))
            {
                return (false,
                    $"Dropping stale response for pipe generation {staleGeneration} " +
                    $"(current {currentGeneration}) [command: {label}]{tag}");
            }
            return (true,
                $"Stale response dropped — the client connection that issued this command was replaced " +
                $"(pipe generation {staleGeneration} -> {currentGeneration}) [command: {label}]{tag}. " +
                "The command ALREADY RAN on the Unity side; a client retry re-runs it. " +
                "For non-idempotent scripts, check get_logs (filter by this id) before retrying.");
        }
    }
}
