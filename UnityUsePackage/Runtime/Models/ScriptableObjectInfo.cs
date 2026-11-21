using System;
using System.Collections.Generic;

namespace UnityUse.Runtime.Models
{
    /// <summary>
    /// ScriptableObject 资产信息（用于序列化）
    /// </summary>
    [Serializable]
    internal class ScriptableObjectInfo : AssetInfo
    {
        /// <summary>
        /// C# 类型名（如 "MyGameConfig"）
        /// </summary>
        public string so_type;

        /// <summary>
        /// 序列化字段列表
        /// </summary>
        public List<SoField> serialized_fields = new();

        public bool ShouldSerializeso_type() => !string.IsNullOrEmpty(so_type);
        public bool ShouldSerializeserialized_fields() => serialized_fields.Count > 0;
    }

    /// <summary>
    /// ScriptableObject 的单个序列化字段
    /// </summary>
    [Serializable]
    internal class SoField
    {
        public string name;
        public string type;
        public string value;
    }
}
