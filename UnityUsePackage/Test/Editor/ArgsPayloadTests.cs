#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// execute_script/execute_code 的 args 载荷形态解析（D11，2026-10-14）：
    /// 对象为标准形态；字符串形态（DSH 面模型把 JSON 参数序列化成字符串）解码接受；
    /// 其余形态显式报错——此前字符串被静默丢弃、脚本回落 @param 默认值（success=true
    /// 的静默失败，run2 复测 nova-DSH T8 实锤）。
    /// </summary>
    public class ArgsPayloadTests
    {
        [Test]
        public void ParseArgsToken_ObjectForm_ParsesValues()
        {
            var (args, error) = ScriptCommands.ParseArgsToken(
                Newtonsoft.Json.Linq.JToken.Parse(@"{""a"": 7, ""b"": ""hello""}"));

            Assert.IsNull(error);
            Assert.IsNotNull(args);
            Assert.AreEqual(2, args!.Count);
            Assert.AreEqual(7L, args["a"]);
            Assert.AreEqual("hello", args["b"]);
        }

        [Test]
        public void ParseArgsToken_StringEncodedObject_DecodesAndParses()
        {
            // DSH 面实测形态：模型在无约束 json schema 下把对象序列化成字符串发出
            var (args, error) = ScriptCommands.ParseArgsToken(
                new Newtonsoft.Json.Linq.JValue("{\"a\": 7, \"b\": \"hello\"}"));

            Assert.IsNull(error);
            Assert.IsNotNull(args);
            Assert.AreEqual(7L, args!["a"]);
            Assert.AreEqual("hello", args["b"]);
        }

        [Test]
        public void ParseArgsToken_StringEncodedObject_RawJsonString()
        {
            var token = Newtonsoft.Json.Linq.JToken.Parse(
                @"{""args"": ""{\""a\"": 7, \""b\"": \""hello\""}""}")["args"];

            var (args, error) = ScriptCommands.ParseArgsToken(token);

            Assert.IsNull(error);
            Assert.IsNotNull(args);
            Assert.AreEqual(7L, args!["a"]);
            Assert.AreEqual("hello", args["b"]);
        }

        [Test]
        public void ParseArgsToken_InvalidJsonString_ReturnsError()
        {
            var (args, error) = ScriptCommands.ParseArgsToken(
                new Newtonsoft.Json.Linq.JValue("{oops"));

            Assert.IsNull(args);
            Assert.IsNotNull(error);
            StringAssert.Contains("not valid JSON", error!);
            StringAssert.Contains("@param", error!);
        }

        [Test]
        public void ParseArgsToken_StringDecodingToArray_ReturnsError()
        {
            var (args, error) = ScriptCommands.ParseArgsToken(
                new Newtonsoft.Json.Linq.JValue("[1, 2]"));

            Assert.IsNull(args);
            Assert.IsNotNull(error);
            StringAssert.Contains("array", error!);
        }

        [Test]
        public void ParseArgsToken_NonObjectNonString_ReturnsError()
        {
            var (args, error) = ScriptCommands.ParseArgsToken(
                new Newtonsoft.Json.Linq.JValue(5));

            Assert.IsNull(args);
            Assert.IsNotNull(error);
            StringAssert.Contains("must be a JSON object", error!);
        }

        [Test]
        public void ParseArgsToken_NullOrAbsent_NoInjectionNoError()
        {
            var (args1, error1) = ScriptCommands.ParseArgsToken(null);
            var (args2, error2) = ScriptCommands.ParseArgsToken(
                Newtonsoft.Json.Linq.JValue.CreateNull());

            Assert.IsNull(args1);
            Assert.IsNull(error1);
            Assert.IsNull(args2);
            Assert.IsNull(error2);
        }
    }
}
