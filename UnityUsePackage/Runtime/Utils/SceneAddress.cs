#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UnityUse.Runtime.Utils
{
    /// <summary>
    /// scene: 限定地址语法与 DontDestroyOnLoad 场景工具（Editor/Runtime 共用）。
    /// <para>
    /// 语法：`scene:&lt;场景名&gt;/&lt;场景内相对路径&gt;`。保留名 `DontDestroyOnLoad` 经临时物体探针枚举
    /// （SceneManager 的场景列表不含该场景，Unity 无官方枚举 API）。`scene:&lt;名&gt;` 不带相对路径
    /// 表示"该场景的根列表"，由 list_hierarchy 处理，不是单对象寻址。
    /// </para>
    /// <para>
    /// 不带前缀的路径语义完全不变（在所有已加载场景的根对象中解析，含 inactive，同名根逐一尝试）。
    /// 未知 scheme（如 `asset:`）抛出带指引的异常，而不是静默按普通路径解析失败。
    /// </para>
    /// </summary>
    internal static class SceneAddress
    {
        public const string Scheme = "scene:";
        public const string DontDestroyOnLoadName = "DontDestroyOnLoad";

        /// <summary>解析 scene: 限定地址。"scene:Name" 或 "scene:Name/Rel/Path" 返回 true。</summary>
        public static bool TryParseSceneQualified(string path, out string sceneName, out string relativePath)
        {
            sceneName = "";
            relativePath = "";
            if (string.IsNullOrEmpty(path) || !path.StartsWith(Scheme, StringComparison.Ordinal))
                return false;

            var rest = path.Substring(Scheme.Length);
            var slash = rest.IndexOf('/');
            if (slash < 0)
            {
                sceneName = rest.TrimEnd('/');
            }
            else
            {
                sceneName = rest.Substring(0, slash);
                relativePath = rest.Substring(slash + 1).TrimStart('/');
            }
            return sceneName.Length > 0;
        }

        /// <summary>
        /// 检测 "xxx:" 形式的 scheme 前缀：字母开头，冒号出现在首个 '/' 之前。
        /// 用于对未知 scheme（如 asset:）给出精确报错。注意：名字含冒号的根对象
        /// （如 "a:b"）会被误判为 scheme——文档已注明此边界。
        /// </summary>
        public static bool TryDetectScheme(string path, out string scheme)
        {
            scheme = "";
            if (string.IsNullOrEmpty(path)) return false;

            var colon = path.IndexOf(':');
            if (colon <= 0) return false;

            var slash = path.IndexOf('/');
            if (slash >= 0 && slash < colon) return false; // "a/b:c" 是普通路径

            for (var i = 0; i < colon; i++)
            {
                var c = path[i];
                var isLetter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                var isDigit = i > 0 && c >= '0' && c <= '9';
                if (!isLetter && !isDigit) return false;
            }

            scheme = path.Substring(0, colon + 1);
            return true;
        }

        /// <summary>对象是否属于 DontDestroyOnLoad 场景（该场景的内部名固定）。</summary>
        public static bool IsDontDestroyOnLoad(GameObject go)
            => go != null && go.scene.IsValid() && go.scene.name == DontDestroyOnLoadName;

        /// <summary>
        /// 限定路径生成：DDOL 场景对象加 "scene:DontDestroyOnLoad" 前缀，其他场景对象原样返回。
        /// 普通/Editor 风格（带前导 /）与 Runtime 风格（不带）都归一为 "scene:DontDestroyOnLoad/Rel/Path"。
        /// </summary>
        public static string Qualify(GameObject go, string path)
        {
            if (!IsDontDestroyOnLoad(go)) return path;
            return Scheme + DontDestroyOnLoadName + (path.StartsWith("/", StringComparison.Ordinal) ? path : "/" + path);
        }

        /// <summary>
        /// 统一路径解析：scene: 限定地址 → 对应场景内解析；普通路径 → 所有已加载场景根
        /// （含 inactive，同名根逐一尝试）。未知 scheme 抛异常。找不到返回 null。
        /// </summary>
        public static GameObject? Resolve(string path)
        {
            if (string.IsNullOrEmpty(path) || path == "/") return null;

            if (TryParseSceneQualified(path, out var sceneName, out var relativePath))
            {
                return ResolveSceneQualified(sceneName, relativePath);
            }

            // "scene:/x"（空场景名）：TryParse 对空名返回 false，此前静默落到下面的 scheme
            // 错误，消息自相矛盾（"Unsupported 'scene:' — supported: 'scene:'"）——明确报出真实原因
            if (path.StartsWith(Scheme, StringComparison.Ordinal))
                throw new Exception("Scene name is empty in qualified address 'scene:/...'. " +
                    "Note: Unity's EditMode test runner executes in an unnamed scene (name == \"\").");

            if (TryDetectScheme(path, out var scheme))
                throw new Exception($"Unsupported path scheme '{scheme}' — supported: '{Scheme}'. Assets are addressed via the dedicated asset_path parameter, not path prefixes.");

            var parts = path.TrimStart('/').Split('/');
            if (parts.Length == 0 || parts[0].Length == 0) return null;

            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;

                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name != parts[0]) continue;
                    if (parts.Length == 1) return root;

                    var t = root.transform;
                    var resolved = true;
                    for (var j = 1; j < parts.Length; j++)
                    {
                        t = t.Find(parts[j]);
                        if (t == null) { resolved = false; break; }
                    }
                    if (resolved) return t!.gameObject;
                }
            }
            return null;
        }

        /// <summary>scene: 限定地址的场景内解析。空相对路径不是单对象寻址（返回 null，由 list_hierarchy 处理）。</summary>
        public static GameObject? ResolveSceneQualified(string sceneName, string relativePath)
        {
            if (string.IsNullOrEmpty(sceneName) || relativePath.Length == 0) return null;

            var roots = new List<GameObject>();
            if (!TryCollectSceneRoots(sceneName, roots)) return null;

            var parts = relativePath.Split('/');
            foreach (var root in roots)
            {
                if (root.name != parts[0]) continue;
                if (parts.Length == 1) return root;

                var t = root.transform;
                var resolved = true;
                for (var j = 1; j < parts.Length; j++)
                {
                    t = t.Find(parts[j]);
                    if (t == null) { resolved = false; break; }
                }
                if (resolved) return t!.gameObject;
            }
            return null;
        }

        /// <summary>
        /// 按场景名收集根对象：已加载场景按名精确匹配（重名取第一个加载的）；
        /// 保留名 DontDestroyOnLoad 走探针。返回是否存在该场景。
        /// </summary>
        public static bool TryCollectSceneRoots(string sceneName, List<GameObject> roots)
        {
            if (string.IsNullOrEmpty(sceneName)) return false;

            if (sceneName == DontDestroyOnLoadName)
            {
                CollectDontDestroyOnLoadRoots(roots);
                return true; // 场景恒存在（编辑态内容为空，探针安全返回）
            }

            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || scene.name != sceneName) continue;
                roots.AddRange(scene.GetRootGameObjects());
                return true;
            }
            return false;
        }

        /// <summary>
        /// DontDestroyOnLoad 场景不在 SceneManager 场景列表中，Unity 无官方枚举 API——
        /// 用临时物体探针获取其句柄（Scene 是 handle 结构体，探针销毁后仍有效）。
        /// 仅播放态有内容；编辑态 DontDestroyOnLoad 调用无效，直接返回。
        /// </summary>
        public static void CollectDontDestroyOnLoadRoots(List<GameObject> roots)
        {
            if (!Application.isPlaying) return;

            var temp = new GameObject("DDOL_Scene_Probe") { hideFlags = HideFlags.HideInHierarchy };
            try
            {
                UnityEngine.Object.DontDestroyOnLoad(temp);
                var scene = temp.scene;
                if (scene.IsValid() && scene.isLoaded)
                {
                    // GetRootGameObjects 含刚创建的探针自身——必须排除，
                    // 否则 finally 销毁探针后列表里留下已销毁引用，调用方遍历即抛异常
                    foreach (var root in scene.GetRootGameObjects())
                        if (root != temp)
                            roots.Add(root);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }
    }
}
