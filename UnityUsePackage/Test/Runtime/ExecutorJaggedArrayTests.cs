#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
    /// <summary>
    /// 交错数组（2026-11 NU-71 裁决③批次）：new T[n][] 创建/逐行填充/链式索引/
    /// foreach 行遍历/typeof/is/as/数组返回类型与数组参数/var 绑定交互。
    /// 语义锚点：outer 创建即 C# 的 null-rows 语义（EvaluateNewArray 对
    /// ElementTypeName="int[]" 的 CreateInstance 天然产出）；矩形 [,] 与
    /// 嵌套花括号初始化器签不支持（e19 / MULTIDIM_ARRAY hint 指路）。
    /// </summary>
    [TestFixture]
    public class ExecutorJaggedArrayTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        [Test]
        public void CreateJagged_OuterLength_NullRows()
        {
            var result = _testHelper.ExecuteScript(@"
var j = new int[3][];
return j.Length + ""|"" + (j[0] == null) + ""|"" + (j[2] == null);");
            Assert.AreEqual("3|True|True", result);
        }

        [Test]
        public void PerRowAssign_ChainedIndex_ReadWrite()
        {
            var result = _testHelper.ExecuteScript(@"
var j = new int[2][];
j[0] = new int[2];
j[1] = new int[3];
j[0][1] = 5;
j[1][2] = 7;
return j[0][1] + j[1][2];");
            Assert.AreEqual(12, result);
        }

        [Test]
        public void ThreeLevels_Deep()
        {
            var result = _testHelper.ExecuteScript(@"
var cube = new int[2][][];
cube[0] = new int[1][];
cube[0][0] = new int[2];
cube[0][0][1] = 9;
return cube[0][0][1];");
            Assert.AreEqual(9, result);
        }

        [Test]
        public void ExplicitDeclaration_MultiSuffix()
        {
            var result = _testHelper.ExecuteScript(@"
int[][] grid = new int[2][];
grid[1] = new int[1];
grid[1][0] = 4;
return grid[1][0];");
            Assert.AreEqual(4, result);
        }

        [Test]
        public void ForeachOuter_IteratesRows()
        {
            var result = _testHelper.ExecuteScript(@"
var j = new int[2][];
j[0] = new int[2];
j[1] = new int[3];
var total = 0;
foreach (int[] row in j) { total += row.Length; }
return total;");
            Assert.AreEqual(5, result);
        }

        [Test]
        public void Typeof_Jagged_ReturnsArrayType()
        {
            var result = _testHelper.ExecuteScript(
                "var t = typeof(int[][]); return t.ToString();");
            Assert.AreEqual("System.Int32[][]", result);
        }

        [Test]
        public void IsPattern_Jagged_Binds()
        {
            var result = _testHelper.ExecuteScript(@"
var j = new int[1][];
if (j is int[][] g) return g.Length;
return -1;");
            Assert.AreEqual(1, result);
        }

        [Test]
        public void As_Jagged_ReferenceElement_Covariant()
        {
            // 引用型元素行的协变：string[] 派生 object[]（string 是引用型）——
            // string[][] as object[][] 非 null，与 C# 一致
            var result = _testHelper.ExecuteScript(@"
var s = new string[1][];
var o = s as object[][];
return o != null;");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void As_Jagged_ValueElement_NoCovariance_ReturnsNull()
        {
            // 值类型元素行无数组协变（int[] 不派生 object[]）——int[][] as object[][] 为
            // null，与 C# 完全一致（经典协变陷阱；钉死行为基线防未来有人"修"成 true）
            var result = _testHelper.ExecuteScript(@"
var j = new int[2][];
var o = j as object[][];
return o == null;");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void Function_ArrayReturn_AndArrayParam()
        {
            var result = _testHelper.ExecuteScript(@"
int[] Twice(int[] xs) { return new int[] { xs[0] * 2 }; }
var r = Twice(new int[] { 21 });
return r[0];");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void VarBinding_Jagged_BindsOuterType()
        {
            // var 绑定与交错数组的交互：绑 int[][]，同型重赋合法、跨型赋值同 var 规则拒绝
            var ok = _testHelper.ExecuteScript(
                "var j = new int[3][]; j = new int[1][]; return j.Length;");
            Assert.AreEqual(1, ok);

            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "var j = new int[3][]; j = \"str\";"));
            StringAssert.Contains("'String' to 'Int32[][]'", ex!.Message);
        }

        [Test]
        public void JaggedOfGeneric_ElementRows()
        {
            var result = _testHelper.ExecuteScript(@"
var rows = new List<int>[2];
rows[0] = new List<int>() { 1, 2 };
rows[1] = new List<int>() { 3 };
return rows[0].Count + rows[1].Count;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void NullRow_ChainedIndex_CleanError()
        {
            // C# 此处是 NullReferenceException；UCMD 给带行列号的运行错（解释器通用形态）。
            // 本测试钉死"干净报错而非挂死/裸异常"的行为基线。
            Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "var j = new int[2][]; return j[0][0];"));
        }

        [Test]
        public void Rectangular_StillRejected()
        {
            // NU-71 裁决③：矩形 [,] 签永久不支持——rank 逗号仍解析拒绝，MULTIDIM_ARRAY 指路
            var (_, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse("var g = new int[3, 4];");
            Assert.IsNotEmpty(errors);
        }

        [Test]
        public void JaggedWithFlatInitializer_RejectedWithGuidance()
        {
            // 平铺初始化器落在 jagged 创建上（new int[3][] { 1, 2 }）：AstBuilder 定向报错
            // 指路尺寸式（C# 的 new int[3][] { ... } 同样非法）
            var (_, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse("var n = new int[3][] { 1, 2 };");
            Assert.IsNotEmpty(errors);
            StringAssert.Contains("jagged", errors[0].Message);
        }

        [Test]
        public void NestedBraceInitializer_Rejected()
        {
            // 嵌套花括号（new int[][] { {1,2} }）签不支持：内层 '{' 不是表达式，语法层拒绝
            //（NU-71 裁决③签核行；指引见 MULTIDIM_ARRAY 与差异表）
            var (_, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse("var n = new int[][] { { 1, 2 } };");
            Assert.IsNotEmpty(errors);
        }
    }
}
