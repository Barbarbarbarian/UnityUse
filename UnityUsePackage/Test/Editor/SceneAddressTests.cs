#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityUse.Editor;
using UnityUse.Runtime.Utils;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// scene: 限定地址语法与 DontDestroyOnLoad 工具的 EditMode 测试。
    /// DDOL 场景内容只在播放态存在——播放态行为（探针枚举/Enviro 场景）靠 execute_script 冒烟；
    /// 这里锁定解析语义、限定路径生成、未知 scheme 报错和编辑态安全性。
    /// </summary>
    [TestFixture]
    public class SceneAddressTests
    {
        #region TryParseSceneQualified

        [Test]
        public void Parse_SceneQualified_WithNameAndPath()
        {
            var ok = SceneAddress.TryParseSceneQualified("scene:DontDestroyOnLoad/Enviro 3", out var sceneName, out var rel);
            Assert.That(ok, Is.True);
            Assert.That(sceneName, Is.EqualTo("DontDestroyOnLoad"));
            Assert.That(rel, Is.EqualTo("Enviro 3"));
        }

        [Test]
        public void Parse_SceneQualified_SceneOnly()
        {
            var ok = SceneAddress.TryParseSceneQualified("scene:MyScene", out var sceneName, out var rel);
            Assert.That(ok, Is.True);
            Assert.That(sceneName, Is.EqualTo("MyScene"));
            Assert.That(rel, Is.EqualTo(""));
        }

        [Test]
        public void Parse_PlainPath_NotQualified()
        {
            Assert.That(SceneAddress.TryParseSceneQualified("/Root/Child", out _, out _), Is.False);
            Assert.That(SceneAddress.TryParseSceneQualified("Root/Child", out _, out _), Is.False);
            Assert.That(SceneAddress.TryParseSceneQualified("scene", out _, out _), Is.False, "缺冒号是普通名字");
        }

        #endregion

        #region TryDetectScheme

        [Test]
        public void DetectScheme_AssetPrefix_Detected()
        {
            Assert.That(SceneAddress.TryDetectScheme("asset:Assets/X.prefab", out var scheme), Is.True);
            Assert.That(scheme, Is.EqualTo("asset:"));
        }

        [Test]
        public void DetectScheme_PlainPathsWithColon_NotScheme()
        {
            // "a/b:c" 冒号在斜杠后——对象名含冒号的普通路径
            Assert.That(SceneAddress.TryDetectScheme("a/b:c", out _), Is.False);
            Assert.That(SceneAddress.TryDetectScheme("/Root/Child", out _), Is.False);
            Assert.That(SceneAddress.TryDetectScheme("", out _), Is.False);
        }

        #endregion

        #region Resolve（普通路径兼容 + 限定地址 + 未知 scheme）

        [Test]
        public void Resolve_PlainPath_StillWorks()
        {
            var go = new GameObject("ZZ_ResolveRoot");
            try
            {
                var found = SceneAddress.Resolve("ZZ_ResolveRoot");
                Assert.That(found, Is.SameAs(go));

                var child = new GameObject("ZZ_Child");
                child.transform.parent = go.transform;
                Assert.That(SceneAddress.Resolve("/ZZ_ResolveRoot/ZZ_Child"), Is.SameAs(child));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Resolve_SceneQualified_ActiveSceneName()
        {
            // 正式 runner 的 EditMode 活动场景未命名且未保存（Additive 建场景会被拒）——
            // 改为把测试对象移入已存在的具名场景（MoveGameObjectToScene 编辑态可用）。
            var target = FirstNamedLoadedScene();
            if (target == null)
                Assert.Ignore("no named loaded scene (EditMode test runner uses an unnamed scene)");

            var go = new GameObject("ZZ_QualifiedRoot");
            UnityEditor.SceneManagement.EditorSceneManager.MoveGameObjectToScene(go, target.Value.Scene);
            try
            {
                var found = SceneAddress.Resolve("scene:" + target.Value.Name + "/ZZ_QualifiedRoot");
                Assert.That(found, Is.SameAs(go), "scene:<场景名>/<路径> 应解析成功");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Resolve_SceneQualified_EmptyRelative_ReturnsNull()
        {
            var target = FirstNamedLoadedScene();
            if (target == null)
                Assert.Ignore("no named loaded scene (EditMode test runner uses an unnamed scene)");
            // 场景根浏览语义归 list_hierarchy，单对象寻址返回 null
            Assert.That(SceneAddress.Resolve("scene:" + target.Value.Name), Is.Null);
        }

        [Test]
        public void Resolve_EmptySceneName_ThrowsClearError()
        {
            // "scene:/x"（空场景名）——曾静默落入自相矛盾的 scheme 错误
            //（"Unsupported 'scene:' — supported: 'scene:'"）
            var ex = Assert.Throws<System.Exception>(() => SceneAddress.Resolve("scene:/Root"));
            Assert.That(ex!.Message, Does.Contain("Scene name is empty"));
        }

        [Test]
        public void Resolve_UnknownScheme_ThrowsWithGuidance()
        {
            var ex = Assert.Throws<Exception>(() => SceneAddress.Resolve("asset:Assets/X.prefab"));
            Assert.That(ex!.Message, Does.Contain("asset:"));
            Assert.That(ex.Message, Does.Contain("scene:"));
        }

        [Test]
        public void Resolve_UnknownScene_ReturnsNull()
        {
            Assert.That(SceneAddress.Resolve("scene:ZZ_NoSuchScene/Root"), Is.Null);
        }

        #endregion

        #region DDOL 工具（编辑态安全性）

        [Test]
        public void Ddol_CollectRoots_EditMode_ReturnsEmpty()
        {
            // 编辑态 DontDestroyOnLoad 场景无内容，探针跳过（不创建物体、不异常）
            var roots = new List<GameObject>();
            Assert.DoesNotThrow(() => SceneAddress.CollectDontDestroyOnLoadRoots(roots));
            Assert.That(roots, Is.Empty);
        }

        [Test]
        public void Ddol_IsDontDestroyOnLoad_FalseForSceneObject()
        {
            var go = new GameObject("ZZ_NormalSceneObj");
            try
            {
                Assert.That(SceneAddress.IsDontDestroyOnLoad(go), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Ddol_TryCollectSceneRoots_ReservedNameExistsInEditMode()
        {
            // 保留名场景恒"存在"（编辑态内容为空）——浏览该场景返回空列表而不是报"场景不存在"
            var roots = new List<GameObject>();
            var exists = SceneAddress.TryCollectSceneRoots("DontDestroyOnLoad", roots);
            Assert.That(exists, Is.True);
            Assert.That(roots, Is.Empty);
        }

        #endregion

        #region 限定路径生成（GetPath 集成）

        [Test]
        public void GetPath_NormalSceneObject_NoPrefix()
        {
            var go = new GameObject("ZZ_PathObj");
            try
            {
                var path = ScenePathUtil.GetPath(go);
                Assert.That(path, Is.EqualTo("/ZZ_PathObj").Or.EqualTo("ZZ_PathObj"));
                Assert.That(path.StartsWith("scene:"), Is.False, "普通场景对象路径不加前缀");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        #endregion

        /// <summary>第一个具名的已加载场景（正式 EditMode runner 的活动场景未命名）</summary>
        private static (UnityEngine.SceneManagement.Scene Scene, string Name)? FirstNamedLoadedScene()
        {
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (s.isLoaded && !string.IsNullOrEmpty(s.name)) return (s, s.name);
            }
            return null;
        }
    }
}
#endif
