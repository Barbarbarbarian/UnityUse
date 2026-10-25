# Nova Unity MCP Skill

Agent Skill for Nova Unity MCP，帮助 AI Agent 了解 Nova Unity MCP 的用法，让它更好地操作 Unity 编辑器。

## 安装

### 方式一：个人 Skill（推荐）

将 `NovaUnityMcpSkill` 目录复制到你的个人 skills 目录（以 Claude Code 为例）：

```bash
# Windows
xcopy /E /I NovaUnityMcpSkill %USERPROFILE%\.claude\skills\nova-unity

# macOS / Linux
cp -r NovaUnityMcpSkill ~/.claude/skills/nova-unity
```

### 方式二：项目 Skill

将目录放在项目的 `.claude/skills/` 下：

```
YourUnityProject/
├── .claude/
│   └── skills/
│       └── nova-unity/
│           └── SKILL.md
└── ...
```

## 使用

安装后，在 Agent 中可以通过以下方式使用：

### 自动触发

当你的请求涉及 Unity 操作时，Agent 会自动加载此 skill：

```
帮我创建一个立方体放在 (0, 5, 0)
查看场景层级结构
把 Player 物体移动到原点
```

### 手动调用

```
/nova-unity
```

## Skill 内容

此 skill 包含：

- **工作流程指南**：连接、探索、执行的完整流程
- **脚本语言要点**：UCMD 语法的核心特性
- **常用任务示例**：批量创建、查找修改、操作选中物体
- **Addon 复用**：如何创建可复用的脚本
- **调试技巧**：日志、Script Debugger 使用

## 相关文档

- [Nova Unity MCP 主项目](../README.md)
- [工具说明](../Docs/Tools.md)
- [脚本语言](../Docs/ScriptLanguage.md)
- [架构设计](../Docs/ARCHITECTURE.md)

## 许可证

Apache License Version 2.0