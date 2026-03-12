using System;
using System.Collections.Generic;

namespace UnityMcp.ScriptExecutor.Models
{
    /// <summary>
    /// 插件参数定义
    /// </summary>
    [Serializable]
    public class AddonParameter
    {
        public string name = string.Empty;
        public string type = "string";
        public string? defaultValue;
        public string? description;

        public override string ToString()
        {
            var result = $"{name} : {type}";
            if (!string.IsNullOrEmpty(defaultValue))
            {
                result += $" = {defaultValue}";
            }
            if (!string.IsNullOrEmpty(description))
            {
                result += $" \"{description}\"";
            }
            return result;
        }
    }

    /// <summary>
    /// 插件信息
    /// </summary>
    [Serializable]
    public class AddonInfo
    {
        public string name = string.Empty;
        public string? description;
        public string? category;
        public string? returns;
        public List<AddonParameter> parameters = new();
        public string script = string.Empty;
        public string filePath = string.Empty;

        /// <summary>
        /// 插件文件名（不含扩展名），用作调用时的标识符
        /// </summary>
        public string Id => System.IO.Path.GetFileNameWithoutExtension(filePath);

        /// <summary>
        /// 转换为列表项（不包含脚本代码）
        /// </summary>
        public AddonListItem ToListItem()
        {
            return new AddonListItem
            {
                id = Id,
                name = name,
                description = description,
                category = category,
                parameters = parameters
            };
        }
    }

    /// <summary>
    /// 插件列表项（轻量级，不包含脚本代码）
    /// </summary>
    [Serializable]
    public class AddonListItem
    {
        public string id = string.Empty;
        public string name = string.Empty;
        public string? description;
        public string? category;
        public List<AddonParameter> parameters = new();
    }

    /// <summary>
    /// 插件列表响应
    /// </summary>
    [Serializable]
    public class AddonListResult
    {
        public List<AddonListItem> addons = new();
        public int count;
    }

    /// <summary>
    /// 调用插件参数
    /// </summary>
    [Serializable]
    public class CallAddonParams
    {
        public string addon_id = string.Empty;
        public string? args_json;
    }

    /// <summary>
    /// 调用插件响应
    /// </summary>
    [Serializable]
    public class CallAddonResult
    {
        public bool success;
        public string? addon_id;
        public string? addon_name;
        public object? result;
        public List<string>? output;
        public List<string>? errors;  // 统一使用 errors
    }
}
