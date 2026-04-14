using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityUse.Editor.Models
{
    /// <summary>
    /// GameObject 信息（用于序列化）
    /// </summary>
    [Serializable]
    public class GameObjectInfo
    {
        public int instance_id;
        public string name = string.Empty;
        public string path = string.Empty;
        public bool active = true;           // activeInHierarchy - 层级中的实际激活状态
        public bool active_self = true;      // activeSelf - 物体自身的激活状态
        public int childCount = 0;
        public string tag = "Untagged";
        public int layer = 0;
        public List<string> components = new();
        // 详细信息（仅 GetObject 时填充）
        public List<ComponentDetail> componentDetails = new();
        // 子物体（用于层级树结构）
        public List<GameObjectInfo>? children;

        // 资产元数据（仅 Prefab 等资产物体时填充）
        public string asset_path;
        public string asset_guid;
        public string asset_type;   // "prefab"

        // 条件序列化：空列表时不输出字段
        public bool ShouldSerializecomponents() => components.Count > 0;
        public bool ShouldSerializecomponentDetails() => componentDetails.Count > 0;
        public bool ShouldSerializechildren() => children != null && children.Count > 0;
        public bool ShouldSerializeasset_path() => !string.IsNullOrEmpty(asset_path);
        public bool ShouldSerializeasset_guid() => !string.IsNullOrEmpty(asset_guid);
        public bool ShouldSerializeasset_type() => !string.IsNullOrEmpty(asset_type);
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