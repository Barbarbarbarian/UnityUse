using System;
using Newtonsoft.Json;
using UnityEngine;

namespace UnityUse.Runtime.Commands
{
    /// <summary>
    /// Custom JSON converter for Unity objects. Editor/Runtime 共用。
    /// 运行时用 #if UNITY_EDITOR 跳过 AssetDatabase 分支。
    /// </summary>
    internal class UnityObjectConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType)
        {
            return typeof(UnityEngine.Object).IsAssignableFrom(objectType);
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value == null) { writer.WriteNull(); return; }

            var unityObj = value as UnityEngine.Object;
            // 注意：这里必须用 is null（引用判空，绕过 UnityEngine.Object 的 == 重载）——
            // 重载 == 对已销毁对象也为 true，会把 destroyed 流错路由到 WriteNull，
            // 绕过下方 "(destroyed)" stub（2026-10 D1 加固的实测教训）
            if (unityObj is null) { writer.WriteNull(); return; }

            // D1 纵深加固（2026-10）：本转换器在管道/TCP 后台线程执行（Handle 的响应序列化不在
            // 主线程），且失败脚本可能携带已销毁/半初始化的 Unity 对象（fake-null）进响应——
            // 原生读一旦硬失败是 C# catch 接不住的进程级崩溃。因此：①fake-null 先行（Unity 重载
            // ==），销毁对象只写最小描述符不再触任何原生成员；②每个对象整体 try/catch，任何
            // 异常降级为 stub 而不是让序列化失败；③AssetDatabase 是主线程专属 API，分支包裹
            // try/catch——离线程调用是文档级崩溃隐患（2026-10-12 基准 T5 的进程崩溃现场在此层），
            // 拿不到 asset_path 就静默省略。
            try
            {
                // Unity 重载的 == 同时捕获真 null 与已销毁（fake-null）对象
                bool destroyed = unityObj == null;

                writer.WriteStartObject();
                writer.WritePropertyName("_type");
                writer.WriteValue(unityObj.GetType().Name);
                writer.WritePropertyName("instance_id");
                writer.WriteValue(unityObj.GetInstanceID());

                if (destroyed)
                {
                    writer.WritePropertyName("name");
                    writer.WriteValue("(destroyed)");
                    writer.WritePropertyName("note");
                    writer.WriteValue("object was destroyed before the response was serialized");
                    writer.WriteEndObject();
                    return;
                }

                writer.WritePropertyName("name");
                writer.WriteValue(unityObj.name);

                if (unityObj is GameObject go)
                {
                    writer.WritePropertyName("path");
                    writer.WriteValue(GetGameObjectPath(go));
                    writer.WritePropertyName("active");
                    writer.WriteValue(go.activeSelf);
                    writer.WritePropertyName("layer");
                    writer.WriteValue(go.layer);
                }
                else if (unityObj is Component comp)
                {
                    writer.WritePropertyName("path");
                    writer.WriteValue(GetGameObjectPath(comp.gameObject));
                    writer.WritePropertyName("game_object");
                    writer.WriteValue(comp.gameObject.name);
                }
#if UNITY_EDITOR
                else
                {
                    try
                    {
                        var assetPath = UnityEditor.AssetDatabase.GetAssetPath(unityObj);
                        if (!string.IsNullOrEmpty(assetPath))
                        {
                            writer.WritePropertyName("asset_path");
                            writer.WriteValue(assetPath);
                        }
                    }
                    catch
                    {
                        // 主线程专属 API 在管道线程可能被拒——asset_path 是附加信息，拿不到就省略
                    }
                }
#endif
                writer.WriteEndObject();
            }
            catch
            {
                // 兜底：任何原生/托管异常都不允许逃逸出转换器——降级为最小 stub。
                // WriteStartObject 可能已写了一半：Newtonsoft 允许在异常前补完当前对象
                // （我们直接写 stub 字段收尾，保持 JSON 结构完整）
                try
                {
                    writer.WritePropertyName("_type");
                    writer.WriteValue(value.GetType().Name);
                    writer.WritePropertyName("note");
                    writer.WriteValue("object could not be serialized safely (native state unavailable)");
                }
                catch { /* 连 stub 都写不出（writer 已坏）：上层 Handle 的兜底信封接管 */ }
            }
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            throw new NotImplementedException();
        }

        public override bool CanRead => false;

        private static string GetGameObjectPath(GameObject go)
        {
            if (go == null) return "";
            var path = go.name;
            var current = go.transform.parent;
            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }
            return path;
        }
    }
}
