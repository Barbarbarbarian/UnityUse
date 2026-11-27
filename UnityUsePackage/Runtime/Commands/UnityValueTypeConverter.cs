#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace UnityUse.Runtime.Commands
{
    /// <summary>
    /// UnityEngine 值类型的紧凑 JSON 转换器。只写不读（CanRead = false），Editor/Runtime 共用。
    /// <para>
    /// 为什么需要（NU-97）：按反射序列化这些类型时，自返回的计算属性会展开成无界递归——
    /// Color.linear / gamma 每次返回一个与父节点按值不相等的新 Color，Matrix4x4 的逆 / 转置同理。
    /// ReferenceLoopHandling.Ignore 命中祖先后只是跳过该属性，深度优先遍历随即回溯去走别的分支，
    /// 在值图里越走越深，直到 StackOverflowException——不可捕获，编辑器进程直接死亡。
    /// Vector / Quaternion / Rect / Bounds 此前只是碰巧安全（normalized.normalized 与父节点按值相等）。
    /// </para>
    /// <para>
    /// 只注册在 UnityUse 自己的 JsonSerializerSettings 上，不动 JsonConvert.DefaultSettings——
    /// 用户工程里其他用 Newtonsoft 的代码不受影响。
    /// </para>
    /// </summary>
    internal sealed class UnityValueTypeConverter : JsonConverter
    {
        private static readonly HashSet<Type> Handled = new()
        {
            typeof(Color), typeof(Color32),
            typeof(Vector2), typeof(Vector3), typeof(Vector4), typeof(Vector2Int), typeof(Vector3Int),
            typeof(Quaternion), typeof(Rect), typeof(RectInt), typeof(Bounds), typeof(Matrix4x4),
        };

        public override bool CanConvert(Type objectType) => Handled.Contains(objectType);

        public override bool CanRead => false;

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            switch (value)
            {
                case Color c: WriteMembers(writer, ("r", c.r), ("g", c.g), ("b", c.b), ("a", c.a)); break;
                case Color32 c: WriteMembers(writer, ("r", c.r), ("g", c.g), ("b", c.b), ("a", c.a)); break;
                case Vector2 v: WriteMembers(writer, ("x", v.x), ("y", v.y)); break;
                case Vector3 v: WriteMembers(writer, ("x", v.x), ("y", v.y), ("z", v.z)); break;
                case Vector4 v: WriteMembers(writer, ("x", v.x), ("y", v.y), ("z", v.z), ("w", v.w)); break;
                case Vector2Int v: WriteMembers(writer, ("x", v.x), ("y", v.y)); break;
                case Vector3Int v: WriteMembers(writer, ("x", v.x), ("y", v.y), ("z", v.z)); break;
                case Quaternion q: WriteMembers(writer, ("x", q.x), ("y", q.y), ("z", q.z), ("w", q.w)); break;
                case Rect r: WriteMembers(writer, ("x", r.x), ("y", r.y), ("width", r.width), ("height", r.height)); break;
                case RectInt r: WriteMembers(writer, ("x", r.x), ("y", r.y), ("width", r.width), ("height", r.height)); break;
                case Bounds b:
                    writer.WriteStartObject();
                    writer.WritePropertyName("center");
                    serializer.Serialize(writer, b.center);
                    writer.WritePropertyName("size");
                    serializer.Serialize(writer, b.size);
                    writer.WriteEndObject();
                    break;
                case Matrix4x4 m:
                    // 字段名与 Unity 自己的序列化（JsonUtility / SerializedProperty）一致：eRC
                    WriteMembers(writer,
                        ("e00", m[0, 0]), ("e01", m[0, 1]), ("e02", m[0, 2]), ("e03", m[0, 3]),
                        ("e10", m[1, 0]), ("e11", m[1, 1]), ("e12", m[1, 2]), ("e13", m[1, 3]),
                        ("e20", m[2, 0]), ("e21", m[2, 1]), ("e22", m[2, 2]), ("e23", m[2, 3]),
                        ("e30", m[3, 0]), ("e31", m[3, 1]), ("e32", m[3, 2]), ("e33", m[3, 3]));
                    break;
                default:
                    // CanConvert 已限定类型集合，到不了这里；保险起见退回默认行为
                    serializer.Serialize(writer, value);
                    break;
            }
        }

        public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
            => throw new NotSupportedException($"{nameof(UnityValueTypeConverter)} is write-only.");

        private static void WriteMembers(JsonWriter writer, params (string Name, object Value)[] members)
        {
            writer.WriteStartObject();
            foreach (var (name, memberValue) in members)
            {
                writer.WritePropertyName(name);
                writer.WriteValue(memberValue);
            }
            writer.WriteEndObject();
        }
    }
}
