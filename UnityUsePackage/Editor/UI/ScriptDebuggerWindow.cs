#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor.UI
{
    /// <summary>
    /// 脚本元数据
    /// </summary>
    internal class ScriptMetadata
    {
        public string name = null!;
        public string description = null!;
        public string category = null!;
        public string returns = null!;
        public List<ScriptParameter> parameters = new();
    }

    /// <summary>
    /// 脚本参数定义
    /// </summary>
    internal class ScriptParameter
    {
        public string name = null!;
        public string type = null!;
        public string defaultValue = null!;
        public string description = null!;
    }

    /// <summary>
    /// UCMD 脚本调试器窗口
    /// </summary>
    internal class ScriptDebuggerWindow : EditorWindow
    {
        private const string MenuPath = "Tools/NovaUnityUse/Script Debugger";

        // 脚本内容
        private string _scriptContent = "";
        private Vector2 _scriptScrollPosition;
        private Vector2 _resultScrollPosition;

        // 执行结果
        private string _lastResult = "";
        private bool _lastSuccess;

        // 文件路径
        private string _currentFilePath = "";

        // 元数据
        private ScriptMetadata? _metadata;
        private Dictionary<string, string> _paramValues = new();
        private bool _showMetadata = true;
        private bool _showParameters = true;

        // 单步调试
        private SteppableExecutor? _stepExecutor;
        private bool _isStepDebugging;
        private int _currentDebugLine;
        private int _debugLineOffset;  // 注入代码产生的行号偏移
        private string _runToLineInput = "1";  // 用户输入的目标行号
        private VariableSnapshot? _lastVariableSnapshot;
        private Vector2 _variableScrollPosition;

        // 样式
        private GUIStyle? _scriptTextStyle;
        private GUIStyle? _resultStyleSuccess;
        private GUIStyle? _resultStyleError;
        private GUIStyle? _metadataStyle;
        private GUIStyle? _paramLabelStyle;
        private GUIStyle? _highlightLineStyle;

        // 元数据解析正则
        private static readonly Regex NameRegex = new(@"@name\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex DescriptionRegex = new(@"@description\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex CategoryRegex = new(@"@category\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex ReturnsRegex = new(@"@returns\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex ParamRegex = new(
            @"@param\s+(\w+)\s*:\s*(\w+)(?:\s*=\s*(new\s*\[\]\s*\{[^}]*\}|new\s*\{[^}]*\}|""[^""]*""|[^\s""]+))?(?:\s*""([^""]*)"")?",
            RegexOptions.Compiled);

        [MenuItem(MenuPath)]
        public static void ShowWindow()
        {
            var window = GetWindow<ScriptDebuggerWindow>("UCMD Script Debugger");
            window.minSize = new Vector2(500, 500);
            window.Show();
        }

        private const string LastScriptPathKey = "UnityUse.ScriptDebugger.LastScriptPath";

        private void OnEnable()
        {
            // domain reload 后自动恢复上次打开的脚本
            var lastPath = EditorPrefs.GetString(LastScriptPathKey, "");
            if (!string.IsNullOrEmpty(lastPath) && File.Exists(lastPath))
            {
                try
                {
                    _scriptContent = File.ReadAllText(lastPath);
                    _currentFilePath = lastPath;
                    ParseScriptMetadata();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[UCMD Script Debugger] Failed to restore script after domain reload: {ex.Message}");
                    EditorPrefs.DeleteKey(LastScriptPathKey);
                }
            }
        }

        private void OnGUI()
        {
            InitializeStyles();

            EditorGUILayout.Space(5);

            // 工具栏（包含执行按钮）
            DrawToolbar();

            EditorGUILayout.Space(5);

            // 元数据区域（可折叠）
            DrawMetadataArea();

            EditorGUILayout.Space(5);

            // 参数输入区域（可折叠）
            if (_metadata != null && _metadata.parameters.Count > 0)
            {
                DrawParameterArea();
                EditorGUILayout.Space(5);
            }

            // 脚本编辑区
            DrawScriptArea();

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
                    wordWrap = false,
                    // 使用更亮的文字颜色，适配暗色背景
                    normal = { textColor = new Color(0.9f, 0.9f, 0.9f) }
                };
            }

            if (_resultStyleSuccess == null)
            {
                _resultStyleSuccess = new GUIStyle(EditorStyles.textArea)
                {
                    fontSize = 11,
                    // 更亮的绿色，暗色背景下更易读
                    normal = { textColor = new Color(0.4f, 0.9f, 0.4f) }
                };
            }

            if (_resultStyleError == null)
            {
                _resultStyleError = new GUIStyle(EditorStyles.textArea)
                {
                    fontSize = 11,
                    // 更亮的红色，暗色背景下更易读
                    normal = { textColor = new Color(1.0f, 0.45f, 0.45f) }
                };
            }

            if (_metadataStyle == null)
            {
                _metadataStyle = new GUIStyle(EditorStyles.helpBox)
                {
                    fontSize = 11,
                    padding = new RectOffset(10, 10, 5, 5),
                    // 元数据区域也使用更亮的颜色
                    normal = { textColor = new Color(0.85f, 0.85f, 0.85f) }
                };
            }

            if (_paramLabelStyle == null)
            {
                _paramLabelStyle = new GUIStyle(EditorStyles.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold
                };
            }

            if (_highlightLineStyle == null)
            {
                _highlightLineStyle = new GUIStyle()
                {
                    normal = { background = MakeHighlightTexture() }
                };
            }
        }

        private Texture2D MakeHighlightTexture()
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, new Color(0.3f, 0.6f, 0.3f, 0.4f));
            tex.Apply();
            return tex;
        }

        private void DrawMetadataArea()
        {
            _showMetadata = EditorGUILayout.Foldout(_showMetadata, "Script Info", true, EditorStyles.foldoutHeader);

            if (!_showMetadata) return;

            EditorGUILayout.BeginVertical(_metadataStyle);

            if (_metadata == null)
            {
                EditorGUILayout.LabelField("No metadata detected", EditorStyles.centeredGreyMiniLabel);
            }
            else
            {
                if (!string.IsNullOrEmpty(_metadata.name))
                    EditorGUILayout.LabelField($"Name: {_metadata.name}");

                if (!string.IsNullOrEmpty(_metadata.description))
                    EditorGUILayout.LabelField($"Description: {_metadata.description}");

                if (!string.IsNullOrEmpty(_metadata.category))
                    EditorGUILayout.LabelField($"Category: {_metadata.category}");

                if (!string.IsNullOrEmpty(_metadata.returns))
                    EditorGUILayout.LabelField($"Returns: {_metadata.returns}");

                if (_metadata.parameters.Count > 0)
                {
                    EditorGUILayout.Space(3);
                    EditorGUILayout.LabelField($"Parameters ({_metadata.parameters.Count}):", _paramLabelStyle);
                    foreach (var param in _metadata.parameters)
                    {
                        var desc = !string.IsNullOrEmpty(param.description) ? $" - {param.description}" : "";
                        var defaultVal = !string.IsNullOrEmpty(param.defaultValue) ? $" [default: {param.defaultValue}]" : "";
                        EditorGUILayout.LabelField($"  • {param.name}: {param.type}{defaultVal}{desc}");
                    }
                }
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawParameterArea()
        {
            _showParameters = EditorGUILayout.Foldout(_showParameters, $"Parameters ({_metadata!.parameters.Count})", true, EditorStyles.foldoutHeader);

            if (!_showParameters) return;

            EditorGUILayout.BeginVertical(_metadataStyle);

            foreach (var param in _metadata.parameters)
            {
                EditorGUILayout.BeginHorizontal();

                // 参数名和类型标签
                var label = $"{param.name} ({param.type})";
                EditorGUILayout.LabelField(label, GUILayout.Width(120));

                // 输入框
                if (!_paramValues.ContainsKey(param.name))
                {
                    _paramValues[param.name] = param.defaultValue ?? "";
                }

                // 根据类型显示不同的输入控件
                var value = _paramValues[param.name];

                if (param.type == "int")
                {
                    if (int.TryParse(value, out var intVal))
                    {
                        intVal = EditorGUILayout.IntField(intVal, GUILayout.ExpandWidth(true));
                        _paramValues[param.name] = intVal.ToString();
                    }
                    else
                    {
                        value = EditorGUILayout.TextField(value, GUILayout.ExpandWidth(true));
                        _paramValues[param.name] = value;
                    }
                }
                else if (param.type == "float")
                {
                    if (float.TryParse(value, out var floatVal))
                    {
                        floatVal = EditorGUILayout.FloatField(floatVal, GUILayout.ExpandWidth(true));
                        _paramValues[param.name] = floatVal.ToString();
                    }
                    else
                    {
                        value = EditorGUILayout.TextField(value, GUILayout.ExpandWidth(true));
                        _paramValues[param.name] = value;
                    }
                }
                else if (param.type == "bool")
                {
                    var boolVal = value == "true";
                    boolVal = EditorGUILayout.Toggle(boolVal, GUILayout.ExpandWidth(true));
                    _paramValues[param.name] = boolVal.ToString().ToLower();
                }
                else
                {
                    // string 和其他类型
                    value = EditorGUILayout.TextField(value, GUILayout.ExpandWidth(true));
                    _paramValues[param.name] = value;
                }

                EditorGUILayout.EndHorizontal();

                // 描述（如果有）
                if (!string.IsNullOrEmpty(param.description))
                {
                    EditorGUILayout.LabelField($"  {param.description}", EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            if (GUILayout.Button("New", EditorStyles.toolbarButton, GUILayout.Width(50)))
            {
                NewScript();
            }

            if (GUILayout.Button("Open", EditorStyles.toolbarButton, GUILayout.Width(55)))
            {
                OpenScript();
            }

            GUI.enabled = !string.IsNullOrEmpty(_currentFilePath);
            if (GUILayout.Button("Save", EditorStyles.toolbarButton, GUILayout.Width(55)))
            {
                SaveScript();
            }
            GUI.enabled = true;

            GUILayout.Space(20);

            // 执行按钮移到工具栏
            GUI.backgroundColor = new Color(0.4f, 0.8f, 0.4f);
            if (GUILayout.Button("▶ Run", EditorStyles.toolbarButton, GUILayout.Width(60)))
            {
                ExecuteScript();
            }
            GUI.backgroundColor = Color.white;

            if (GUILayout.Button("Run && Save", EditorStyles.toolbarButton, GUILayout.Width(85)))
            {
                ExecuteScript();
                if (!string.IsNullOrEmpty(_currentFilePath))
                {
                    SaveScript();
                }
            }

            GUILayout.Space(10);

            // 单步调试按钮
            if (!_isStepDebugging)
            {
                GUI.backgroundColor = new Color(0.4f, 0.6f, 0.9f);
                if (GUILayout.Button("▶▶ Debug", EditorStyles.toolbarButton, GUILayout.Width(80)))
                {
                    StartStepDebugging();
                }
                GUI.backgroundColor = Color.white;
            }
            else
            {
                GUI.backgroundColor = new Color(0.9f, 0.7f, 0.3f);
                if (GUILayout.Button("⏭ Step", EditorStyles.toolbarButton, GUILayout.Width(65)))
                {
                    StepNext();
                }
                GUI.backgroundColor = Color.white;

                // 运行到光标处
                GUI.backgroundColor = new Color(0.6f, 0.8f, 0.6f);
                if (GUILayout.Button("→| Line", EditorStyles.toolbarButton, GUILayout.Width(60)))
                {
                    RunToCursor();
                }
                GUI.backgroundColor = Color.white;

                // 行号输入框
                _runToLineInput = EditorGUILayout.TextField(_runToLineInput, EditorStyles.toolbarTextField, GUILayout.Width(40));

                if (GUILayout.Button("⏹ Stop", EditorStyles.toolbarButton, GUILayout.Width(60)))
                {
                    StopStepDebugging();
                }

                // 显示当前行
                EditorGUILayout.LabelField($"Ln {_currentDebugLine}", EditorStyles.miniLabel, GUILayout.Width(60));
            }

            if (GUILayout.Button("Clear Result", EditorStyles.toolbarButton, GUILayout.Width(90)))
            {
                _lastResult = "";
            }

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
            EditorGUILayout.LabelField("Script Code", EditorStyles.boldLabel);

            // 获取文本区域矩形
            Rect textAreaRect = EditorGUILayout.BeginVertical(EditorStyles.textArea, GUILayout.Height(200));

            // 绘制当前行高亮（在滚动视图之前，作为背景）
            if (_isStepDebugging && _currentDebugLine > 0)
            {
                DrawLineHighlight(textAreaRect);
            }

            _scriptScrollPosition = EditorGUILayout.BeginScrollView(_scriptScrollPosition, GUILayout.ExpandHeight(true));

            var newContent = EditorGUILayout.TextArea(_scriptContent, _scriptTextStyle, GUILayout.ExpandHeight(true));

            // 检测内容变化并更新元数据
            if (newContent != _scriptContent)
            {
                _scriptContent = newContent;
                ParseScriptMetadata();
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        /// <summary>
        /// 绘制当前行高亮
        /// </summary>
        private void DrawLineHighlight(Rect textAreaRect)
        {
            // 人工 ad-hoc 方式调整行高（可手动微调）：
            float yOffsetAdHoc = 0;
            
            // 计算实际行高（基于字体大小）
            float lineHeight = _scriptTextStyle?.lineHeight ?? EditorGUIUtility.singleLineHeight;
            if (lineHeight <= 0)
            {
                // 根据字体大小估算行高
                int fontSize = _scriptTextStyle?.fontSize ?? 12;
                lineHeight = fontSize + 2; // 字体大小 + 行间距
            }

            float scrollY = _scriptScrollPosition.y;

            // TextArea 的内边距
            float paddingTop = 2 + 4; // EditorStyles.textArea 默认顶部内边距 + 行高

            // 计算当前行在可视区域的位置
            float lineY = (_currentDebugLine - 1) * lineHeight - scrollY + textAreaRect.y + paddingTop + yOffsetAdHoc;

            // 只绘制在可视区域内的高亮
            if (lineY >= textAreaRect.y && lineY < textAreaRect.y + textAreaRect.height)
            {
                Rect highlightRect = new Rect(
                    textAreaRect.x,
                    lineY,
                    textAreaRect.width,
                    lineHeight);

                // 使用 EditorGUI.DrawRect 绘制半透明高亮
                EditorGUI.DrawRect(highlightRect, new Color(0.3f, 0.6f, 0.3f, 0.3f));

                // 在左侧绘制一个指示条
                Rect indicatorRect = new Rect(textAreaRect.x, lineY, 3, lineHeight);
                EditorGUI.DrawRect(indicatorRect, new Color(0.2f, 0.8f, 0.2f, 0.8f));
            }
        }

        private void DrawResultArea()
        {
            EditorGUILayout.LabelField("Execution Result", EditorStyles.boldLabel);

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
            _scriptContent = "// UCMD script\n\n";
            _currentFilePath = "";
            _lastResult = "";
            _metadata = null;
            _paramValues.Clear();
            EditorPrefs.DeleteKey(LastScriptPathKey);
        }

        private void OpenScript()
        {
            var defaultPath = GetDefaultScriptPath();

            var path = EditorUtility.OpenFilePanel("Open UCMD Script", defaultPath, "ucmd");

            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    _scriptContent = File.ReadAllText(path);
                    _currentFilePath = path;
                    _paramValues.Clear();

                    // 持久化路径，domain reload 后可恢复
                    EditorPrefs.SetString(LastScriptPathKey, path);

                    // 解析元数据
                    ParseScriptMetadata();

                    // 加载后立即验证
                    var validationResult = ValidateScript();
                    if (validationResult.IsValid)
                    {
                        var metaInfo = _metadata != null && !string.IsNullOrEmpty(_metadata.name)
                            ? $"\nName: {_metadata.name}"
                            : "";
                        _lastResult = $"Loaded script: {path}{metaInfo}\nValidation passed";
                        _lastSuccess = true;
                    }
                    else
                    {
                        _lastResult = $"Loaded script: {path}\nValidation failed:\n{validationResult.Error}";
                        _lastSuccess = false;
                        Debug.LogError($"[UCMD Script Debugger] Script validation failed:\n{validationResult.Error}");
                    }
                }
                catch (Exception ex)
                {
                    _lastResult = $"Load failed: {ex.Message}";
                    _lastSuccess = false;
                    Debug.LogError($"[UCMD Script Debugger] Load failed: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// 从外部加载脚本（供 AddonMenu 等调用）
        /// </summary>
        internal void LoadScriptFromPath(string path, string content)
        {
            _scriptContent = content;
            _currentFilePath = path;
            _paramValues.Clear();
            EditorPrefs.SetString(LastScriptPathKey, path);
            ParseScriptMetadata();

            var validationResult = ValidateScript();
            if (validationResult.IsValid)
            {
                var metaInfo = _metadata != null && !string.IsNullOrEmpty(_metadata.name)
                    ? $"\nName: {_metadata.name}"
                    : "";
                _lastResult = $"Loaded script: {path}{metaInfo}\nValidation passed";
                _lastSuccess = true;
            }
            else
            {
                _lastResult = $"Loaded script: {path}\nValidation failed:\n{validationResult.Error}";
                _lastSuccess = false;
            }

            Repaint();
        }

        /// <summary>
        /// 解析脚本元数据
        /// </summary>
        private void ParseScriptMetadata()
        {
            _metadata = new ScriptMetadata();

            if (string.IsNullOrWhiteSpace(_scriptContent)) return;

            var lines = _scriptContent.Split('\n');

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();

                // 只解析注释行中的元数据
                if (!line.StartsWith("//")) continue;

                var nameMatch = NameRegex.Match(line);
                if (nameMatch.Success)
                {
                    _metadata.name = nameMatch.Groups[1].Value.Trim();
                    continue;
                }

                var descMatch = DescriptionRegex.Match(line);
                if (descMatch.Success)
                {
                    _metadata.description = descMatch.Groups[1].Value.Trim();
                    continue;
                }

                var catMatch = CategoryRegex.Match(line);
                if (catMatch.Success)
                {
                    _metadata.category = catMatch.Groups[1].Value.Trim();
                    continue;
                }

                var retMatch = ReturnsRegex.Match(line);
                if (retMatch.Success)
                {
                    _metadata.returns = retMatch.Groups[1].Value.Trim();
                    continue;
                }

                var paramMatch = ParamRegex.Match(line);
                if (paramMatch.Success)
                {
                    var param = new ScriptParameter
                    {
                        name = paramMatch.Groups[1].Value,
                        type = paramMatch.Groups[2].Value,
                        defaultValue = paramMatch.Groups[3].Success ? paramMatch.Groups[3].Value.Trim('"') : "",
                        description = paramMatch.Groups[4].Success ? paramMatch.Groups[4].Value : ""
                    };
                    _metadata.parameters.Add(param);

                    // 初始化参数值
                    if (!_paramValues.ContainsKey(param.name))
                    {
                        _paramValues[param.name] = param.defaultValue;
                    }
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
                // 1-2. ANTLR 词法/语法分析（产出与旧解析器一致的 AST）
                var (program, parseErrors) = ScriptExecutor.Antlr.AntlrDriver.Parse(_scriptContent);
                if (parseErrors.Count > 0)
                {
                    var first = parseErrors[0];
                    return new ValidationResult
                    {
                        IsValid = false,
                        Error = $"Syntax error (Line {first.Line}, Col {first.Column}): {first.Message}"
                    };
                }

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(program!);

                return new ValidationResult { IsValid = true };
            }
            catch (ScriptSafetyException ex)
            {
                return new ValidationResult
                {
                    IsValid = false,
                    Error = $"Safety check (Line {ex.Line}, Col {ex.Column}): {ex.Message}"
                };
            }
            catch (Exception ex)
            {
                return new ValidationResult
                {
                    IsValid = false,
                    Error = $"Validation error: {ex.Message}"
                };
            }
        }

        private class ValidationResult
        {
            public bool IsValid;
            public string Error = null!;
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
                _lastResult = $"Saved: {_currentFilePath}";
                _lastSuccess = true;
            }
            catch (Exception ex)
            {
                _lastResult = $"Save failed: {ex.Message}";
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

            var path = EditorUtility.SaveFilePanel("Save UCMD Script", defaultPath, "NewScript", "ucmd");

            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    File.WriteAllText(path, _scriptContent);
                    _currentFilePath = path;
                    _lastResult = $"Saved: {path}";
                    _lastSuccess = true;
                }
                catch (Exception ex)
                {
                    _lastResult = $"Save failed: {ex.Message}";
                    _lastSuccess = false;
                }
            }
        }

        private static string GetDefaultScriptPath()
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null) return "";

            return Path.Combine(projectRoot, "UcmdScripts");
        }

        #endregion

        #region 单步调试

        /// <summary>
        /// 开始单步调试
        /// </summary>
        private void StartStepDebugging()
        {
            if (string.IsNullOrWhiteSpace(_scriptContent))
            {
                _lastResult = "Script is empty";
                _lastSuccess = false;
                return;
            }

            try
            {
                // 构建带参数的脚本
                var scriptToExecute = BuildScriptWithParameters();

                // 计算行号偏移（注入的行数）
                _debugLineOffset = CalculateLineOffset();

                // 创建单步执行器
                _stepExecutor = new SteppableExecutor();
                if (!_stepExecutor.Initialize(scriptToExecute))
                {
                    _lastResult = "Script initialization failed";
                    _lastSuccess = false;
                    return;
                }

                _isStepDebugging = true;
                _currentDebugLine = _stepExecutor.CurrentLine;
                _lastVariableSnapshot = null;

                // 显示即将执行的语句（不执行）
                ShowPendingState();

                _lastSuccess = true;
                Repaint();
            }
            catch (Exception ex)
            {
                _lastResult = $"Failed to start step debugging: {ex.Message}";
                _lastSuccess = false;
            }
        }

        /// <summary>
        /// 计算注入代码产生的行号偏移
        /// </summary>
        private int CalculateLineOffset()
        {
            if (_metadata == null || _metadata.parameters.Count == 0)
                return 0;

            // 注入的行数：
            // 1. "// === Injected Parameters ==="
            // 2. 每个参数一行 "var xxx = yyy;"
            // 3. "// === Script Body ==="
            return 2 + _metadata.parameters.Count;
        }

        /// <summary>
        /// 显示即将执行的状态（不执行）
        /// </summary>
        private void ShowPendingState()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("🎯 Step debugging ready");

            if (_stepExecutor != null && !_stepExecutor.IsComplete)
            {
                int displayLine = _stepExecutor.CurrentLine > _debugLineOffset
                    ? _stepExecutor.CurrentLine - _debugLineOffset
                    : _stepExecutor.CurrentLine;
                sb.AppendLine($"⏳ Next: {_stepExecutor.PendingStatementDescription} (line {displayLine})");
            }

            // 初始状态下没有变量
            sb.AppendLine();
            sb.AppendLine("═══ Variables ═══");
            sb.AppendLine("User variables: (none)");

            _lastResult = sb.ToString();
        }

        /// <summary>
        /// 执行下一步
        /// </summary>
        private void StepNext()
        {
            if (_stepExecutor == null || !_isStepDebugging)
                return;

            var result = _stepExecutor.Step();
            UpdateStepDebugState(result);

            _lastSuccess = !result.HasError;
            Repaint();
        }

        /// <summary>
        /// 运行到光标处
        /// </summary>
        private void RunToCursor()
        {
            if (_stepExecutor == null || !_isStepDebugging)
                return;

            int userTargetLine = GetCursorLineNumber();  // 用户输入的行号（用户脚本中的行号）
            if (userTargetLine <= 0)
            {
                _lastResult = "Invalid line number";
                _lastSuccess = false;
                Repaint();
                return;
            }

            // 将用户脚本行号转换为内部行号（加上注入代码的偏移）
            int internalTargetLine = userTargetLine + _debugLineOffset;

            // 计算当前显示行号（用于比较和显示）
            int currentDisplayLine = _stepExecutor.CurrentLine > _debugLineOffset
                ? _stepExecutor.CurrentLine - _debugLineOffset
                : _stepExecutor.CurrentLine;

            // 如果当前行就是目标行，不需要执行
            if (currentDisplayLine == userTargetLine)
            {
                _lastResult = $"Already at line {userTargetLine}";
                _lastSuccess = true;
                Repaint();
                return;
            }

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            int stepsExecuted = 0;
            StepResult? result = null;

            // 循环执行直到到达目标行或执行完成/出错
            while (!_stepExecutor.IsComplete)
            {
                result = _stepExecutor.Step();
                stepsExecuted++;

                if (result.HasError)
                    break;

                if (_stepExecutor.CurrentLine == internalTargetLine)
                    break;
            }

            // 如果没有执行任何步骤（IsComplete 已经为 true），创建一个空结果
            if (result == null)
            {
                result = new StepResult
                {
                    IsComplete = true,
                    CurrentLine = _stepExecutor?.CurrentLine ?? 0
                };
            }

            stopwatch.Stop();
            UpdateStepDebugState(result);

            // 在结果中添加运行到光标的统计信息
            if (!result!.HasError && _stepExecutor!.CurrentLine == internalTargetLine)
            {
                _lastResult = $"🎯 Ran to line {userTargetLine}\n" +
                              $"   {stepsExecuted} steps executed, {stopwatch.Elapsed.TotalMilliseconds:F2}ms elapsed\n\n" +
                              _lastResult;
            }
            else if (!result!.HasError && _stepExecutor!.IsComplete)
            {
                _lastResult = $"⚠️ Execution completed without reaching line {userTargetLine}\n" +
                              $"   {stepsExecuted} steps executed, {stopwatch.Elapsed.TotalMilliseconds:F2}ms elapsed\n\n" +
                              _lastResult;
            }

            _lastSuccess = !result.HasError;
            Repaint();
        }

        /// <summary>
        /// 获取目标行号（从用户输入解析）
        /// </summary>
        private int GetCursorLineNumber()
        {
            if (int.TryParse(_runToLineInput, out int line) && line > 0)
            {
                return line;
            }
            return 1;  // 默认第一行
        }

        /// <summary>
        /// 停止单步调试
        /// </summary>
        private void StopStepDebugging()
        {
            _isStepDebugging = false;
            _stepExecutor = null;
            _currentDebugLine = 0;
            _lastVariableSnapshot = null;
            _lastResult = "Step debugging stopped";
            _lastSuccess = true;
            Repaint();
        }

        /// <summary>
        /// 更新单步调试状态
        /// </summary>
        private void UpdateStepDebugState(StepResult result)
        {
            _lastVariableSnapshot = result.Variables;

            var sb = new System.Text.StringBuilder();

            // 计算用户脚本中的实际行号（减去注入代码的偏移）
            int displayLine = result.CurrentLine > _debugLineOffset ? result.CurrentLine - _debugLineOffset : result.CurrentLine;

            if (result.HasError)
            {
                // 错误时 CurrentLine 是发生错误的行
                _currentDebugLine = displayLine;
                sb.AppendLine($"❌ Error (line {displayLine}): {result.ErrorMessage}");
                _isStepDebugging = false;
            }
            else if (result.IsComplete)
            {
                // 完成时 CurrentLine 是最后执行的行
                _currentDebugLine = displayLine;
                sb.AppendLine("✅ Execution complete");
                sb.AppendLine($"   Last executed: {result.StatementDescription} (line {displayLine}, {result.ExecutionTimeMs:F2}ms)");
                _isStepDebugging = false;
            }
            else
            {
                // 未完成时 CurrentLine 是下一条即将执行的语句行号
                _currentDebugLine = displayLine;

                // 显示刚执行的语句
                sb.AppendLine($"✓ Executed: {result.StatementDescription} ({result.ExecutionTimeMs:F2}ms)");

                // 显示下一条即将执行的语句
                if (_stepExecutor != null && !_stepExecutor.IsComplete)
                {
                    int nextDisplayLine = _stepExecutor.CurrentLine > _debugLineOffset ? _stepExecutor.CurrentLine - _debugLineOffset : _stepExecutor.CurrentLine;
                    sb.AppendLine($"⏳ Next: {_stepExecutor.PendingStatementDescription} (line {nextDisplayLine})");
                }
            }

            // 添加变量信息
            sb.AppendLine();
            sb.AppendLine(FormatVariableSnapshot(result.Variables));

            _lastResult = sb.ToString();
        }

        /// <summary>
        /// 格式化变量快照
        /// </summary>
        private string FormatVariableSnapshot(VariableSnapshot snapshot)
        {
            if (snapshot == null) return "";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("═══ Variables ═══");

            // 用户变量
            if (snapshot.UserVariables.Count > 0)
            {
                sb.AppendLine("User variables:");
                foreach (var kvp in snapshot.UserVariables.OrderBy(x => x.Key))
                {
                    sb.AppendLine($"  {kvp.Key} = {FormatValue(kvp.Value)}");
                }
            }
            else
            {
                sb.AppendLine("User variables: (none)");
            }

            sb.AppendLine();

            // 显示部分内置变量（只显示常用的）
            var importantBuiltins = new[] { "transform", "gameObject", "Selection" };
            var displayedBuiltins = snapshot.BuiltinVariables
                .Where(x => importantBuiltins.Contains(x.Key) || x.Value != null)
                .OrderBy(x => x.Key)
                .Take(10);

            if (displayedBuiltins.Any())
            {
                sb.AppendLine("Built-ins:");
                foreach (var kvp in displayedBuiltins)
                {
                    sb.AppendLine($"  {kvp.Key} = {FormatValue(kvp.Value)}");
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// 格式化变量值
        /// </summary>
        private string FormatValue(object value)
        {
            if (value == null) return "null";

            // Unity 类型特殊处理
            if (value is UnityEngine.GameObject go)
                return $"GameObject(\"{go.name}\")";
            if (value is UnityEngine.Component comp)
                return $"{comp.GetType().Name}(\"{comp.gameObject.name}\")";
            if (value is UnityEngine.Vector3 v3)
                return $"Vector3({v3.x:F2}, {v3.y:F2}, {v3.z:F2})";
            if (value is UnityEngine.Vector2 v2)
                return $"Vector2({v2.x:F2}, {v2.y:F2})";

            // 字符串
            if (value is string s)
                return $"\"{s}\"";

            // 数值
            if (value is float f)
                return f.ToString("F2");

            // 其他
            return value.ToString();
        }

        #endregion

        #region 脚本执行

        private void ExecuteScript()
        {
            if (string.IsNullOrWhiteSpace(_scriptContent))
            {
                _lastResult = "Script is empty";
                _lastSuccess = false;
                Debug.LogWarning("[UCMD Script Debugger] Script content is empty");
                return;
            }

            try
            {
                // 构建带参数的脚本
                var scriptToExecute = BuildScriptWithParameters();

                // 保存到临时文件
                var tempPath = GetTempScriptPath();
                Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
                File.WriteAllText(tempPath, scriptToExecute);

                // 使用 script_path 调用
                var parametersJson = $"{{\"script_path\":\"{EscapeJsonString(tempPath)}\"}}";
                var result = ScriptCommands.ExecuteScript(parametersJson);

                if (result.success)
                {
                    _lastSuccess = true;
                    _lastResult = FormatSuccessResult(result);
                    Debug.Log($"[UCMD Script Debugger] Executed successfully ({result.data?.total_execution_time_ms:F2}ms)\n{_lastResult}");
                }
                else
                {
                    _lastSuccess = false;
                    // 统一使用 errors 字段
                    if (result.errors != null && result.errors.Count > 0)
                    {
                        _lastResult = FormatMultipleErrors(result.errors, result.line_offset);
                    }
                    else
                    {
                        _lastResult = "Unknown error";
                    }

                    // 即使执行失败，也显示 LLM 提示
                    if (result.llm_hints != null && result.llm_hints.Count > 0)
                    {
                        _lastResult += $"\n\n⚠️ LLM hints ({result.llm_hints.Count}):";
                        foreach (var hint in result.llm_hints)
                        {
                            _lastResult += $"\n  [{hint.code}] {hint.message}";
                            _lastResult += $"\n    → {hint.suggestion}";
                        }
                    }

                    // 使用 NoStacktrace 避免显示 LogError 本身的调用栈
                    Debug.LogFormat(LogType.Error, LogOption.NoStacktrace, null, "[UCMD Script Debugger] Execution failed ({0:F2}ms):\n{1}", result.data?.total_execution_time_ms ?? 0, _lastResult);
                }
            }
            catch (Exception ex)
            {
                _lastSuccess = false;
                _lastResult = $"Execution exception: {ex.Message}";
                Debug.LogError($"[UCMD Script Debugger] Execution exception: {ex.Message}");
            }
        }

        /// <summary>
        /// 获取临时脚本路径
        /// </summary>
        private static string GetTempScriptPath()
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null) return Path.Combine(Path.GetTempPath(), "ucmd_debug.ucmd");
            return Path.Combine(projectRoot, "Temp", "ucmd_debug.ucmd");
        }

        /// <summary>
        /// 构建带参数注入的脚本
        /// </summary>
        private string BuildScriptWithParameters()
        {
            if (_metadata == null || _metadata.parameters.Count == 0)
            {
                // 没有参数，直接返回原始脚本（不注入任何内容）
                return _scriptContent;
            }

            var sb = new System.Text.StringBuilder();

            // 在脚本开头注入参数变量
            sb.AppendLine("// === Injected Parameters ===");
            foreach (var param in _metadata.parameters)
            {
                if (_paramValues.TryGetValue(param.name, out var value))
                {
                    var literalValue = FormatValueForScript(value, param.type);
                    sb.AppendLine($"var {param.name} = {literalValue};");
                }
            }
            sb.AppendLine("// === Script Body ===");

            // 添加原始脚本（跳过元数据注释）
            var lines = _scriptContent.Split('\n');
            var inMetadata = true;
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (inMetadata && (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith("//")))
                {
                    // 跳过元数据注释
                    continue;
                }
                inMetadata = false;
                sb.AppendLine(line);
            }

            return sb.ToString();
        }

        /// <summary>
        /// 格式化值为脚本字面量
        /// </summary>
        private static string FormatValueForScript(string value, string type)
        {
            if (string.IsNullOrEmpty(value))
            {
                return type switch
                {
                    "int" => "0",
                    "float" => "0.0f",
                    "bool" => "false",
                    "Vector2" => "new Vector2(0, 0)",
                    "Vector3" => "new Vector3(0, 0, 0)",
                    _ => "\"\""
                };
            }

            return type switch
            {
                "int" => value,
                "float" => value.EndsWith("f") ? value : value + "f",
                "bool" => value.ToLower(),
                "Vector2" => ParseVectorToScript(value, 2),
                "Vector3" => ParseVectorToScript(value, 3),
                _ => $"\"{EscapeJsonString(value)}\""
            };
        }

        /// <summary>
        /// 将 {x:0, y:1, z:2} 或 new { x = 0, y = 1, z = 2 } 格式转换为 new Vector3(0, 1, 2)
        /// </summary>
        private static string ParseVectorToScript(string value, int dimensions)
        {
            value = value.Trim();

            // 处理 new { x = 0, y = 1, z = 2 } 格式
            if (value.StartsWith("new"))
            {
                value = value.Substring(3).Trim();
            }

            // 移除花括号
            value = value.TrimStart('{').TrimEnd('}');

            // 尝试解析 x, y, z 值
            float x = 0, y = 0, z = 0;
            var parts = value.Split(',');

            foreach (var part in parts)
            {
                var trimmedPart = part.Trim();

                // 支持两种格式: "x: 0" 或 "x = 0"
                string[] kv;
                if (trimmedPart.Contains('='))
                {
                    kv = trimmedPart.Split('=');
                }
                else if (trimmedPart.Contains(':'))
                {
                    kv = trimmedPart.Split(':');
                }
                else
                {
                    continue;
                }

                if (kv.Length == 2)
                {
                    var key = kv[0].Trim().ToLower();
                    var val = kv[1].Trim();
                    if (float.TryParse(val, out var num))
                    {
                        switch (key)
                        {
                            case "x": x = num; break;
                            case "y": y = num; break;
                            case "z": z = num; break;
                        }
                    }
                }
            }

            return dimensions switch
            {
                2 => $"new Vector2({x}f, {y}f)",
                _ => $"new Vector3({x}f, {y}f, {z}f)"
            };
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
            output.AppendLine($"Executed successfully ({result.data?.total_execution_time_ms:F2}ms)");

            // LLM 提示警告
            if (result.llm_hints != null && result.llm_hints.Count > 0)
            {
                output.AppendLine($"\n⚠️ LLM hints ({result.llm_hints.Count}):");
                foreach (var hint in result.llm_hints)
                {
                    output.AppendLine($"  [{hint.code}] {hint.message}");
                    output.AppendLine($"    → {hint.suggestion}");
                }
            }

            if (result.data?.objects != null && result.data.objects.Count > 0)
            {
                output.AppendLine($"\nCreated objects ({result.data.objects.Count}):");
                foreach (var obj in result.data.objects)
                {
                    output.AppendLine($"  - {obj.name} (path: {obj.path})");
                }
            }

            if (result.data?.output != null && result.data.output.Count > 0)
            {
                output.AppendLine($"\nOutput:");
                foreach (var line in result.data.output)
                {
                    output.AppendLine($"  {line}");
                }
            }

            if (result.data?.return_value != null)
            {
                output.AppendLine($"\nReturn value: {result.data.return_value}");
            }

            if (!string.IsNullOrEmpty(result.script_path))
            {
                output.AppendLine($"\nScript path: {result.script_path}");
            }

            return output.ToString();
        }

        private static string FormatMultipleErrors(List<ScriptCommands.ExecuteScriptError> errors, int lineOffset = 0)
        {
            var output = new System.Text.StringBuilder();
            output.AppendLine($"Found {errors.Count} error(s):\n");

            for (int i = 0; i < errors.Count; i++)
            {
                var error = errors[i];
                output.Append($"{i + 1}. {error.message}");

                // 映射行号回原始脚本
                int originalLine = error.line > 0 && lineOffset > 0 ? Math.Max(1, error.line - lineOffset) : error.line;

                if (originalLine > 0)
                {
                    output.Append($" (line {originalLine}");
                    if (error.column > 0)
                    {
                        output.Append($", column {error.column}");
                    }
                    output.Append(")");
                }

                output.AppendLine();

                // 显示代码上下文（如果行号偏移为0或错误行号小于等于偏移量，显示原始上下文）
                if (!string.IsNullOrEmpty(error.code))
                {
                    output.AppendLine();
                    // 如果有行号偏移，需要重新映射代码上下文中的行号
                    if (lineOffset > 0 && error.line > lineOffset)
                    {
                        output.AppendLine(RemapCodeContext(error.code!, lineOffset));
                    }
                    else
                    {
                        output.AppendLine(error.code);
                    }
                    output.AppendLine();
                }

                // 显示变量 dump（运行时错误时）
                if (!string.IsNullOrEmpty(error.variable_dump))
                {
                    output.AppendLine(error.variable_dump);
                    output.AppendLine();
                }
            }

            return output.ToString();
        }

        /// <summary>
        /// 重新映射代码上下文中的行号
        /// </summary>
        private static string RemapCodeContext(string codeContext, int lineOffset)
        {
            var lines = codeContext.Split('\n');
            var sb = new System.Text.StringBuilder();

            foreach (var line in lines)
            {
                // 匹配 "> 123 |" 或 "  123 |" 格式的行号
                var match = System.Text.RegularExpressions.Regex.Match(line, @"^(\s*)(>?\s*)(\d+)\s*\|");
                if (match.Success && int.TryParse(match.Groups[3].Value, out int lineNum))
                {
                    int newLineNum = Math.Max(1, lineNum - lineOffset);
                    var prefix = match.Groups[1].Value + match.Groups[2].Value;
                    var rest = line.Substring(match.Length);
                    sb.AppendLine($"{prefix}{newLineNum,3} |{rest}");
                }
                else
                {
                    sb.AppendLine(line);
                }
            }

            return sb.ToString().TrimEnd();
        }

        #endregion
    }
}
