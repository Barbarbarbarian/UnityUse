## do-while 循环（2026-10）

先体后条件——体至少执行一次（`while (false)` 对照零次）：

```csharp
var i = 0;
do {
    i = i + 1;
} while (i < 3);   // 注意结尾分号
```

作用域/限流/信号与 while 同款：体级作用域、`break` 退出、`continue` 回到条件判断。步进调试器中整块原子执行（while 有步进帧，do-while 首迭代"先体后条件"与帧机不合）。

---

## switch 语句（2026-10）

经典 C# 形态：case 按节顺序**求值对比**（非常量 case 可用——解释器天然支持，比 C# 的常量限制宽松）、`default` 兜底、无匹配无 default 时穿透出 switch 继续执行。

```csharp
switch (mode) {
    case 1:
        print("one");
        break;
    case 2:
    case 3:            // 多标签共享一节
        print("two-or-three");
        break;
    default:
        print("other");
        break;
}
```

与 C# 的差异（宽松化）：
- **节尾隐式 break**——无 fallthrough；漏写 `break` 不会串节（C# 编译错误，UCMD 宽松处理）
- **case 表达式允许非常量**（C# 要求编译期常量）
- **每节独立作用域**（C# 的 switch 全节共享一个作用域，UCMD 分节隔离更安全）

行为要点：`break` 只退出 switch（循环内的 switch 不影响循环）；`continue`/`return` 照常向外传播；对比用 `==` 同语义（字符串/枚举/数值跨类型）。`goto case` 与 C# 8 switch 表达式不在范围。

---

## 完整示例

```csharp
// 创建红、蓝、黄三个立方体
var positions = new[] { new Vector3(-2, 0, 0), new Vector3(0, 0, 0), new Vector3(2, 0, 0) };
var colors = new[] { Color.red, Color.blue, Color.yellow };
var names = new[] { "RedCube", "BlueCube", "YellowCube" };

for (var i = 0; i < 3; i++) {
    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cube.name = names[i];
    cube.transform.position = positions[i];

    var renderer = cube.GetComponent<MeshRenderer>();
    var material = new Material(Shader.Find("Standard"));
    material.color = colors[i];
    renderer.material = material;
}
```
