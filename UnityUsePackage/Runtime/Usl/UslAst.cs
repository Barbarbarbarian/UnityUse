#nullable enable
using System;
using System.Collections.Generic;

namespace UnityUse.Usl
{
    /// <summary>严重度修饰符：默认居中；?（Tolerant）失败降级为记录在案的警告；!（Strict）遮挡也升级为失败。</summary>
    internal enum UslSeverity
    {
        None,
        Tolerant,
        Strict
    }

    /// <summary>脚本状态：idle → running → 终态（completed/failed/aborted）。</summary>
    internal enum UslStatus
    {
        Idle,
        Running,
        Completed,
        Failed,
        Aborted
    }

    /// <summary>终态原因（finished_reason 字段）。</summary>
    internal enum UslFinishReason
    {
        None,           // 非终态
        End,            // 正常跑完
        StepFailed,     // 中间步骤失败（默认早停）
        WaitFailed,     // wait-until-* 超时
        Timeout,        // 调用级/全局超时
        Aborted,        // usl_abort
        DomainReload    // 进出 Play 域重载杀死
    }

    internal abstract class UslArg
    {
        public int Line;
    }

    internal sealed class UslStringArg : UslArg
    {
        public string Value = string.Empty;   // 已去引号、反转义
    }

    internal sealed class UslNumberArg : UslArg
    {
        public double Value;
        public string? Unit;                  // null | f | ms | s（驱动层校验）
    }

    internal sealed class UslCoordArg : UslArg
    {
        public double X, Y;
    }

    internal sealed class UslPathArg : UslArg
    {
        public string Path = string.Empty;
        public bool AtSign;
        public UslCoordArg? Offset;           // @path ±dx,±dy
    }

    internal sealed class UslIdentArg : UslArg
    {
        public string Name = string.Empty;
    }

    internal sealed class UslArrowArg : UslArg { }

    internal abstract class UslStmt
    {
        public int Line;
        public UslSeverity Severity = UslSeverity.None;
        public string Verb = string.Empty;    // repeat 也算 verb 便于报错
    }

    internal sealed class UslActionStmt : UslStmt
    {
        public List<UslArg> Args = new();
    }

    internal sealed class UslRepeatStmt : UslStmt
    {
        public int Count;
        public List<UslStmt> Body = new();
    }

    /// <summary>解析错误（一次性全报；语法错误 + 语义校验错误混编，按行号排序）。</summary>
    internal sealed class UslParseError
    {
        public int Line;
        public int Column;
        public string Message = string.Empty;
        /// <summary>修复建议（最近动词 / 单位写法等）。</summary>
        public string? Hint;
    }

    internal sealed class UslTimeline
    {
        public List<UslStmt> Statements = new();
        public int TotalLines;                // 非空非注释行数（status 的 total_lines）
    }
}
