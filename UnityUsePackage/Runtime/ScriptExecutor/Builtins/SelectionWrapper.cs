using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;

namespace UnityUse.ScriptExecutor.Builtins
{
    /// <summary>
    /// Selection 包装器（仅编辑器模式）
    /// </summary>
    public class SelectionWrapper
    {
        public GameObject activeGameObject => Selection.activeGameObject;
        public GameObject[] gameObjects => Selection.gameObjects;
        public UnityEngine.Object activeObject => Selection.activeObject;

        public void SetActive(GameObject go)
        {
            Selection.activeGameObject = go;
        }
    }
}
#endif
