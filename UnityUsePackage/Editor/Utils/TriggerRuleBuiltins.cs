#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityUse.ScriptExecutor;
using UnityEditor;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// UCMD 全局 builtin（Schedule / CancelRules / ListRules）的 Editor 侧实现与钩子注入。
    /// BuiltinFunctions 在 Runtime 程序集，不能引用 Editor 程序集（依赖方向反了），
    /// 因此经 BuiltinFunctions.EditorBuiltinHook 在 [InitializeOnLoad] 时注入转发。
    /// </summary>
    [InitializeOnLoad]
    internal static class TriggerRuleBuiltins
    {
        static TriggerRuleBuiltins()
        {
            BuiltinFunctions.EditorBuiltinHook = Invoke;
        }

        private static object Invoke(string name, object[] args)
        {
            switch (name)
            {
                case "Schedule":
                    return Schedule(args);
                case "CancelRules":
                    return CancelRules(args);
                case "ListRules":
                    return TriggerRuleManager.ListRulesJson();
                default:
                    throw new ScriptRuntimeException($"Unknown editor builtin '{name}'.");
            }
        }

        /// <summary>
        /// Schedule(spec) → 规则 id 字符串。
        /// spec 用 UCMD 对象字面量：Schedule(new { name = "catch_spike",
        ///   trigger = new { type = "delay_frames", value = 60 },
        ///   actions = new [] { "pause_editor" } })。
        /// </summary>
        private static object Schedule(object[] args)
        {
            if (args.Length == 0 || args[0] == null)
                throw new ScriptRuntimeException(
                    "Schedule(spec) requires a rule spec object, e.g. " +
                    "Schedule(new { trigger = new { type = \"delay_frames\", value = 60 }, actions = new [] { \"pause_editor\" } })");

            TriggerRuleSpec spec;
            try
            {
                spec = TriggerRuleSpecFactory.FromObject(args[0]);
            }
            catch (TriggerRuleException ex)
            {
                throw new ScriptRuntimeException($"Schedule spec invalid: {ex.Message}");
            }
            catch (Exception ex)
            {
                throw new ScriptRuntimeException($"Schedule spec is not a valid rule object: {ex.Message}");
            }

            try
            {
                return TriggerRuleManager.Schedule(spec);
            }
            catch (TriggerRuleException ex)
            {
                throw new ScriptRuntimeException($"Schedule failed: {ex.Message}");
            }
        }

        /// <summary>
        /// CancelRules("name_or_id") / CancelRules(new [] { "a", "b" }) / CancelRules() 清除全部。
        /// 返回取消数（long）。
        /// </summary>
        private static object CancelRules(object[] args)
        {
            var names = new List<string>();
            foreach (var arg in args)
            {
                switch (arg)
                {
                    case null:
                        continue;
                    case string s:
                        names.Add(s);
                        break;
                    // UCMD 数组求值结果（string[]/object[] 等）
                    case IEnumerable enumerable and not string:
                        foreach (var item in enumerable)
                        {
                            if (item != null) names.Add(item.ToString()!);
                        }
                        break;
                    default:
                        names.Add(arg.ToString()!);
                        break;
                }
            }

            return names.Count > 0
                ? (object)(long)TriggerRuleManager.CancelRules(names)
                : (long)TriggerRuleManager.CancelAll();
        }
    }

    /// <summary>
    /// 规则 spec 归一化：UCMD 对象字面量（Dictionary&lt;string,object&gt;）/ 嵌套动作里的 spec
    /// 统一走"序列化 → JObject 归一 → 反序列化"一条路径。支持的简写：
    ///   actions 元素可为字符串（"pause_editor" 等价于 { type = "pause_editor" }）；
    ///   actions 本身可为单个字符串；
    ///   anchor = "play_start" 等价于 anchor_kind = "play_start"。
    /// </summary>
    public static class TriggerRuleSpecFactory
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
