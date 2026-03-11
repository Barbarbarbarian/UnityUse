using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityMcp.Editor.Models
{
    /// <summary>
    /// GameObject 信息（用于序列化）
    /// </summary>
    [Serializable]
    public class GameObjectInfo
    {
        public string name = string.Empty;
        public string path = string.Empty;
        public bool active = true;
        public int childCount = 0;
        public string tag = "Untagged";
        public int layer = 0;
        public List<ComponentInfo> components = new();
    }

    /// <summary>
    /// 组件信息
    /// </summary>
    [Serializable]
    public class ComponentInfo
    {
        public string type = string.Empty;
        public Dictionary<string, object> properties = new();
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
}