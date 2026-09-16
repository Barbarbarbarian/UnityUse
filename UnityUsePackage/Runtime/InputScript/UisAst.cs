#nullable enable
using System;
using System.Collections.Generic;

namespace UnityUse.InputScript
{
    /// <summary>严重度修饰符：默认居中；?（Tolerant）失败降级为记录在案的警告；!（Strict）遮挡也升级为失败。</summary>
    public enum UisSeverity
    {
        None,
        Tolerant,
        Strict
    }

    /// <summary>脚本状态：idle → running → 终态（completed/failed/aborted）。</summary>
    public enum UisStatus
    {
        Idle,
        Running,
        Completed,
        Failed,
        Aborted
    }

    /// <summary>终态原因（finished_reason 字段）。</summary>
    public enum UisFinishReason
    {
        None,           // 非终态
        End,            // 正常跑完
        StepFailed,     // 中间步骤失败（默认早停）
        WaitFailed,     // wait-until-* 超时
        Timeout,        // 调用级/全局超时
        Aborted,        // abort_input
        DomainReload    // 进出 Play 域重载杀死
    }

    public abstract class UisArg
    {
        public int Line;
    }

    public sealed class UisStringArg : UisArg
    {
        public string Value = string.Empty;   // 已去引号、反转义
    }

    public sealed class UisNumberArg : UisArg
    {
        public double Value;
        public string? Unit;                  // null | f | ms | s（驱动层校验）
    }

    public sealed class UisCoordArg : UisArg
    {
        public double X, Y;
    }

    public sealed class UisPathArg : UisArg
    {
        public string Path = string.Empty;
        public bool AtSign;
        public UisCoordArg? Offset;           // @path ±dx,±dy
    }

    public sealed class UisIdentArg : UisArg
    {
        public string Name = string.Empty;
    }

    public sealed class UisArrowArg : UisArg { }

    public abstract class UisStmt
    {
        public int Line;
        public UisSeverity Severity = UisSeverity.None;
        public string Verb = string.Empty;    // repeat 也算 verb 便于报错
    }

    public sealed class UisActionStmt : UisStmt
    {
        public List<UisArg> Args = new();
    }

    public sealed class UisRepeatStmt : UisStmt
    {
        public int Count;
        public List<UisStmt> Body = new();
    }

    /// <summary>解析错误（一次性全报；语法错误 + 语义校验错误混编，按行号排序）。</summary>
    public sealed class UisParseError
    {
        public int Line;
        public int Column;
        public string Message = string.Empty;
        /// <summary>修复建议（最近动词 / 单位写法等）。</summary>
        public string? Hint;
    }

    public sealed class UisTimeline
    {
        public List<UisStmt> Statements = new();
        public int TotalLines;                // 非空非注释行数（status 的 total_lines）
    }
}
