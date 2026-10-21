## 目标语法与坐标系

坐标系**唯一**：屏幕像素，左下原点，y 向上。无归一化、无百分比、无左上原点翻转。

| 写法 | 含义 |
|------|------|
| `Canvas/Panel/OKBtn` | 路径（默认形态，无需前缀；点击其屏幕中心） |
| `OKBtn` | 单段路径 |
| `scene:MainScene/Canvas/Btn` | 场景限定（多场景同名根消歧；DDOL 管理器用 `scene:DontDestroyOnLoad/...`） |
| `@Canvas/HUD/StartBtn` | @ 是显式糖，同路径 |
| `@Canvas/HUD/StartBtn +0,-40` | 元素中心 + 像素偏移（上 40px） |
| `"Scroll View/Content/SlotA"` | 引号路径：名字含空格/特殊字符（list_hierarchy 复制即用） |
| `960,540` | 裸屏幕坐标（点击依赖射线，编辑模式不可用——用路径） |

**路径寻址与其他场景命令（get_object/list_hierarchy/find_objects）同一语义**：
统一走 SceneAddress——get_object 返回的 path（带前导斜杠）可直接复制使用；
多场景同名根按加载顺序取第一个（需要消歧时用 scene: 前缀）。交互动词要求目标
activeInHierarchy（错误区分"未找到"与"找到但未激活"——后者提示 wait-until-active）。

**优先级**：路径/@path → get_object 的 screen_rect → 带标注截图（最后手段）。
CanvasScaler/相机换算链只在 Unity 侧发生——永远不要自己换算 UI 局部坐标。
3D 物体（有 Collider/Renderer）路径同样可用（bounds 投影，报告所用相机）。
