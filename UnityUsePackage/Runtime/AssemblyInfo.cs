using System;
using System.Runtime.CompilerServices;

// 程序集级声明，使 ANTLR 生成代码携带的 [CLSCompliant(false)] 有意义（消除 CS3021）
[assembly: CLSCompliant(false)]

// Editor 程序集（asmdef name "UnityMcp.Editor"，注意与文件名 UnityUse.Editor 不同）
// 复用运行时安全工具：ScriptCommands 的脚本路径沙箱（execute_script P1-1）与
// BuiltinFunctions 的 IO 白名单共用同一边界判定，避免安全逻辑出现两份漂移副本
[assembly: InternalsVisibleTo("UnityMcp.Editor")]

// 测试程序集（2026-10 asmdef 互操作批次）：短名后缀兜底/失败路径诊断的单元测试
// 需要访问 internal 的 FindTypesByShortName / BuildShortNameResolutionHint 等
[assembly: InternalsVisibleTo("UnityMcp.Editor.Tests")]
[assembly: InternalsVisibleTo("UnityMcp.Runtime.Tests")]
