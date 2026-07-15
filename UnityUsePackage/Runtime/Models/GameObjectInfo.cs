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

        // 条件序列化：空列表时不输出字段
        public bool ShouldSerializecomponents() => components.Count > 0;
        public bool ShouldSerializecomponentDetails() => componentDetails.Count > 0;
        public bool ShouldSerializechildren() => children != null && children.Count > 0;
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