#nullable enable
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// ProfilerDriver 访问的唯一入口——整个包只有本文件引用 UnityEditorInternal。
    /// ProfilerDriver 属于 internal 命名空间（官方文档标注 subject to change）：
    /// 版本漂移时（MissingMethodException 等）在 TryGetBufferRange 中吞掉并返回
    /// false，让命令层走"Profiler 缓冲无数据/API 不可用"的可操作错误分支；
    /// GetMainThreadView 抛 ProfilerApiException，由命令层统一转错误信息。
    /// </summary>
    internal static class ProfilerDriverAdapter
    {
        public static bool IsRecording
        {
            get
            {
                try { return ProfilerDriver.enabled; }
                catch { return false; }
            }
        }

        /// <summary>
        /// 当前正在采集的帧号（日志注帧用）。必须 enabled 且 lastFrameIndex 有效才返回 true——
        /// 停止录制后 lastFrameIndex 会残留旧值，直接读会污染之后的日志帧号。
        /// 另一污染源：edit 模式下仅开 enabled 不产帧（无 profileEditor 时一帧不录），
        /// lastFrameIndex 冻结在旧值——后续日志会全部堆到陈旧帧号上，故要求帧在流动
        /// （play 模式，或 profileEditor 开启的编辑器帧）。
        /// </summary>
        public static bool TryGetCurrentFrameIndex(out int frame)
        {
            frame = -1;
            try
            {
                if (!ProfilerDriver.enabled) return false;
                var last = ProfilerDriver.lastFrameIndex;
                if (last < 0) return false;
                if (!UnityEditor.EditorApplication.isPlaying && !ProfilerDriver.profileEditor) return false;
                frame = last;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>缓冲内可读帧区间（含端点）。无数据 / API 不可用返回 false。</summary>
        public static bool TryGetBufferRange(out int firstFrame, out int lastFrame)
        {
            firstFrame = 0;
            lastFrame = -1;
            try
            {
                lastFrame = ProfilerDriver.lastFrameIndex;
                if (lastFrame < 0) return false;
                firstFrame = ProfilerDriver.firstFrameIndex;
                if (firstFrame < 0) firstFrame = 0;
                return firstFrame <= lastFrame;
            }
            catch
            {
                lastFrame = -1;
                return false;
            }
        }

        /// <summary>StartSession 活跃标志（原生侧状态跨域重载存活，标志本身也放 SessionState）。</summary>
        private const string SessionFlagKey = "UnityUse.ProfilerSessionActive";

        /// <summary>开/关内存缓冲录制（ProfilerDriver.enabled，2019.1+ 直接可用）。</summary>
        public static void SetRecordingEnabled(bool enabled)
        {
            try
            {
                ProfilerDriver.enabled = enabled;
            }
            catch (Exception ex)
            {
                throw new ProfilerApiException($"failed to set profiler recording enabled={enabled}: {ex.Message}");
            }
        }

        /// <summary>
        /// 尝试开始 .data 会话录制（StartSession，**2023.1+ 才有**——2022.3 等版本编译期就没有该成员，
        /// 只能反射探测）。成功返回 true 并把会话标志写入 SessionState；当前版本没有该 API 返回 false
        /// （调用方降级内存缓冲模式），调用抛异常按失败处理。
        /// </summary>
        public static bool TryStartSessionRecording(string sessionFile)
        {
            var start = FindSessionMethod("StartSession");
            if (start == null) return false;

            try
            {
                var args = BuildInvokeArgs(start, sessionFile);
                start.Invoke(null, args);
                SessionState.SetBool(SessionFlagKey, true);
                return true;
            }
            catch (Exception ex)
            {
                var cause = ex.InnerException ?? ex;
                throw new ProfilerApiException($"failed to start profiler session '{sessionFile}': {cause.Message}");
            }
        }

        /// <summary>
        /// 停止录制：总是关 ProfilerDriver.enabled；若 SessionState 标志显示有 .data 会话
        /// 则再反射调 StopSession 定稿文件。
        /// </summary>
        public static void StopRecording()
        {
            SetRecordingEnabled(false);

            if (!SessionState.GetBool(SessionFlagKey, false)) return;
            try
            {
                FindSessionMethod("StopSession")?.Invoke(null, null);
            }
            catch (Exception ex)
            {
                var cause = ex.InnerException ?? ex;
                throw new ProfilerApiException($"failed to finalize profiler session file: {cause.Message}");
            }
            finally
            {
                SessionState.SetBool(SessionFlagKey, false);
            }
        }

        /// <summary>按名查 ProfilerDriver 的会话方法（StartSession/StopSession）；无则 null。</summary>
        private static System.Reflection.MethodInfo? FindSessionMethod(string name)
        {
            try
            {
                return typeof(ProfilerDriver).GetMethods()
                    .FirstOrDefault(m => m.Name == name && m.IsStatic && m.IsPublic);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>构造 Invoke 参数：首参给文件路径，其余可选参数用 Type.Missing 填默认值。</summary>
        private static object?[] BuildInvokeArgs(System.Reflection.MethodInfo method, string sessionFile)
        {
            var parameters = method.GetParameters();
            var args = new object?[parameters.Length];
            for (var i = 0; i < parameters.Length; i++)
            {
                args[i] = i == 0 ? (object?)sessionFile : System.Type.Missing;
            }
            return args;
        }

        /// <summary>探测线程索引的上限（主线程 0 之后通常 1=Render Thread，再后是 job/worker）。</summary>
        private const int MaxThreadProbe = 8;

        /// <summary>
        /// 找到指定帧"Render Thread"的 threadIndex。2022.3 等版本没有公开的线程枚举 API
        /// （GetThreadsBuffered 不存在），改为探测：逐个打开 threadIndex 的视图读 threadName。
        /// 连续 2 个无效索引视为线程表尽头，提前终止。probeNote 记录探测结果（诊断用）。
        /// </summary>
        public static bool TryFindRenderThreadIndex(int frameIndex, out int threadIndex, out string probeNote)
        {
            threadIndex = -1;
            var note = new System.Text.StringBuilder();
            var consecutiveInvalid = 0;
            for (var i = 1; i <= MaxThreadProbe; i++)
            {
                try
                {
                    using var view = GetThreadView(frameIndex, i);
                    note.Append(i).Append(':').Append(view.threadName).Append(' ');
                    if (view.threadName == "Render Thread")
                    {
                        probeNote = note.ToString();
                        threadIndex = i;
                        return true;
                    }
                    consecutiveInvalid = 0;
                }
                catch (ProfilerApiException)
                {
                    // 该 threadIndex 无数据：连续 2 个视为尽头
                    note.Append(i).Append(":invalid ");
                    consecutiveInvalid++;
                    if (consecutiveInvalid >= 2) break;
                }
                catch (Exception ex)
                {
                    // 其他异常（版本漂移/参数越界）：记录类型后终止探测
                    note.Append(i).Append(":error(").Append(ex.GetType().Name).Append(") ");
                    break;
                }
            }
            probeNote = note.ToString();
            return false;
        }

        /// <summary>
        /// 打开指定帧指定线程的层级视图（主线程 threadIndex=0，渲染线程见 TryGetRenderThreadIndex）。
        /// 视图是 IDisposable，调用方必须 using 释放。
        /// 帧被缓冲滚掉或 API 漂移时抛 ProfilerApiException。
        /// </summary>
        public static HierarchyFrameDataView GetThreadView(int frameIndex, int threadIndex)
        {
            // 部分版本无 (frame, thread) 简化重载，显式走完整签名（Default 视图 = 录制时的树形）
            var view = ProfilerDriver.GetHierarchyFrameDataView(
                frameIndex, threadIndex,
                HierarchyFrameDataView.ViewModes.Default,
                HierarchyFrameDataView.columnTotalTime, false);
            if (!view.valid)
                throw new ProfilerApiException($"no valid frame data for frame {frameIndex} thread {threadIndex} (rolled off the buffer?)");
            return view;
        }

        /// <summary>打开指定帧的主线程层级视图（threadIndex 0 = Main Thread，官方文档示例同款）。</summary>
        public static HierarchyFrameDataView GetMainThreadView(int frameIndex)
        {
            return GetThreadView(frameIndex, 0);
        }
    }

    /// <summary>Profiler API 不可用/行为异常的统一异常（仅包内部使用）。</summary>
    internal class ProfilerApiException : Exception
    {
        public ProfilerApiException(string message) : base(message) { }
    }
}
