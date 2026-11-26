#nullable enable
using NUnit.Framework;
using UnityUse.Runtime.Utils;

namespace UnityUse.Test
{
    /// <summary>
    /// FuzzyHint.Distance 的行为锁定。其中大小写不敏感向量组与 CliArgumentTests 的
    /// Levenshtein 探针共享同一组值——UnityCommandBase.LevenshteinDistance 是跨程序集
    /// 镜像（CLI 与包互不可引用，NU-89），两侧任一实现或向量漂移即红。
    /// 注意：headless runner 只反射无参 [Test]，[TestCase] 参数化用例会被静默丢弃
    /// （不计任何数），所以全部向量在无参 [Test] 里内联断言。
    /// </summary>
    [TestFixture]
    public class FuzzyHintTests
    {
        /// <summary>独立参考实现（递归 + 记忆化，与被测的滚动数组形态零共享）——
        /// 期望值不许手算臆写，用第二个实现交叉验证。</summary>
        private static int Oracle(string a, string b, bool caseSensitive = false)
        {
            var memo = new System.Collections.Generic.Dictionary<(int, int), int>();
            int Rec(int i, int j)
            {
                if (i == a.Length) return b.Length - j;
                if (j == b.Length) return a.Length - i;
                if (memo.TryGetValue((i, j), out var v)) return v;
                var ca = caseSensitive ? a[i] : char.ToLowerInvariant(a[i]);
                var cb = caseSensitive ? b[j] : char.ToLowerInvariant(b[j]);
                var r = System.Math.Min(
                    System.Math.Min(Rec(i + 1, j) + 1, Rec(i, j + 1) + 1),
                    Rec(i + 1, j + 1) + (ca == cb ? 0 : 1));
                memo[(i, j)] = r;
                return r;
            }
            return Rec(0, 0);
        }

        [Test]
        public void Distance_CaseInsensitive_SharedMirrorVectors()
        {
            // ── 镜像共享向量（与 CliArgumentTests 的 Levenshtein 探针同值，大小写不敏感口径）──
            Assert.AreEqual(3, FuzzyHint.Distance("kitten", "sitting"));
            Assert.AreEqual(2, FuzzyHint.Distance("repeat", "repete"));
            Assert.AreEqual(2, FuzzyHint.Distance("Repeat", "repete"), "大小写折叠后与上同");
            Assert.AreEqual(1, FuzzyHint.Distance("get_logs", "get_log"));
            Assert.AreEqual(1, FuzzyHint.Distance("objct", "object"));
            Assert.AreEqual(3, FuzzyHint.Distance("", "abc"));
            Assert.AreEqual(3, FuzzyHint.Distance("abc", ""));
        }

        [Test]
        public void Distance_CaseSensitive_StrictContract()
        {
            // ── 大小写敏感口径（USL 动词建议专用；其 StartsWith 守卫同为 Ordinal）──
            // Repeat/repete 敏感距离 = 3（R→r、a→t、t→e 三处替换；不敏感口径折叠 R/r 后只剩 2）
            Assert.AreEqual(3, FuzzyHint.Distance("Repeat", "repete", caseSensitive: true));
            Assert.AreEqual(3, FuzzyHint.Distance("ABC", "abc", caseSensitive: true));
            Assert.AreEqual(0, FuzzyHint.Distance("ABC", "ABC", caseSensitive: true));
            Assert.AreEqual(2, FuzzyHint.Distance("repeat", "repete", caseSensitive: true));
        }

        [Test]
        public void Distance_AgreesWithIndependentOracle()
        {
            (string a, string b)[] cases =
            {
                ("kitten", "sitting"),
                ("repeat", "repete"),
                ("Repeat", "repete"),
                ("unityuse", "unity_use"),
                ("a", "b"),
                ("", "xyz"),
            };
            foreach (var (a, b) in cases)
            {
                Assert.AreEqual(Oracle(a, b), FuzzyHint.Distance(a, b),
                    $"滚动数组实现与参考实现不一致: Distance({a}, {b})");
                Assert.AreEqual(Oracle(a, b, caseSensitive: true), FuzzyHint.Distance(a, b, caseSensitive: true),
                    $"敏感口径不一致: Distance({a}, {b})");
            }
        }

        [Test]
        public void Distance_Null_ReturnsSentinel()
        {
            Assert.AreEqual(int.MaxValue, FuzzyHint.Distance(null, "x"));
            Assert.AreEqual(int.MaxValue, FuzzyHint.Distance("x", null));
        }
    }
}
