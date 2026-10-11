# EmbeddedDocsCatalogTests

`EmbeddedDocsCatalogTests.cs`（上级目录）是嵌入文档的防腐化门禁：断言
`Docs/Embedded/**` 磁盘文件 == UnityUseCore 程序集的嵌入资源（csproj 显式清单
为契约）。以 .NET 10 file-based app 运行：

```bash
dotnet run tools/EmbeddedDocsCatalogTests.cs
```

- `MISSING in assembly`：磁盘有文件但 csproj 清单没列（或忘了重编译）
- `CONTENT DRIFT`：文件改了但程序集是旧的（重编译即可）
- `STALE in assembly/manifest`：清单列了不存在的文件

发布前与 CI 建议各跑一次；headless Unity 测试域与本测试互不替代。
