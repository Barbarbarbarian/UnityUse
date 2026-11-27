#nullable enable
using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace UnityUse.Runtime.Commands
{
    /// <summary>
    /// 响应序列化的唯一出口：限深 + 限长（NU-97）。
    /// <para>
    /// 响应里可能带任意 .NET 对象——execute_script 的 return_value 是脚本自由决定的。对象图可能
    /// 无限深：自返回的计算属性（Color.linear）、每层都造新对象的用户类型、深层嵌套的字典。
    /// StackOverflowException 在 .NET 里不可捕获，一旦发生编辑器进程直接死亡，所以界必须卡在
    /// 写入的时候，而不是等写完再判断（此前的 RESPONSE_TOO_LARGE 就是写完才算的）。
    /// </para>
    /// <para>超界抛普通异常（TooDeep / TooLarge），由调用方换成兜底信封。</para>
    /// </summary>
    internal static class ResponseJson
    {
        /// <summary>
        /// JSON 嵌套深度上限。真实响应远低于此（list_hierarchy 每层场景层级占 2 层 JSON）；
        /// 它只是崩溃闸，不是业务限制。
        /// </summary>
        public const int MaxDepth = 128;

        internal sealed class TooDeepException : Exception
        {
            public TooDeepException(int depth)
                : base($"response nesting exceeded {MaxDepth} levels (stopped at depth {depth}) — " +
                       "the result contains an object graph that never bottoms out")
            {
            }
        }

        internal sealed class TooLargeException : Exception
        {
            public TooLargeException(int chars)
                : base($"response exceeded {chars:N0} characters while it was still being written")
            {
            }
        }

        /// <summary>
        /// 等价于 JsonConvert.SerializeObject(value, settings)，但深度和输出长度有界——
        /// 正常负载的输出逐字节不变。
        /// </summary>
        public static string Serialize(object value, JsonSerializerSettings settings, int maxChars)
        {
            var text = new BoundedTextWriter(maxChars);
            using (var writer = new BoundedJsonWriter(text, MaxDepth))
            {
                // 与 JsonConvert.SerializeObject 同一条创建路径（含 JsonConvert.DefaultSettings）
                JsonSerializer.CreateDefault(settings).Serialize(writer, value);
                writer.Flush();
            }
            return text.ToString();
        }
    }

    /// <summary>
    /// 限长的文本输出：超过上限即停止累积并抛 TooLarge。只抛一次，之后的写入静默丢弃——
    /// Newtonsoft 在异常后的 Dispose 里会补写收尾记号，再抛第二次会盖掉原始异常。
    /// </summary>
    internal sealed class BoundedTextWriter : TextWriter
    {
        private readonly StringBuilder _sb = new();
        private readonly int _maxChars;
        private bool _tripped;

        public BoundedTextWriter(int maxChars)
        {
            _maxChars = maxChars;
        }

        public override Encoding Encoding => Encoding.UTF8;

        public int CharCount => _sb.Length;

        private void Charge(int count)
        {
            if (_tripped) return;
            if (_sb.Length + count > _maxChars)
            {
                _tripped = true;
                throw new ResponseJson.TooLargeException(_sb.Length + count);
            }
        }

        public override void Write(char value)
        {
            Charge(1);
            if (!_tripped) _sb.Append(value);
        }

        public override void Write(string? value)
        {
            // 显式判空而非 string.IsNullOrEmpty：Unity 的目标框架上该函数没有 [NotNullWhen(false)]，
            // 编译器看不见空状态，下面的 value.Length 会报 CS8602（.NET 10 目标下不报——
            // TransportTests 侧编译不出来，只在 Unity 控制台可见）
            if (value == null || value.Length == 0) return;
            Charge(value.Length);
            if (!_tripped) _sb.Append(value);
        }

        public override void Write(char[]? buffer, int index, int count)
        {
            if (buffer == null || count <= 0) return;
            Charge(count);
            if (!_tripped) _sb.Append(buffer, index, count);
        }

        // TextWriter 其余重载（数值 / WriteLine / ReadOnlySpan 等）都落到上面几个写法

        public override string ToString() => _sb.ToString();
    }

    /// <summary>
    /// 限深的 JSON writer：容器嵌套超过上限即抛 TooDeep。只抛一次、之后的进入静默放行，
    /// 理由同 BoundedTextWriter。
    /// </summary>
    internal sealed class BoundedJsonWriter : JsonTextWriter
    {
        private readonly int _maxDepth;
        private int _depth;
        private bool _tripped;

        public BoundedJsonWriter(TextWriter inner, int maxDepth) : base(inner)
        {
            _maxDepth = maxDepth;
        }

        private void Enter()
        {
            _depth++;
            if (_tripped || _depth <= _maxDepth) return;
            _tripped = true;
            throw new ResponseJson.TooDeepException(_depth);
        }

        public override void WriteStartObject() { Enter(); base.WriteStartObject(); }
        public override void WriteStartArray() { Enter(); base.WriteStartArray(); }
        public override void WriteStartConstructor(string name) { Enter(); base.WriteStartConstructor(name); }
        public override void WriteEndObject() { _depth--; base.WriteEndObject(); }
        public override void WriteEndArray() { _depth--; base.WriteEndArray(); }
        public override void WriteEndConstructor() { _depth--; base.WriteEndConstructor(); }
    }
}
