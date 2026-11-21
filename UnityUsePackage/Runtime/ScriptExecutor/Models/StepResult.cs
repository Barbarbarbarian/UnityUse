namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 单步执行结果
    /// </summary>
    internal class StepResult
    {
        /// <summary>
        /// 是否执行完成
        /// </summary>
        public bool IsComplete { get; set; }

        /// <summary>
        /// 当前执行的行号（1-based）
        /// </summary>
        public int CurrentLine { get; set; }

        /// <summary>
        /// 当前执行的列号（1-based）
        /// </summary>
        public int CurrentColumn { get; set; }

        /// <summary>
        /// 当前执行的语句描述
        /// </summary>
        public string StatementDescription { get; set; }

        /// <summary>
        /// 执行后的返回值（如果有）
        /// </summary>
        public object ReturnValue { get; set; }

        /// <summary>
        /// 变量快照（执行后）
        /// </summary>
        public VariableSnapshot Variables { get; set; }

        /// <summary>
        /// 是否有错误
        /// </summary>
        public bool HasError { get; set; }

        /// <summary>
        /// 错误信息
        /// </summary>
        public string ErrorMessage { get; set; }

        /// <summary>
        /// 语句执行时间（毫秒）
        /// </summary>
        public double ExecutionTimeMs { get; set; }

        /// <summary>
        /// 是否命中断点
        /// </summary>
        public bool HitBreakpoint { get; set; }
    }
}