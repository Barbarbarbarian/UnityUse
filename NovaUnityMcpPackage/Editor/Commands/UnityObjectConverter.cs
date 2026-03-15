using System;
using Newtonsoft.Json;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>
    /// Custom JSON converter for Unity objects to handle serialization safely.
    /// Converts UnityEngine.Object instances to simple descriptors instead of
    /// attempting full serialization (which can cause circular reference errors).
    /// </summary>
    public class UnityObjectConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType)
        {
            return typeof(UnityEngine.Object).IsAssignableFrom(objectType);
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value == null)
            {
                writer.WriteNull();
                return;
            }

            var unityObj = value as UnityEngine.Object;
            if (unityObj == null)
            {
                writer.WriteNull();
                return;
            }

            writer.WriteStartObject();

            // Type information
            writer.WritePropertyName("_type");
            writer.WriteValue(unityObj.GetType().Name);

            // Name
            writer.WritePropertyName("name");
            writer.WriteValue(unityObj.name);

            // Instance ID
            writer.WritePropertyName("instance_id");
            writer.WriteValue(unityObj.GetInstanceID());

            // GameObject specific properties
            if (unityObj is GameObject go)
            {
                writer.WritePropertyName("path");
                writer.WriteValue(GetGameObjectPath(go));

                writer.WritePropertyName("active");
                writer.WriteValue(go.activeSelf);

                writer.WritePropertyName("layer");
                writer.WriteValue(go.layer);
            }
            // Component specific properties
            else if (unityObj is Component comp)
            {
                var compGo = comp.gameObject;
                writer.WritePropertyName("path");
                writer.WriteValue(GetGameObjectPath(compGo));

                writer.WritePropertyName("game_object");
                writer.WriteValue(compGo.name);
            }
            // Asset specific (ScriptableObject, etc.)
            else if (!string.IsNullOrEmpty(AssetDatabaseHelper.GetAssetPath(unityObj)))
            {
                writer.WritePropertyName("asset_path");
                writer.WriteValue(AssetDatabaseHelper.GetAssetPath(unityObj));
            }

            writer.WriteEndObject();
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            // We only support writing, not reading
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

    /// <summary>
    /// Helper class for AssetDatabase access (to avoid direct dependency in converter)
    /// </summary>
    internal static class AssetDatabaseHelper
    {
        public static string GetAssetPath(UnityEngine.Object asset)
        {
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.GetAssetPath(asset);
#else
            return "";
#endif
        }
    }
}
