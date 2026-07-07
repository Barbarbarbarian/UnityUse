using System;
using Newtonsoft.Json;
using UnityEngine;

namespace UnityUse.Runtime.Commands
{
    /// <summary>
    /// Custom JSON converter for Unity objects. Editor/Runtime 共用。
    /// 运行时用 #if UNITY_EDITOR 跳过 AssetDatabase 分支。
    /// </summary>
    public class UnityObjectConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType)
        {
            return typeof(UnityEngine.Object).IsAssignableFrom(objectType);
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value == null) { writer.WriteNull(); return; }

            var unityObj = value as UnityEngine.Object;
            if (unityObj == null) { writer.WriteNull(); return; }

            writer.WriteStartObject();
            writer.WritePropertyName("_type");
            writer.WriteValue(unityObj.GetType().Name);
            writer.WritePropertyName("name");
            writer.WriteValue(unityObj.name);
            writer.WritePropertyName("instance_id");
            writer.WriteValue(unityObj.GetInstanceID());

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
            else if (!string.IsNullOrEmpty(UnityEditor.AssetDatabase.GetAssetPath(unityObj)))
            {
                writer.WritePropertyName("asset_path");
                writer.WriteValue(UnityEditor.AssetDatabase.GetAssetPath(unityObj));
            }
#endif
            writer.WriteEndObject();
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
