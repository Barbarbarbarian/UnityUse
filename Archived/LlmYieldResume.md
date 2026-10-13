# Feature Proposal: Yield to LLM while executing an UCMD script, and resume the execution.

## Overview
让 UCMD 语言和运行时可实现在执行过程中，把控制权暂时交还给 LLM based agent，随后 LLM Agent 继续执行的功能。

## 目标
在 UCMD 执行过程中，如果内部状态较为复杂，可用此功能让 LLM 现场判断，决定程序下一步走向。或完成靠预定义算法难以描述的复杂配置。即把 LLM Agent 当作一个强大、灵活的函数，其“算法”就是自然语言。

## 执行流程
假设有这样一个脚本：
```ucmd
DoSometingStuff(); // State changed, but in a complicated way.
var llmRetVal = yieldToLlm($"Instruction To LLM with arguments: arg1 = {arg1}", responseFormatInJsonSchema);
if (llmRetVal != null) {
    TipBar.text = llmRetVal.tip;
}
```

1. `DoSomethingStuff();` 正常执行
2. 执行到 `yieldToLLM()` 时，执行器给 LLM 指令(可通过格式化字符串方式注入参数) 和返回数据类型定义。生成一个会话 ID，然后暂停，保持状态，把控制权交还给 LLM Agent。
3. LLM Agent 完成必要工作后，使用 CLI 或 MCP 的 resume(session_id, retVal) 工具（新增），继续刚才的执行，并传入参数
4. 脚本运行时接收到来自 LLM 返回的信息，继续执行。

## 待定
- 返回的类型：是纯文本好（足够简单），还是允许支持其他基本类型，甚至使用 JSON Schema 来做更复杂的类型定义
- LLM 离线时的 fallback 机制。类似上述示例代码的判空机制是否够用
- LLM Agent 在脚本解释器暂停后没有继续执行，而是再执行一个 execute_script 工具调用时，旧的 session 该怎么处理？
- 更多合理的、有趣、有创意的使用场景