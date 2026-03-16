using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityUse.Editor.Communication.Protocol
{
    /// <summary>
    /// 请求模型（用于 JSON 解析）
    /// </summary>
    [Serializable]
    public class Request
    {
        public string id = string.Empty;
        public string command = string.Empty;
        // 注意：JSON 序列化时字段名会保持原样，MCP Server 端使用 snake_case
        public string? parameters_json;

        // 参数的原始 JSON 字符串
        public string? ParametersRaw => parameters_json;
    }
}