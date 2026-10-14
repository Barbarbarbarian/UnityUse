## 程序集与类型访问范围

UCMD 是**解释执行**（反射），不是编译到某个固定程序集——脚本可以访问**运行时已加载的所有程序集**中的类型，包括：

- **UnityEngine**：`GameObject`, `Transform`, `Camera`, `Vector3` 等
- **UnityEditor**（仅 Editor 环境）：`Selection`, `AssetDatabase` 等
- **项目程序集**：`Assembly-CSharp` 及自定义 asmdef 程序集
- **Package 程序集**：只要 Package 已被加载（如 Cinemachine、TextMeshPro、URP 等），其类型可用短名（经显式 `using` 或全程序集唯一后缀兜底，如 `CinemachineVirtualCamera`）或全名访问

```csharp
// 第三方 Package 类型可直接用（前提：Package 已安装并加载）
var vc = cam.GetComponent<CinemachineVirtualCamera>();
var composer = vc.GetCinemachineComponent<CinemachineComposer>();
```

使用要点：

- **方法/属性名必须与 C# API 完全一致**（大小写敏感）。写错名字会得到 `Method not found` / `Member not found` 错误——此时先用 `listTypesInAssembly` / `findType` 确认类型名，再核对 API 文档中的准确拼写
- **只能访问 public 成员**。私有/受保护成员（含 `[SerializeField]` 私有字段）用 `PropUtils.GetProperty/SetProperty`（Editor）或 `DebugUtils`（只读）
- **类型解析失败时**（如 `GetComponent<T>()` 报"无法解析类型"）：用 `findType(name)` 查全名，或加 `using` 指令，见下方"类型诊断函数"
- **探索可用类型**：`listAssemblies()` 列程序集，`listTypesInAssembly(asm, "*关键词*")` 列类型，`findType(name)` 查全名

> 注意：类型可访问 ≠ 方法可调用。部分类型的部分 API 受安全沙箱限制（见"安全限制"）。
