using System;

namespace UnityUse.Runtime.Models
{
    /// <summary>
    /// 资产信息基类（GameObject、ScriptableObject 等共享字段）
    /// </summary>
    [Serializable]
    internal class AssetInfo
    {
        public int instance_id;
        public string name = string.Empty;
        public string asset_path;
        public string asset_guid;
        public string asset_type;

        // 条件序列化
        public bool ShouldSerializeasset_path() => !string.IsNullOrEmpty(asset_path);
        public bool ShouldSerializeasset_guid() => !string.IsNullOrEmpty(asset_guid);
        public bool ShouldSerializeasset_type() => !string.IsNullOrEmpty(asset_type);
    }
}
