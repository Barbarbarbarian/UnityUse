#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace UnityUse.Runtime.Models
{
    /// <summary>
    /// GameObject 信息（用于序列化）
    /// </summary>
    [Serializable]
    internal class GameObjectInfo : AssetInfo
    {
        /// <summary>
        /// 格式化 Layer 数值为 "5 (UI)" 格式
        /// </summary>
        public static string FormatLayer(int layer)
        {
            var name = UnityEngine.LayerMask.LayerToName(layer);
            return string.IsNullOrEmpty(name) ? layer.ToString() : $"{layer} ({name})";
        }

        /// <summary>
        /// get_object 详情（RuntimeCommands.BuildGameObjectDetail）与层级树节点
        /// （SceneHierarchy.BuildNode）共用的 10 字段基座——两处曾各写一份逐字相同的
        /// 初始化器。组件列表由调用方按各自契约填充（详情含 properties/note，树节点
        /// 仅类型 + enabled）。
        /// </summary>
        public static GameObjectInfo CreateBase(UnityEngine.GameObject go)
        {
            return new GameObjectInfo
            {
                instance_id = go.GetInstanceID(),
                name = go.name,
                path = Utils.SceneHierarchy.GetPath(go),
                scene = go.scene.IsValid() ? go.scene.name : "",
                active = go.activeInHierarchy,
                active_self = go.activeSelf,
                childCount = go.transform.childCount,
                tag = go.tag,
                layer = FormatLayer(go.layer)
            };
        }

        public string path = string.Empty;
        /// <summary>所属场景名（DontDestroyOnLoad 场景的对象为 "DontDestroyOnLoad"，可用 scene: 限定地址寻址）。</summary>
        public string scene = string.Empty;
        public bool active = true;           // activeInHierarchy - 层级中的实际激活状态
        public bool active_self = true;      // activeSelf - 物体自身的激活状态
        public int childCount = 0;
        /// <summary>
        /// 有子物体但未随响应展开：list_hierarchy 的 depth 截断，或 get_object 按设计不含子树。
        /// true 时 childCount 是真实子物体数——用更大的 depth 重新 list_hierarchy，或按路径下钻。
        /// false 且 childCount > 0 而 children 缺席/少于 childCount，则是 include_inactive / scripts_only
        /// 过滤所致，加深 depth 也不会出现更多。
        /// </summary>
        public bool children_truncated;
        public string tag = "Untagged";
        /// <summary>
        /// Layer 值 + 名称。如 "5 (UI)"。
        /// </summary>
        public string layer = "0";
        public List<string> components = new();
        // 详细信息（仅 GetObject 时填充）
        public List<ComponentDetail> componentDetails = new();
        // 子物体（用于层级树结构）
        public List<GameObjectInfo>? children;
        /// <summary>
        /// 子物体导航摘要（get_object 带 children=true 时填充）：一页 stub 列表 + 真实总数。
        /// 与 children 树互斥——list_hierarchy 用 children，get_object 用本摘要下钻。
        /// CLI --json 模式会把本字段重命名为 children。
        /// </summary>
        public ChildrenSummary? children_summary;
        /// <summary>
        /// get_object --props 过滤（2026-10）：请求了但所有组件都未命中的字段名列表
        /// （按请求顺序）。仅在 props 过滤激活时填充，序列化时省略。
        /// </summary>
        public List<string>? missing;

        // === 屏幕几何计算字段（get_object 填充，UiScreenGeom 计算）===
        // 坐标约定：屏幕像素，左下原点，y 向上。UI 物体 = RectTransform 四角外接矩形；
        // 3D 物体 = bounds 八角投影（screen_camera 报告投影所用相机）。
        // 换算链只在 Unity 侧发生——消费方（LLM/agent）不做 CanvasScaler/相机换算。
        public float[]? screen_pos;          // [x, y] 点击点：UI=矩形中心，3D=bounds 投影中心
        public float[]? screen_rect;         // [x, y, w, h] 轴对齐外接矩形（UI 物体）
        public int[]? screen_size;           // [w, h] 计算时的屏幕分辨率（上下文）
        public string? screen_camera;        // 3D 投影所用相机名（默认 Camera.main）
        /// <summary>降级/边缘标注：编辑模式布局未驱动、相机背后等。空 = 无异常。</summary>
        public string? screen_geometry_note;

        // === Prefab 实例信息（Editor only，include_prefab_info=true 时填充）===
        // 是否为 Prefab 实例的一部分（场景中被实例化的 prefab）
        public bool is_prefab_instance;
        // 源 Prefab 资产路径（最近实例根对应）
        public string? prefab_asset_path;
        // 源 Prefab 资产类型：Regular/Variant/Model/MissingAsset
        public string? prefab_asset_type;
        // 实例连接状态：Connected/Disconnected/MissingAsset/NotAPrefab
        public string? prefab_instance_status;
        // 最近一层 Prefab 实例根的场景路径（nearest instance root）
        public string? nearest_prefab_instance_root;
        // 最外层 Prefab 实例根的场景路径（outermost instance root；与 nearest 不同则说明处于嵌套 prefab 内层）
        public string? outermost_prefab_instance_root;

        // === Prefab Override 摘要（include_prefab_overrides=true 时填充）===
        // 注意：Unity 的 PrefabUtility.GetObjectOverrides/GetAddedComponents 等 API 内部强制
        // 走 GetOutermostPrefabInstanceRoot，因此 override 总是基于【最外层实例根】计算。
        // 对嵌套实例查询时，override_scope_root 标明这些 override 实际归属的根，
        // override_scope_root != nearest_prefab_instance_root 说明是外层实例的 override（非该嵌套实例自己的）。
        public bool has_overrides;
        public int added_component_count;
        public int removed_component_count;
        public int added_gameobject_count;
        public int removed_gameobject_count;
        public int object_override_count;
        // override 归属的最外层实例根场景路径（始终等于 outermost_prefab_instance_root，单列以便明确语义）
        public string? override_scope_root;

        // === Prefab Override 详情（include_prefab_overrides=true 时填充）===
        public List<PrefabOverrideDetail>? prefab_overrides;
        public List<PrefabAddedComponent>? prefab_added_components;
        public List<PrefabRemovedComponent>? prefab_removed_components;
        public List<PrefabAddedGameObject>? prefab_added_gameobjects;

        // 条件序列化：空列表时不输出字段
        public bool ShouldSerializecomponents() => components.Count > 0;
        public bool ShouldSerializecomponentDetails() => componentDetails.Count > 0;
        public bool ShouldSerializechildren() => children != null && children.Count > 0;
        public bool ShouldSerializechildren_truncated() => children_truncated;
        public bool ShouldSerializechildren_summary() => children_summary != null;
        // 屏幕几何：仅在计算出值时输出（普通空物体/ prefab 资产不出字段，响应零膨胀）
        public bool ShouldSerializescreen_pos() => screen_pos != null;
        public bool ShouldSerializescreen_rect() => screen_rect != null;
        public bool ShouldSerializescreen_size() => screen_size != null;
        public bool ShouldSerializescreen_camera() => !string.IsNullOrEmpty(screen_camera);
        public bool ShouldSerializescreen_geometry_note() => !string.IsNullOrEmpty(screen_geometry_note);
        // Prefab 字段仅在 is_prefab_instance=true 且有内容时序列化；非 prefab 物体与 Runtime 端零膨胀
        public bool ShouldSerializeis_prefab_instance() => is_prefab_instance;
        public bool ShouldSerializeprefab_asset_path() => !string.IsNullOrEmpty(prefab_asset_path);
        public bool ShouldSerializeprefab_asset_type() => !string.IsNullOrEmpty(prefab_asset_type);
        public bool ShouldSerializeprefab_instance_status() => !string.IsNullOrEmpty(prefab_instance_status);
        public bool ShouldSerializeprefab_overrides() => prefab_overrides != null && prefab_overrides.Count > 0;
        public bool ShouldSerializeprefab_added_components() => prefab_added_components != null && prefab_added_components.Count > 0;
        public bool ShouldSerializeprefab_removed_components() => prefab_removed_components != null && prefab_removed_components.Count > 0;
        public bool ShouldSerializeprefab_added_gameobjects() => prefab_added_gameobjects != null && prefab_added_gameobjects.Count > 0;
        // override 摘要计数与 has_overrides：仅在 override_scope_root 被填充时序列化
        //（即 include_prefab_info 或 include_prefab_overrides 触发了计算；否则不输出，避免误报默认 false）
        public bool ShouldSerializehas_overrides() => !string.IsNullOrEmpty(override_scope_root);
        public bool ShouldSerializeadded_component_count() => !string.IsNullOrEmpty(override_scope_root);
        public bool ShouldSerializeremoved_component_count() => !string.IsNullOrEmpty(override_scope_root);
        public bool ShouldSerializeadded_gameobject_count() => !string.IsNullOrEmpty(override_scope_root);
        public bool ShouldSerializeremoved_gameobject_count() => !string.IsNullOrEmpty(override_scope_root);
        public bool ShouldSerializeobject_override_count() => !string.IsNullOrEmpty(override_scope_root);
        public bool ShouldSerializeoverride_scope_root() => !string.IsNullOrEmpty(override_scope_root);
        public bool ShouldSerializenearest_prefab_instance_root() => is_prefab_instance && !string.IsNullOrEmpty(nearest_prefab_instance_root);
        public bool ShouldSerializeoutermost_prefab_instance_root() => is_prefab_instance && !string.IsNullOrEmpty(outermost_prefab_instance_root);
    }

    /// <summary>
    /// Prefab 属性级 override（修改的属性）
    /// </summary>
    [Serializable]
    internal class PrefabOverrideDetail
    {
        public string path = string.Empty;   // 被修改属性的路径，如 "m_LocalPosition"
        public string type = string.Empty;   // override 类型描述
    }

    /// <summary>
    /// Prefab 实例上新增的组件
    /// </summary>
    [Serializable]
    internal class PrefabAddedComponent
    {
        public string path = string.Empty;   // 组件挂载的 GameObject 场景路径
        public string type = string.Empty;   // 组件类型名
    }

    /// <summary>
    /// Prefab 实例上删除的组件
    /// </summary>
    [Serializable]
    internal class PrefabRemovedComponent
    {
        public string path = string.Empty;   // 原组件所在 GameObject 场景路径
        public string type = string.Empty;   // 被删除的组件类型名
    }

    /// <summary>
    /// Prefab 实例上新增的子 GameObject
    /// </summary>
    [Serializable]
    internal class PrefabAddedGameObject
    {
        public string path = string.Empty;   // 新增物体的场景路径
        public string name = string.Empty;   // 新增物体名
    }

    /// <summary>
    /// 组件详细信息
    /// </summary>
    [Serializable]
    internal class ComponentDetail
    {
        public string type = string.Empty;
        public bool? enabled;  // null 表示组件没有 enabled 属性（如 Transform）
        public string properties = string.Empty;
        /// <summary>
        /// 结构化属性条目（仅 Editor get_object 填充）：key=序列化字段名，value=裸值
        /// （int/float/bool/string/数组/对象引用 InstanceId），display=人类可读装饰文本（含截断标记）。
        /// 与 properties 拼接文本并存：文本模式读 properties，--json 下游读本字段。
        /// </summary>
        public List<PropertyEntry>? property_entries;
        /// <summary>
        /// 组件级注记（2026-10-09 假字段清理）：不属于任何字段的诊断信息（如 RectTransform 的
        /// layout_source）。与字段列表视觉区分，不冒充可读写的属性；null 时序列化省略。
        /// </summary>
        public string? note;
    }

    /// <summary>
    /// 结构化属性条目。字段名即 --json 契约（key/value/display），下游会写死。
    /// </summary>
    [Serializable]
    internal class PropertyEntry
    {
        /// <summary>序列化字段名（如 m_GroundMask；截断标记行以 _ 开头，如 _truncated）。</summary>
        public string key = string.Empty;
        /// <summary>
        /// 裸值：int/long/bool/double/string/数组（List&lt;object&gt;）/对象引用为 InstanceId(int)。
        /// 无法忠实表达的类型为 null（读 display）。
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Include)] // 全局 Ignore 会丢弃 null，契约要求 value 键恒存在
        public object? value;
        /// <summary>带装饰与截断标记的人类可读文本（与 properties 拼接串中的展示一致）。</summary>
        public string display = string.Empty;
        /// <summary>
        /// 字段挂载注记（2026-10-09 假字段清理）：该字段的派生表示（m_LocalRotation →
        /// "euler: (x, y, z)"，局部欧拉/Inspector 语义）。文本模式渲染为紧邻字段的
        /// "── euler: …" 行；null（绝大多数字段）时序列化省略。
        /// </summary>
        public string? note;
    }

    /// <summary>
    /// 子物体导航摘要（get_object children=true）。字段名即 --json 契约。
    /// </summary>
    [Serializable]
    internal class ChildrenSummary
    {
        /// <summary>真实子物体总数（可能大于 items 条数）。</summary>
        public int total;
        /// <summary>true = items 因上限截断（上限 100），total 才是真实数。</summary>
        public bool truncated;
        public List<ChildObjectStub> items = new();
    }

    /// <summary>
    /// 子物体 stub——足够导航（id/name/active/childCount/components），不带属性。
    /// 注意 id 是 InstanceId（与 --json 契约一致，区别于其他结构的 instance_id 命名）。
    /// </summary>
    [Serializable]
    internal class ChildObjectStub
    {
        public int id;
        public string name = string.Empty;
        public bool active;
        public int childCount;
        public List<string> components = new();
    }

    /// <summary>
    /// 场景层级列表结果
    /// </summary>
    [Serializable]
    internal class HierarchyListResult
    {
        public string path = string.Empty;
        public List<GameObjectInfo> children = new();
    }

    /// <summary>
    /// 创建 GameObject 结果
    /// </summary>
    [Serializable]
    internal class CreateGameObjectResult
    {
        public bool success;
        public GameObjectInfo? game_object;
        public string? error;
    }

    /// <summary>
    /// 添加组件结果
    /// </summary>
    [Serializable]
    internal class AddComponentResult
    {
        public bool success;
        public string? component_type;
        public string? error;
    }

}