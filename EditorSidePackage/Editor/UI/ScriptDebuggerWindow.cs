using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityMcp.Editor.Commands.ScriptExecutor;

namespace UnityMcp.Editor.UI
{
    /// <summary>
    /// MCP 脚本调试器窗口
    /// </summary>
    public class ScriptDebuggerWindow : EditorWindow
    {
        private const string MenuPath = "Tools/Unity MCP/Script Debugger";

        // 脚本内容
        private string _scriptContent = "";
        private Vector2 _scriptScrollPosition;
        private Vector2 _resultScrollPosition;

        // 执行结果
        private string _lastResult = "";
        private bool _lastSuccess;

        // 文件路径
        private string _currentFilePath = "";

        // 样式
        private GUIStyle? _scriptTextStyle;
        private GUIStyle? _resultStyleSuccess;
        private GUIStyle? _resultStyleError;

        [MenuItem(MenuPath)]
        public static void ShowWindow()
        {
            var window = GetWindow<ScriptDebuggerWindow>("MCP Script Debugger");
            window.minSize = new Vector2(500, 400);
            window.Show();
        }

        private void OnGUI()
        {
            InitializeStyles();

            EditorGUILayout.Space(5);

            // 工具栏
            DrawToolbar();

            EditorGUILayout.Space(5);

            // 脚本编辑区
            DrawScriptArea();

            EditorGUILayout.Space(5);

            // 执行按钮
            DrawExecutionButtons();

            EditorGUILayout.Space(5);

            // 结果区域
            DrawResultArea();
        }

        private void InitializeStyles()
        {
            if (_scriptTextStyle == null)
            {
                _scriptTextStyle = new GUIStyle(EditorStyles.textArea)
                {
                    font = EditorStyles.boldFont,
                    fontSize = 12,
                    wordWrap = false
                };
            }

            if (_resultStyleSuccess == null)
            {
                _resultStyleSuccess = new GUIStyle(EditorStyles.textArea)
                {
                    fontSize = 11,
                    normal = { textColor = new Color(0.2f, 0.6f, 0.2f) }
                };
            }

            if (_resultStyleError == null)
            {
                _resultStyleError = new GUIStyle(EditorStyles.textArea)
                {
                    fontSize = 11,
                    normal = { textColor = new Color(0.8f, 0.2f, 0.2f) }
                };
            }
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            if (GUILayout.Button("新建", EditorStyles.toolbarButton, GUILayout.Width(50)))
            {
                NewScript();
            }

            if (GUILayout.Button("打开", EditorStyles.toolbarButton, GUILayout.Width(50)))
            {
                OpenScript();
            }

            GUI.enabled = !string.IsNullOrEmpty(_currentFilePath);
            if (GUILayout.Button("保存", EditorStyles.toolbarButton, GUILayout.Width(50)))
            {
                SaveScript();
            }
            GUI.enabled = true;

            GUILayout.Space(10);

            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                var fileName = Path.GetFileName(_currentFilePath);
                EditorGUILayout.LabelField(fileName, EditorStyles.miniLabel, GUILayout.Width(200));
            }

            GUILayout.FlexibleSpace();

            EditorGUILayout.EndHorizontal();
        }

        private void DrawScriptArea()
        {
            EditorGUILayout.LabelField("脚本代码", EditorStyles.boldLabel);

            EditorGUILayout.BeginVertical(EditorStyles.textArea, GUILayout.Height(200));

            _scriptScrollPosition = EditorGUILayout.BeginScrollView(_scriptScrollPosition, GUILayout.ExpandHeight(true));

            _scriptContent = EditorGUILayout.TextArea(_scriptContent, _scriptTextStyle, GUILayout.ExpandHeight(true));

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawExecutionButtons()
        {
            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button("执行脚本", GUILayout.Height(30), GUILayout.Width(100)))
            {
                ExecuteScript();
            }

            if (GUILayout.Button("执行并保存结果", GUILayout.Height(30), GUILayout.Width(120)))
            {
                ExecuteScript();
                if (!string.IsNullOrEmpty(_currentFilePath))
                {
                    SaveScript();
                }
            }

            GUILayout.FlexibleSpace();

            if (GUILayout.Button("清空结果", GUILayout.Height(30), GUILayout.Width(80)))
            {
                _lastResult = "";
            }

            EditorGUILayout.EndHorizontal();
        }

        private void DrawResultArea()
        {
            EditorGUILayout.LabelField("执行结果", EditorStyles.boldLabel);

            EditorGUILayout.BeginVertical(EditorStyles.textArea, GUILayout.ExpandHeight(true));

            _resultScrollPosition = EditorGUILayout.BeginScrollView(_resultScrollPosition, GUILayout.ExpandHeight(true));

            var style = _lastSuccess ? _resultStyleSuccess : _resultStyleError;
            EditorGUILayout.LabelField(_lastResult, style, GUILayout.ExpandHeight(true));

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        #region 文件操作

        private void NewScript()
        {
            _scriptContent = "// MCP 脚本\n\n";
            _currentFilePath = "";
            _lastResult = "";
        }

        private void OpenScript()
        {
            var defaultPath = GetDefaultScriptPath();

            var path = EditorUtility.OpenFilePanel("打开 MCP 脚本", defaultPath, "mcp");

            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    _scriptContent = File.ReadAllText(path);
                    _currentFilePath = path;

                    // 加载后立即验证
                    var validationResult = ValidateScript();
                    if (validationResult.IsValid)
                    {
                        _lastResult = $"已加载脚本: {path}\n验证通过";
                        _lastSuccess = true;
                        Debug.Log($"[MCP Script Debugger] 脚本验证通过: {path}");
                    }
                    else
                    {
                        _lastResult = $"已加载脚本: {path}\n验证失败:\n{validationResult.Error}";
                        _lastSuccess = false;
                        Debug.LogError($"[MCP Script Debugger] 脚本验证失败:\n{validationResult.Error}");
                    }
                }
                catch (Exception ex)
                {
                    _lastResult = $"加载失败: {ex.Message}";
                    _lastSuccess = false;
                    Debug.LogError($"[MCP Script Debugger] 加载失败: {ex.Message}");
                }
            }
        }

        private ValidationResult ValidateScript()
        {
            if (string.IsNullOrWhiteSpace(_scriptContent))
            {
                return new ValidationResult { IsValid = true };
            }

            try
            {
                // 1. 词法分析
                var lexer = new Lexer(_scriptContent);
                var tokens = lexer.Tokenize();

                // 2. 语法分析
                var parser = new Parser(tokens);
                var program = parser.Parse();

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(program);

                return new ValidationResult { IsValid = true };
            }
            catch (ScriptParseException ex)
            {
                return new ValidationResult
                {
                    IsValid = false,
                    Error = $"语法错误 (Line {ex.Line}, Col {ex.Column}): {ex.Message}"
                };
            }
            catch (ScriptSafetyException ex)
            {
                return new ValidationResult
                {
                    IsValid = false,
                    Error = $"安全检查 (Line {ex.Line}, Col {ex.Column}): {ex.Message}"
                };
            }
            catch (Exception ex)
            {
                return new ValidationResult
                {
                    IsValid = false,
                    Error = $"验证错误: {ex.Message}"
                };
            }
        }

        private class ValidationResult
        {
            public bool IsValid;
            public string Error;
        }

        private void SaveScript()
        {
            if (string.IsNullOrEmpty(_currentFilePath))
            {
                SaveScriptAs();
                return;
            }

            try
            {
                File.WriteAllText(_currentFilePath, _scriptContent);
                _lastResult = $"已保存: {_currentFilePath}";
                _lastSuccess = true;
            }
            catch (Exception ex)
            {
                _lastResult = $"保存失败: {ex.Message}";
                _lastSuccess = false;
            }
        }

        private void SaveScriptAs()
        {
            var defaultPath = GetDefaultScriptPath();

            // 确保目录存在
            if (!Directory.Exists(defaultPath))
            {
                Directory.CreateDirectory(defaultPath);
            }

            var path = EditorUtility.SaveFilePanel("保存 MCP 脚本", defaultPath, "NewScript", "mcp");

            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    File.WriteAllText(path, _scriptContent);
                    _currentFilePath = path;
                    _lastResult = $"已保存: {path}";
                    _lastSuccess = true;
                }
                catch (Exception ex)
                {
                    _lastResult = $"保存失败: {ex.Message}";
                    _lastSuccess = false;
                }
            }
        }

        private static string GetDefaultScriptPath()
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null) return "";

            return Path.Combine(projectRoot, "McpScripts");
        }

        #endregion

        #region 脚本执行

        private void ExecuteScript()
        {
            if (string.IsNullOrWhiteSpace(_scriptContent))
            {
                _lastResult = "脚本内容为空";
                _lastSuccess = false;
                Debug.LogWarning("[MCP Script Debugger] 脚本内容为空");
                return;
            }

            try
            {
                var parametersJson = $"{{\"script\":\"{EscapeJsonString(_scriptContent)}\"}}";
                var result = ScriptCommands.ExecuteScript(parametersJson);

                if (result.success)
                {
                    _lastSuccess = true;
                    _lastResult = FormatSuccessResult(result);
                    Debug.Log($"[MCP Script Debugger] 执行成功\n{_lastResult}");
                }
                else
                {
                    _lastSuccess = false;
                    _lastResult = FormatErrorResult(result.error);
                    // 使用 NoStacktrace 避免显示 LogError 本身的调用栈
                    Debug.LogFormat(LogType.Error, LogOption.NoStacktrace, null, "[MCP Script Debugger] 执行失败:\n{0}", _lastResult);
                }
            }
            catch (Exception ex)
            {
                _lastSuccess = false;
                _lastResult = $"执行异常: {ex.Message}";
                Debug.LogError($"[MCP Script Debugger] 执行异常: {ex.Message}");
            }
        }

        private static string EscapeJsonString(string str)
        {
            return str
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\n", "\\n")
                .Replace("\r", "\\r")
                .Replace("\t", "\\t");
        }

        private static string FormatSuccessResult(ScriptCommands.ExecuteScriptResult result)
        {
            var output = new System.Text.StringBuilder();
            output.AppendLine("执行成功");

            if (result.objects != null && result.objects.Count > 0)
            {
                output.AppendLine($"\n创建的对象 ({result.objects.Count}):");
                foreach (var obj in result.objects)
                {
                    output.AppendLine($"  - {obj.name} (path: {obj.path})");
                }
            }

            if (result.output != null && result.output.Count > 0)
            {
                output.AppendLine($"\n输出:");
                foreach (var line in result.output)
                {
                    output.AppendLine($"  {line}");
                }
            }

            if (!string.IsNullOrEmpty(result.script_path))
            {
                output.AppendLine($"\n脚本路径: {result.script_path}");
            }

            return output.ToString();
        }

        private static string FormatErrorResult(ScriptCommands.ExecuteScriptError error)
        {
            var output = new System.Text.StringBuilder();
            output.Append(error.message);

            if (error.line > 0)
            {
                output.Append($" (行 {error.line}");
                if (error.column > 0)
                {
                    output.Append($", 列 {error.column}");
                }
                output.Append(")");
            }

            if (!string.IsNullOrEmpty(error.stack_trace))
            {
                output.AppendLine("\n调用栈:");
                output.Append(error.stack_trace);
            }

            return output.ToString();
        }

        #endregion
    }
}
