#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEditor;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-19（run3g S4）：数组写入三线回归。
    /// ① "field.Array.size" 写入曾被整体拒绝（ArraySize 在不支持清单）——支持后
    ///    "先增长后填充"有了 SerializedObject 单管道正路（run3g 当年反射写字段 +
    ///    SerializedObject 写元素混管道快照失同步，正是元素丢失的温床）；增长时
    ///    Unity 原生物化内联类默认实例（Inspector "+" 同源）。
    /// ② ObjectReference 数组的 null 元素本就合法（fileID:0）——锁定既有支持。
    /// ③ 内联类数组的 null 元素保持响亮拒绝（Unity 确实存不下），但指引必须指向
    ///    真正可走的路（逐元素 new / Array.size 增长），而非 DebugUtils（不持久）
    ///    或 [SerializeReference]（改不了声明）——run3g 的 new ViewPreset[3] 场景。
    /// </summary>
    [TestFixture]
    public class PropUtilsArrayWriteTests
    {
        [System.Serializable]
        public class Nu19Item
        {
            public int v = 7;
        }

        public class Nu19TestComponent : MonoBehaviour
        {
            public Nu19Item[] items = new Nu19Item[0];
            public Material[] mats = new Material[0];
        }

        [Test]
        public void ArraySizePath_GrowsArray_AndMaterializesInlineDefaults()
        {
            var go = new GameObject("nu19a");
            try
            {
                var c = go.AddComponent<Nu19TestComponent>();
                UnityUse.Editor.PropUtils.SetProperty(c, "items.Array.size", 3);
                // 新开 SerializedObject 回读——证明经序列化系统持久，而非内存态
                using (var so = new SerializedObject(c))
                {
                    var items = so.FindProperty("items");
                    Assert.AreEqual(3, items.arraySize, "Array.size 写入必须真正改变数组长度");
                    // 增长的元素是物化的默认实例，不是 null 悬槽；但序列化层增长写的是
                    // 类型默认零值（字段初始化器 v=7 不运行——那是 Inspector "+" 的托管
                    // 构造路径，与 SerializedObject.arraySize++ 的语义差异，实测 2026-11-19）
                    Assert.AreEqual(0, items.GetArrayElementAtIndex(2).FindPropertyRelative("v").intValue,
                        "增长出的内联类元素是序列化默认值实例（零值，非字段初始化器值）");
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ObjectReferenceArray_NullElement_PersistsAsFileID0()
        {
            var go = new GameObject("nu19b");
            var mat = new Material(Shader.Find("Standard"));
            try
            {
                var c = go.AddComponent<Nu19TestComponent>();
                UnityUse.Editor.PropUtils.SetProperty(c, "mats", new[] { mat, null });
                using (var so = new SerializedObject(c))
                {
                    var mats = so.FindProperty("mats");
                    Assert.AreEqual(2, mats.arraySize);
                    Assert.AreEqual(mat, mats.GetArrayElementAtIndex(0).objectReferenceValue);
                    Assert.IsNull(mats.GetArrayElementAtIndex(1).objectReferenceValue,
                        "ObjectReference 数组的 null 元素 = fileID:0，合法且必须持久");
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(mat);
            }
        }

        [Test]
        public void InlineClassArray_NullElement_RejectsLoudlyWithActionablePath()
        {
            var go = new GameObject("nu19c");
            try
            {
                var c = go.AddComponent<Nu19TestComponent>();
                var ex = Assert.Throws<System.InvalidOperationException>(() =>
                    UnityUse.Editor.PropUtils.SetProperty(c, "items", new Nu19Item[2]),
                    "内联类数组的 null 元素必须响亮拒绝——静默物化或静默丢弃都不可接受");
                StringAssert.Contains("inline-class array elements", ex.Message);
                StringAssert.Contains("Array.size", ex.Message,
                    "指引必须给出 Array.size 增长这条正路（run3g 的 new ViewPreset[3] 场景的可行解）");
                StringAssert.Contains("new ", ex.Message,
                    "指引必须点名逐元素 new 构造");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
#endif
