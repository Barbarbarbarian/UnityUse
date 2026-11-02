// 仅为 .NET 传输测试提供 Unity API 的最小替身；产品代码仍直接编译自 UnityUsePackage。
using Newtonsoft.Json;

namespace UnityEngine
{
    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) => Console.Error.WriteLine(message);
        public static void LogError(object message) => Console.Error.WriteLine(message);
    }
}

namespace UnityUse.Runtime.Communication
{
    public static class RuntimeThreadDispatcher
    {
        public static void Dispatch(Action action) => action();
    }
}

namespace UnityUse.Runtime.Commands
{
    public sealed class UnityObjectConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType) => false;
        public override bool CanRead => false;
        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer) =>
            throw new NotSupportedException();
        public override object ReadJson(
            JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer) =>
            throw new NotSupportedException();
    }
}

namespace UnityUse.Runtime.Models
{
    public sealed class AddonInfo { }
}
