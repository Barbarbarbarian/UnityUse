# 嵌入文档目录（Docs/Embedded/）

这里的内容会在编译时经 `UnityUseCore.csproj` 的 `<EmbeddedResource>` 嵌入程序集，
由 `DocCatalog` 运行时读取——**外部文本文件是唯一源**，二进制里的内容是构建产物。

- `usl_ref/<section>.md` → MCP 工具 `usl_ref(section)` 的各节；`overview.md` = 无参速览
- `script_ref/<section>.md` → MCP 工具 `script_ref(section)` 的各节；`overview.md` = 无参速览（机械拼接生成，见 tools/gen-docs-overview）
- `workflow/overview.md` → MCP 工具 `workflow()` 的全部内容

规则：
- 文件名即工具的 section 参数（全小写）；新增/删除文件必须同步 `UnityUseCore.csproj`
  的显式嵌入清单（防腐化测试 `EmbeddedDocsCatalogTests` 会拦住漂移）
- 这里只放"会被嵌入二进制"的内容；人类向大文档（UserManual、DesignDecisions 等）不进此目录
