using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor
{
    [CustomEditor(typeof(UcmdFileBehaviour))]
    public class UcmdFileBehaviourInspector : UnityEditor.Editor
    {
        private SerializedProperty _scriptPathProp;
        private SerializedProperty _callAwakeProp;
        private SerializedProperty _callStartProp;
        private SerializedProperty _callOnEnableProp;
        private SerializedProperty _callOnDisableProp;
        private SerializedProperty _callOnDestroyProp;
        private SerializedProperty _callUpdateProp;

        private bool _functionsFoldout;
        private bool _variablesFoldout;

        // 缓存 Edit mode 下从文件解析的参数
        private Dictionary<string, ScriptParameterHelper.ParamInfo> _cachedParamInfo;
        private string _cachedScriptPath;

        private void OnEnable()
        {
            _scriptPathProp = serializedObject.FindProperty("_scriptPath");
            _callAwakeProp = serializedObject.FindProperty("_callAwake");
            _callStartProp = serializedObject.FindProperty("_callStart");
            _callOnEnableProp = serializedObject.FindProperty("_callOnEnable");
            _callOnDisableProp = serializedObject.FindProperty("_callOnDisable");
            _callOnDestroyProp = serializedObject.FindProperty("_callOnDestroy");
            _callUpdateProp = serializedObject.FindProperty("_callUpdate");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            var behaviour = (UcmdFileBehaviour)target;

            // 错误显示
            if (!string.IsNullOrEmpty(behaviour.LastError))
            {
                EditorGUILayout.HelpBox(behaviour.LastError, MessageType.Error);
            }

            // 脚本路径 + 浏览 + 打开按钮
            EditorGUILayout.LabelField("Script Path (StreamingAssets)", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(_scriptPathProp, GUIContent.none);
            if (GUILayout.Button("...", GUILayout.Width(25)))
            {
                BrowseScriptFile(behaviour);
            }
            if (GUILayout.Button("Open", GUILayout.Width(50)))
            {
                OpenScriptFile(behaviour.ScriptPath);
            }
            EditorGUILayout.EndHorizontal();

            // 文件状态提示
            var fullPath = GetFullPath(behaviour.ScriptPath);
            if (!string.IsNullOrEmpty(behaviour.ScriptPath))
            {
                if (File.Exists(fullPath))
                {
                    EditorGUILayout.HelpBox(fullPath, MessageType.None);
                }
                else
                {
                    EditorGUILayout.HelpBox($"File not found: {fullPath}", MessageType.Warning);
                }
            }

            // Reload 按钮
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Reload Script", GUILayout.Height(28)))
            {
                behaviour.Reload(preserveVariables: false);
            }
            if (GUILayout.Button("Reload (Keep Vars)", GUILayout.Height(28)))
            {
                behaviour.Reload(preserveVariables: true);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(5);

            // 参数变量编辑区
            DrawParamVariables(behaviour);

            EditorGUILayout.Space(5);

            // 生命周期开关
            EditorGUILayout.LabelField("Lifecycle Events", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_callAwakeProp, new GUIContent("Awake"));
            EditorGUILayout.PropertyField(_callStartProp, new GUIContent("Start"));
            EditorGUILayout.PropertyField(_callOnEnableProp, new GUIContent("OnEnable"));
            EditorGUILayout.PropertyField(_callOnDisableProp, new GUIContent("OnDisable"));
            EditorGUILayout.PropertyField(_callOnDestroyProp, new GUIContent("OnDestroy"));
            EditorGUILayout.PropertyField(_callUpdateProp, new GUIContent("Update"));

            EditorGUILayout.Space(5);

            // 函数/变量列表（仅运行时）
            if (Application.isPlaying)
            {
                DrawFunctionList(behaviour);
                DrawVariableList(behaviour);
            }

            serializedObject.ApplyModifiedProperties();

            if (Application.isPlaying && behaviour.IsInitialized)
            {
                Repaint();
            }
        }

        #region File Operations

        private static string GetFullPath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return "";
            return Path.Combine(Application.streamingAssetsPath, relativePath);
        }

        private void BrowseScriptFile(UcmdFileBehaviour behaviour)
        {
            // 确保 StreamingAssets 目录存在
            if (!Directory.Exists(Application.streamingAssetsPath))
            {
                Directory.CreateDirectory(Application.streamingAssetsPath);
            }

            var selected = EditorUtility.OpenFilePanel(
                "Select UCMD Script",
                Application.streamingAssetsPath,
                "ucmd");

            if (string.IsNullOrEmpty(selected)) return;

            // 转换为相对于 StreamingAssets 的路径
            var relativePath = Path.GetRelativePath(Application.streamingAssetsPath, selected)
                .Replace('\\', '/');

            behaviour.ScriptPath = relativePath;
            _scriptPathProp.stringValue = relativePath;
            serializedObject.ApplyModifiedProperties();

            // 清除缓存，强制重新解析参数
            _cachedScriptPath = null;
        }

        private void OpenScriptFile(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                EditorUtility.DisplayDialog("Open Script", "Script path is empty.", "OK");
                return;
            }

            var fullPath = GetFullPath(relativePath);

            // 文件不存在时提示创建
            if (!File.Exists(fullPath))
            {
                var dir = Path.GetDirectoryName(fullPath);
                if (!Directory.Exists(dir) && dir != null)
                {
                    Directory.CreateDirectory(dir);
                }

                if (EditorUtility.DisplayDialog("File Not Found",
                    $"File does not exist:\n{fullPath}\n\nCreate it?",
                    "Create", "Cancel"))
                {
                    File.WriteAllText(fullPath, "// @param \n\nvoid Start()\n{\n\t\n}\n");
                    AssetDatabase.Refresh();
                }
                else
                {
                    return;
                }
            }

            // 用系统默认编辑器打开
            EditorUtility.OpenWithDefaultApp(fullPath);
        }

        /// <summary>
        /// 从文件读取脚本内容
        /// </summary>
        private string ReadScriptFile(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return null;
            var fullPath = GetFullPath(relativePath);
            if (!File.Exists(fullPath)) return null;
            return File.ReadAllText(fullPath);
        }

        #endregion

        #region Parameter Drawing

        /// <summary>
        /// 获取参数元数据：运行时从 executor 获取，编辑时从文件解析
        /// </summary>
        private Dictionary<string, ScriptParameterHelper.ParamInfo> GetParamMetadata(UcmdFileBehaviour behaviour)
        {
            // 运行时优先用 executor 持有的
            if (Application.isPlaying && behaviour.IsInitialized)
            {
                var runtimeInfo = behaviour.GetParamInfo();
                if (runtimeInfo != null && runtimeInfo.Count > 0)
                    return runtimeInfo;
            }

            // 编辑时从文件读取并解析（带缓存，路径不变时不重新读文件）
            var scriptPath = behaviour.ScriptPath;
            if (scriptPath != _cachedScriptPath)
            {
                _cachedScriptPath = scriptPath;
                var scriptText = ReadScriptFile(scriptPath);
                _cachedParamInfo = scriptText != null
                    ? ScriptParameterHelper.ParseParamMetadata(scriptText)
                    : null;
            }
            return _cachedParamInfo;
        }

        private void DrawParamVariables(UcmdFileBehaviour behaviour)
        {
            var paramInfo = GetParamMetadata(behaviour);
            if (paramInfo == null || paramInfo.Count == 0) return;

            EditorGUILayout.LabelField("Parameters", EditorStyles.boldLabel);

            var overrideValues = behaviour.GetOverrideValues() ?? new Dictionary<string, object>();

            foreach (var kvp in paramInfo)
            {
                var info = kvp.Value;
                var currentValue = GetCurrentParamValue(behaviour, info, overrideValues);

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(new GUIContent(info.Name, info.Description), GUILayout.Width(140));

                var newValue = DrawParamField(info, currentValue);
                if (!Equals(currentValue, newValue))
                {
                    behaviour.SetOverrideValue(info.Name, newValue);
                    if (behaviour.IsInitialized)
                    {
                        behaviour.SetVariable(info.Name, newValue);
                    }
                }

                EditorGUILayout.EndHorizontal();
            }
        }

        private object GetCurrentParamValue(UcmdFileBehaviour behaviour,
            ScriptParameterHelper.ParamInfo info, Dictionary<string, object> overrideValues)
        {
            if (behaviour.IsInitialized)
            {
                var val = behaviour.GetVariable(info.Name);
                if (val != null) return val;
            }

            if (overrideValues.TryGetValue(info.Name, out var overVal))
            {
                return overVal;
            }

            if (info.DefaultValue != null)
            {
                return ScriptParameterHelper.ParseDefaultValue(info.Type, info.DefaultValue);
            }

            return null;
        }

        private object DrawParamField(ScriptParameterHelper.ParamInfo info, object value)
        {
            switch (info.Type.ToLower())
            {
                case "float":
                case "double":
                    var fVal = value != null ? Convert.ToSingle(value) : 0f;
                    return EditorGUILayout.FloatField(fVal);
                case "int":
                case "long":
                    var iVal = value != null ? Convert.ToInt32(value) : 0;
                    return EditorGUILayout.IntField(iVal);
                case "bool":
                    var bVal = value != null && Convert.ToBoolean(value);
                    return EditorGUILayout.Toggle(bVal);
                case "string":
                    var sVal = value as string ?? "";
                    return EditorGUILayout.TextField(sVal);
                default:
                    var defVal = value?.ToString() ?? "";
                    return EditorGUILayout.TextField(defVal);
            }
        }

        #endregion

        #region Runtime Info

        private void DrawFunctionList(UcmdFileBehaviour behaviour)
        {
            var functions = behaviour.GetFunctionNames();
            if (functions == null || functions.Length == 0) return;

            _functionsFoldout = EditorGUILayout.Foldout(_functionsFoldout, $"Functions ({functions.Length})");
            if (!_functionsFoldout) return;

            EditorGUI.indentLevel++;
            foreach (var name in functions)
            {
                EditorGUILayout.LabelField(name);
            }
            EditorGUI.indentLevel--;
        }

        private void DrawVariableList(UcmdFileBehaviour behaviour)
        {
            var variables = behaviour.GetVariableNames();
            if (variables == null || variables.Length == 0) return;

            _variablesFoldout = EditorGUILayout.Foldout(_variablesFoldout, $"Variables ({variables.Length})");
            if (!_variablesFoldout) return;

            EditorGUI.indentLevel++;
            foreach (var name in variables)
            {
                var val = behaviour.GetVariable(name);
                var display = val != null ? val.ToString() : "null";
                EditorGUILayout.LabelField(name, display);
            }
            EditorGUI.indentLevel--;
        }

        #endregion
    }
}