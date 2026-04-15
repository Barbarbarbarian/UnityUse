using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor
{
    [CustomEditor(typeof(UcmdInlineBehaviour))]
    public class UcmdInlineBehaviourInspector : UnityEditor.Editor
    {
        private SerializedProperty _scriptTextProp;
        private SerializedProperty _callAwakeProp;
        private SerializedProperty _callStartProp;
        private SerializedProperty _callOnEnableProp;
        private SerializedProperty _callOnDisableProp;
        private SerializedProperty _callOnDestroyProp;
        private SerializedProperty _callUpdateProp;

        private bool _functionsFoldout;
        private bool _variablesFoldout;

        // 缓存 Edit mode 下从脚本解析的参数
        private Dictionary<string, ScriptParameterHelper.ParamInfo> _cachedParamInfo;
        private string _cachedScriptText;

        private void OnEnable()
        {
            _scriptTextProp = serializedObject.FindProperty("_scriptText");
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

            var behaviour = (UcmdInlineBehaviour)target;

            // 错误显示
            if (!string.IsNullOrEmpty(behaviour.LastError))
            {
                EditorGUILayout.HelpBox(behaviour.LastError, MessageType.Error);
            }

            // 脚本编辑区（不套 ScrollView，TextArea 自带滚动）
            EditorGUILayout.LabelField("UCMD Script", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_scriptTextProp, GUIContent.none, GUILayout.ExpandHeight(true), GUILayout.MinHeight(150));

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

            // 参数变量编辑区：运行时用 executor 的 paramInfo，编辑时从脚本文本解析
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

            // 函数列表（仅运行时）
            if (Application.isPlaying)
            {
                DrawFunctionList(behaviour);
                DrawVariableList(behaviour);
            }

            serializedObject.ApplyModifiedProperties();

            // 运行时持续重绘
            if (Application.isPlaying && behaviour.IsInitialized)
            {
                Repaint();
            }
        }

        /// <summary>
        /// 获取参数元数据：运行时从 executor 获取，编辑时从脚本文本实时解析
        /// </summary>
        private Dictionary<string, ScriptParameterHelper.ParamInfo> GetParamMetadata(UcmdInlineBehaviour behaviour)
        {
            // 运行时优先用 executor 持有的
            if (Application.isPlaying && behaviour.IsInitialized)
            {
                var runtimeInfo = behaviour.GetParamInfo();
                if (runtimeInfo != null && runtimeInfo.Count > 0)
                    return runtimeInfo;
            }

            // 编辑时从脚本文本解析（带缓存，仅在脚本变化时重新解析）
            var scriptText = behaviour.ScriptText;
            if (scriptText != _cachedScriptText)
            {
                _cachedScriptText = scriptText;
                _cachedParamInfo = ScriptParameterHelper.ParseParamMetadata(scriptText ?? "");
            }
            return _cachedParamInfo;
        }

        private void DrawParamVariables(UcmdInlineBehaviour behaviour)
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
                var label = string.IsNullOrEmpty(info.Description) ? info.Name : $"{info.Name} ({info.Description})";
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

        private object GetCurrentParamValue(UcmdInlineBehaviour behaviour,
            ScriptParameterHelper.ParamInfo info, Dictionary<string, object> overrideValues)
        {
            // 运行时从 executor 读取当前值
            if (behaviour.IsInitialized)
            {
                var val = behaviour.GetVariable(info.Name);
                if (val != null) return val;
            }

            // 从 override 值读取
            if (overrideValues.TryGetValue(info.Name, out var overVal))
            {
                return overVal;
            }

            // 使用默认值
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

        private void DrawFunctionList(UcmdInlineBehaviour behaviour)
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

        private void DrawVariableList(UcmdInlineBehaviour behaviour)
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
    }
}
