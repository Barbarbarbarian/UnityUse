# UCMD 脚本语言速览（机械生成）

各章节全文经 `script_ref(section)` 获取；本速览为章节首段的自动拼接。

| section | 预览 |
|---|---|
| `addon` | Addon 文件使用 `.ucmd` 扩展名，放置在项目任意位置。文件开头可以添加元数据注释，用于在 `list_addons` 中显示脚本信息。 |
| `basic` | UCMD 脚本语言的核心设计理念为： |
| `builtin` | \| 变量 \| 类型 \| 说明 \| \|------\|------\|------\| \| `gameObject` \| GameObject \| 上下文物体（通过 `context_object_path` 指定） \| \| `transform` \| Transform \| 上下文物体的 Transform \| |
| `control` | 经典 C# 形态：case 按节顺序**求值对比**（非常量 case 可用——解释器天然支持，比 C# 的常量限制宽松）、`default` 兜底、无匹配无 default 时穿透出 switch 继续执行。 |
| `safety` | ### 安全模型（如实声明） |
| `types` | UCMD 是**解释执行**（反射），不是编译到某个固定程序集——脚本可以访问**运行时已加载的所有程序集**中的类型，包括： |

