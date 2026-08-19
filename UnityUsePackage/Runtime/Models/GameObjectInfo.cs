#nullable enable
using System;
using System.Collections.Generic;

namespace UnityUse.Runtime.Models
{
    /// <summary>
    /// GameObject 信息（用于序列化）
    /// </summary>
    [Serializable]
    public class GameObjectInfo : AssetInfo
    {
        /// <summary>
        /// 格式化 Layer 数值为 "5 (UI)" 格式
        /// </summary>
        public static string FormatLayer(int layer)
        {
            var name = UnityEngine.LayerMask.LayerToName(layer);
            return string.IsNullOrEmpty(name) ? layer.ToString() : $"{layer} ({name})";
        }

        public string path = string.Empty;
        /// <summary>所属场景名（DontDestroyOnLoad 场景的对象为 "DontDestroyOnLoad"，可用 scene: 限定地址寻址）。</summary>
        public string scene = string.Empty;
        public bool active = true;           // activeInHierarchy - 层级中的实际激活状态
        public bool active_self = true;      // activeSelf - 物体自身的激活状态
        public int childCount = 0;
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
    public class PrefabOverrideDetail
    {
        public string path = string.Empty;   // 被修改属性的路径，如 "m_LocalPosition"
        public string type = string.Empty;   // override 类型描述
    }

    /// <summary>
    /// Prefab 实例上新增的组件
    /// </summary>
    [Serializable]
    public class PrefabAddedComponent
    {
        public string path = string.Empty;   // 组件挂载的 GameObject 场景路径
        public string type = string.Empty;   // 组件类型名
    }

    /// <summary>
    /// Prefab 实例上删除的组件
    /// </summary>
    [Serializable]
    public class PrefabRemovedComponent
    {
        public string path = string.Empty;   // 原组件所在 GameObject 场景路径
        public string type = string.Empty;   // 被删除的组件类型名
    }

    /// <summary>
    /// Prefab 实例上新增的子 GameObject
    /// </summary>
    [Serializable]
    public class PrefabAddedGameObject
    {
        public string path = string.Empty;   // 新增物体的场景路径
        public string name = string.Empty;   // 新增物体名
    }

    /// <summary>
    /// 组件详细信息
    /// </summary>
    [Serializable]
    public class ComponentDetail
    {
        public string type = string.Empty;
        public bool? enabled;  // null 表示组件没有 enabled 属性（如 Transform）
        public string properties = string.Empty;
    }

    /// <summary>
    /// 场景层级列表结果
    /// </summary>
    [Serializable]
    public class HierarchyListResult
    {
        public string path = string.Empty;
        public List<GameObjectInfo> children = new();
    }

    /// <summary>
    /// 创建 GameObject 结果
    /// </summary>
    [Serializable]
    public class CreateGameObjectResult
    {
        public bool success;
        public GameObjectInfo? game_object;
        public string? error;
    }

    /// <summary>
    /// 添加组件结果
    /// </summary>
    [Serializable]
    public class AddComponentResult
    {
        public bool success;
        public string? component_type;
        public string? error;
    }

}