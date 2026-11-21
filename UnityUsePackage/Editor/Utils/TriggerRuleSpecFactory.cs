#nullable enable
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnityUse.Editor.Utils
{
    // 2026-10-21 自 TriggerRuleBuiltins.cs 迁出：builtin 桥已删（UCMD 不再持有编排职能），
    // 但嵌套 Schedule 动作（TriggerRuleActions.ScheduleNestedAction）依赖本工厂做 spec 归一化
    // ——这是引擎能力的一部分，随 TriggerRuleManager 一并保留，作为未来 UIS 编排底座。
    /// <summary>
    /// 规则 spec 归一化：UCMD 对象字面量（Dictionary&lt;string,object&gt;）/ 嵌套动作里的 spec
    /// 统一走"序列化 → JObject 归一 → 反序列化"一条路径。支持的简写：
    ///   actions 元素可为字符串（"pause_editor" 等价于 { type = "pause_editor" }）；
    ///   actions 本身可为单个字符串；
    ///   anchor = "play_start" 等价于 anchor_kind = "play_start"。
    /// </summary>
    internal static class TriggerRuleSpecFactory
    {
        public static TriggerRuleSpec FromObject(object specObj)
        {
            if (specObj == null) throw new TriggerRuleException("rule spec is null");

            JObject root;
            try
            {
                root = JObject.Parse(JsonConvert.SerializeObject(specObj));
            }
            catch (Exception ex)
            {
                throw new TriggerRuleException($"rule spec is not an object: {ex.Message}");
            }

            // anchor 字符串简写 → anchor_kind
            var anchor = root["anchor"];
            if (anchor != null)
            {
                root["anchor_kind"] = anchor.Type == JTokenType.String ? anchor.Value<string>() : anchor.ToString();
                root.Remove("anchor");
            }

            // actions 归一化：单字符串 → 数组；元素字符串 → { type = "..." }
            var actionsToken = root["actions"];
            if (actionsToken != null)
            {
                var arr = actionsToken.Type == JTokenType.String
                    ? new JArray(actionsToken)
                    : actionsToken as JArray ?? new JArray(actionsToken);

                var normalized = new JArray();
                foreach (var element in arr)
                {
                    normalized.Add(element.Type == JTokenType.String
                        ? new JObject(new JProperty("type", element.Value<string>()))
                        : element);
                }
                root["actions"] = normalized;
            }

            TriggerRuleSpec? spec;
            try
            {
                spec = root.ToObject<TriggerRuleSpec>();
            }
            catch (Exception ex)
            {
                throw new TriggerRuleException($"rule spec fields invalid: {ex.Message}");
            }
            if (spec == null) throw new TriggerRuleException("rule spec deserialized to null");

            return spec;
        }
    }
}
