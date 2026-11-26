#nullable enable
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityUse.Editor;
using UnityUse.Runtime.Communication;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 管道命名规则（2026-10-27 路径寻址批次）的包侧锁定。客户端侧 UnityUseCore.PipeName 是镜像
    /// 实现（包不引用 Core），两侧靠同一组向量各自锁定——任一漂移即红。
    /// 包内的 Sanitize 曾有 Editor/Runtime 两份平行实现（Core 测试注释声称"与包侧同规则"却
    /// 无包侧测试可证），现收敛到 PipeNameHash.Sanitize 单点。
    /// </summary>
    [TestFixture]
    public class PipeNameRuleTests
    {
        /// <summary>
        /// 与 tools/ConnectionLogicTests.cs 第 3 节同一组向量——两侧必须等价。
        /// 注意：headless runner 只反射无参 [Test]，不支持 [TestCase]（参数化用例会被无声丢弃、
        /// 不计入任何计数），所以向量在一个用例里逐条断言。
        /// </summary>
        [Test]
        public void Sanitize_MatchesClientSideVectors()
        {
            Assert.AreEqual("my_game_", PipeNameHash.Sanitize("My Game!"), "空格/标点→下划线 + 小写");
            Assert.AreEqual("我的游戏", PipeNameHash.Sanitize("我的游戏"), "非 ASCII 字母保留");
            Assert.AreEqual("proj_name_v2", PipeNameHash.Sanitize("Proj-Name.v2"), "连字符与点→下划线");
            Assert.AreEqual("already_clean", PipeNameHash.Sanitize("Already_Clean"), "下划线保留，仅小写化");
        }

        [Test]
        public void Sanitize_EmptyOrNull_FallsBackToUnknown()
        {
            // Editor 侧的工程目录名恒非空，此兜底对其不可达；Runtime 的 productName 可为空
            Assert.AreEqual("unknown", PipeNameHash.Sanitize(""));
            Assert.AreEqual("unknown", PipeNameHash.Sanitize(null!));
        }

        [Test]
        public void Normalize_SeparatorsTrailingSlashAndCase()
        {
            Assert.AreEqual("c:/proj/my game", PipeNameHash.Normalize(@"C:\Proj\My Game\"));
            Assert.AreEqual("/home/u/proj", PipeNameHash.Normalize("/home/u/proj/"));
        }

        [Test]
        public void Suffix_IsEightLowerHexChars_AndPathStable()
        {
            var suffix = PipeNameHash.Suffix(@"C:\Proj\My Game");
            Assert.IsTrue(Regex.IsMatch(suffix, "^[0-9a-f]{8}$"), $"后缀应为 8 位小写 hex，实际 {suffix}");
            // 分隔符/大小写/尾分隔符不影响后缀（规范化在哈希前）
            Assert.AreEqual(suffix, PipeNameHash.Suffix("c:/proj/my game/"),
                "同一工程的不同写法必须得到同一路径哈希，否则客户端与编辑器对不上管道名");
        }

        /// <summary>
        /// Editor 管道名形态：unity_use_&lt;清洗后的工程目录名&gt;_&lt;8hex&gt;——与客户端
        /// PipeName.BaseNameOf / HasHashSuffix 的解析假设互锁。
        /// </summary>
        [Test]
        public void EditorPipeName_FollowsUnityUsePrefixSanitizedBaseAndHashSuffix()
        {
            var pipeName = UnityUseService.GeneratePipeName();

            StringAssert.StartsWith("unity_use_", pipeName);
            var withoutPrefix = pipeName.Substring("unity_use_".Length);
            var lastUnderscore = withoutPrefix.LastIndexOf('_');
            Assert.GreaterOrEqual(lastUnderscore, 1, "基名后应有 '_' + 哈希后缀");
            var suffix = withoutPrefix.Substring(lastUnderscore + 1);
            var baseName = withoutPrefix.Substring(0, lastUnderscore);

            Assert.IsTrue(Regex.IsMatch(suffix, "^[0-9a-f]{8}$"), $"哈希后缀应为 8 位小写 hex，实际 {suffix}");
            // 基名里只允许清洗规则放行的字符
            Assert.IsTrue(Regex.IsMatch(baseName, @"^[\p{L}\p{N}_]+$"), $"基名应只含字母数字下划线，实际 {baseName}");
            Assert.AreEqual(baseName, baseName.ToLowerInvariant(), "基名应已小写化");
        }
    }
}
