using System;
using System.Collections.Generic;

namespace UnityUse.Runtime.Models
{
    /// <summary>
    /// Addon 元数据（扫描 .ucmd 文件头注释得到）。与 Core 的 AddonInfo 在线缆格式上一致（snake_case）。
    /// </summary>
    [Serializable]
    internal class AddonInfo
    {
        public string path = string.Empty;
        public string name = string.Empty;
        public string description;
        public string category;
        public List<AddonParameter> parameters;

        public bool ShouldSerializedescription() => !string.IsNullOrEmpty(description);
        public bool ShouldSerializecategory() => !string.IsNullOrEmpty(category);
        public bool ShouldSerializeparameters() => parameters != null && parameters.Count > 0;
    }

    /// <summary>
    /// Addon 参数定义
    /// </summary>
    [Serializable]
    internal class AddonParameter
    {
        public string name = string.Empty;
        public string type = string.Empty;
        public string default_value;
        public string description;

        public bool ShouldSerializedefault_value() => !string.IsNullOrEmpty(default_value);
        public bool ShouldSerializedescription() => !string.IsNullOrEmpty(description);
    }
}
