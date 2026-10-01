using System;
using System.Collections.Generic;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse
{
    /// <summary>
    /// UCMD 脚本绑定的 MonoBehaviour 基类。
    /// 将 UCMD 脚本中的函数（Start、Update 等）映射到 Unity 生命周期事件。
    /// 脚本来源由子类通过 <see cref="LoadScript"/> 提供。
    /// </summary>
    public abstract class UcmdBehaviour : MonoBehaviour
    {
        #region Serialized Fields

        [SerializeField] protected bool _callAwake = true;
        [SerializeField] protected bool _callStart = true;
        [SerializeField] protected bool _callOnEnable;
        [SerializeField] protected bool _callOnDisable;
        [SerializeField] protected bool _callOnDestroy;
        [SerializeField] protected bool _callUpdate;

        // 参数覆盖值的序列化形态(2026-10):工作副本是 _overrideValues 字典,但它是
        // [NonSerialized]——域重载/进 Play(默认 Reload Domain On)即清零,Inspector 里
        // 改的参数从未真正跨过一次重载。键/JSON 值平行数组随组件序列化存活,
        // InitializeExecutor 重建工作字典。
        [SerializeField] private string[] _overrideKeys = Array.Empty<string>();
        [SerializeField] private string[] _overrideValueJson = Array.Empty<string>();

        #endregion

        #region Non-Serialized State

        [NonSerialized] protected LifecycleExecutor _executor;
        [NonSerialized] protected Dictionary<string, ScriptParameterHelper.ParamInfo> _paramInfo;
        [NonSerialized] protected Dictionary<string, object> _overrideValues;
        [NonSerialized] protected bool _initializationAttempted;
        [NonSerialized] protected string _lastError;

        #endregion

        #region Abstract / Virtual

        /// <summary>
        /// 子类实现：返回脚本内容。返回 null 表示加载失败。
        /// </summary>
        protected abstract string LoadScript();

        /// <summary>
        /// 子类可选重写：脚本内容变化时通知（用于 Inspector 热重载）
        /// </summary>
        protected virtual void OnScriptReloaded() { }

        #endregion

        #region Public API

        /// <summary>
        /// 最近一次错误信息
        /// </summary>
        public string LastError => _lastError;

        /// <summary>
        /// 列出已注册的函数名
        /// </summary>
        public string[] GetFunctionNames()
        {
            return _executor?.GetFunctionNames() ?? Array.Empty<string>();
        }

        /// <summary>
        /// 列出全局 scope 中的变量名
        /// </summary>
        public string[] GetVariableNames()
        {
            return _executor?.GetVariableNames() ?? Array.Empty<string>();
        }

        /// <summary>
        /// 获取变量值
        /// </summary>
        public object GetVariable(string name)
        {
            return _executor?.GetVariable(name);
        }

        /// <summary>
        /// 设置变量值
        /// </summary>
        public void SetVariable(string name, object value)
        {
            _executor?.SetVariable(name, value);
        }

        /// <summary>
        /// 热重载：用新脚本重新初始化
        /// </summary>
        /// <param name="preserveVariables">是否保留同名变量的值</param>
        public void Reload(bool preserveVariables = false)
        {
            Dictionary<string, object> savedVars = null;

            if (preserveVariables && _executor != null && _executor.IsInitialized)
            {
                savedVars = new Dictionary<string, object>();
                foreach (var name in _executor.GetVariableNames())
                {
                    savedVars[name] = _executor.GetVariable(name);
                }
            }

            InitializeExecutor();

            if (preserveVariables && savedVars != null && _executor != null && _executor.IsInitialized)
            {
                foreach (var kvp in savedVars)
                {
                    _executor.SetVariable(kvp.Key, kvp.Value);
                }
            }

            OnScriptReloaded();
        }

        /// <summary>
        /// 获取参数元数据（供 Inspector 使用）
        /// </summary>
        public Dictionary<string, ScriptParameterHelper.ParamInfo> GetParamInfo()
        {
            return _paramInfo;
        }

        /// <summary>
        /// 设置参数覆盖值（供 Inspector 使用，下次 Reload 时生效——值随组件序列化存活,跨域重载不丢）
        /// </summary>
        public void SetOverrideValue(string name, object value)
        {
            if (_overrideValues == null)
                _overrideValues = new Dictionary<string, object>();
            _overrideValues[name] = value;
            SyncOverrideArrays();
        }

        /// <summary>
        /// 获取参数覆盖值
        /// </summary>
        public Dictionary<string, object> GetOverrideValues()
        {
            return _overrideValues;
        }

        /// <summary>把工作字典同步进序列化数组([SerializeField] 不能直接持字典)。</summary>
        private void SyncOverrideArrays()
        {
            if (_overrideValues == null || _overrideValues.Count == 0)
            {
                _overrideKeys = Array.Empty<string>();
                _overrideValueJson = Array.Empty<string>();
                return;
            }
            _overrideKeys = new string[_overrideValues.Count];
            _overrideValueJson = new string[_overrideValues.Count];
            var i = 0;
            foreach (var kvp in _overrideValues)
            {
                _overrideKeys[i] = kvp.Key;
                _overrideValueJson[i] = Newtonsoft.Json.JsonConvert.SerializeObject(kvp.Value);
                i++;
            }
        }

        /// <summary>域重载后从序列化数组重建工作字典(JSON 值还原为基元/字典/列表,ValueToLiteral 全形态可吃)。</summary>
        private Dictionary<string, object> RestoreOverrideValues()
        {
            if (_overrideKeys == null || _overrideKeys.Length == 0) return new Dictionary<string, object>();
            var dict = new Dictionary<string, object>(_overrideKeys.Length);
            for (var i = 0; i < _overrideKeys.Length && i < _overrideValueJson.Length; i++)
            {
                if (string.IsNullOrEmpty(_overrideKeys[i])) continue;
                try
                {
                    var token = Newtonsoft.Json.Linq.JToken.Parse(_overrideValueJson[i]);
                    dict[_overrideKeys[i]] = token.Type switch
                    {
                        Newtonsoft.Json.Linq.JTokenType.Object => token.ToObject<Dictionary<string, object>>() ?? new object(),
                        Newtonsoft.Json.Linq.JTokenType.Array => (object)(token.ToObject<List<object>>() ?? new List<object>()),
                        _ => ((Newtonsoft.Json.Linq.JValue)token).Value ?? new object(),
                    };
                }
                catch
                {
                    // 单个值还原失败:跳过该参数(脚本默认值兜底),不丢整表
                    Debug.LogWarning($"[UcmdBehaviour] failed to restore parameter override '{_overrideKeys[i]}' on '{GetGameObjectPath()}'");
                }
            }
            return dict;
        }

        /// <summary>
        /// 执行器是否已初始化
        /// </summary>
        public bool IsInitialized => _executor != null && _executor.IsInitialized;

        #endregion

        #region Unity Lifecycle

        protected virtual void Awake()
        {
            InitializeExecutor();
            TryCall("Awake");
        }

        protected virtual void Start()
        {
            EnsureInitialized();
            TryCall("Start");
        }

        protected virtual void OnEnable()
        {
            EnsureInitialized();
            TryCall("OnEnable");
        }

        protected virtual void OnDisable()
        {
            // allowInit:false——销毁路径不触发完整初始化(parse+safety+顶层执行):
            // disabled 组件从未 Enable,重载后直接销毁时不应在析构时刻执行顶层副作用
            TryCall("OnDisable", allowInit: false);
        }

        protected virtual void OnDestroy()
        {
            TryCall("OnDestroy", allowInit: false);
        }

        protected virtual void Update()
        {
            TryCall("Update");
        }

        #endregion

        #region Internal

        /// <summary>
        /// 初始化执行器
        /// </summary>
        protected void InitializeExecutor()
        {
            _initializationAttempted = true;

            // 域重载后工作字典为空:从序列化数组恢复 Inspector 设置的覆盖值
            if (_overrideValues == null || _overrideValues.Count == 0)
                _overrideValues = RestoreOverrideValues();

            try
            {
                var script = LoadScript();
                if (script == null)
                {
                    _lastError = "LoadScript() returned null";
                    Debug.LogError($"[UcmdBehaviour] {_lastError} on '{GetGameObjectPath()}'");
                    return;
                }

                // 解析 @param 元数据
                _paramInfo = ScriptParameterHelper.ParseParamMetadata(script);

                // 注入参数
                var injected = ScriptParameterHelper.InjectParameters(script, _overrideValues ?? new Dictionary<string, object>());

                // 创建并初始化 executor
                _executor = new LifecycleExecutor();
                _executor.ParamInfo = _paramInfo;

                // 使用自身 gameObject 路径作为 contextObjectPath
                var contextPath = GetGameObjectPath();
                var error = _executor.Initialize(injected.Script, contextPath);

                if (error != null)
                {
                    _lastError = error;
                    Debug.LogError($"[UcmdBehaviour] Initialization failed on '{contextPath}':\n{error}");
                }
                else
                {
                    _lastError = null;
                    // BuiltinFunctions.RegisterVariables 用 Selection 覆盖了 SetupContextObject 的值，
                    // 此处强制绑定到自身 GameObject
                    _executor.SetContextObject(gameObject);
                }
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                Debug.LogError($"[UcmdBehaviour] Exception during initialization on '{GetGameObjectPath()}': {ex.Message}");
            }
        }

        /// <summary>
        /// 确保执行器已初始化（用于 domain reload 后的延迟初始化）
        /// </summary>
        protected void EnsureInitialized()
        {
            if (_executor == null || !_executor.IsInitialized)
            {
                if (!_initializationAttempted)
                {
                    InitializeExecutor();
                }
            }
        }

        /// <summary>测试用：主动触发初始化（验证覆盖值从序列化数组重建等）。</summary>
        public void InitializeExecutorForTest() => InitializeExecutor();

        /// <summary>
        /// 尝试调用脚本中的函数（allowInit: 未初始化时是否触发完整初始化——
        /// 仅"主动生命周期"(Awake/Start/OnEnable/Update)允许,析构路径不允许）
        /// </summary>
        protected void TryCall(string functionName, bool allowInit = true)
        {
            // 检查是否启用对应的生命周期调用
            if (!ShouldCall(functionName)) return;

            // 确保已初始化
            if (_executor == null || !_executor.IsInitialized)
            {
                if (!_initializationAttempted && allowInit)
                {
                    InitializeExecutor();
                }
                if (_executor == null || !_executor.IsInitialized) return;
            }

            if (!_executor.HasFunction(functionName)) return;

            // 同函数失败退避：CallFunction 内部捕获一切异常（executor.LastError 记录并自行
            // LogError），Update 类逐帧事件失败后不再每帧重试刷屏；窗口过后重试一次。
            if (_lastFailedFunction == functionName &&
                Time.realtimeSinceStartup - _lastFailureRealtime < FailureBackoffSec)
                return;

            _executor.CallFunction(functionName);
            if (_executor.LastError != null)
            {
                _lastFailedFunction = functionName;
                _lastFailureRealtime = Time.realtimeSinceStartup;
                _lastError = _executor.LastError;
            }
            else
            {
                _lastFailedFunction = null;
                _lastError = null;
            }
        }

        private const float FailureBackoffSec = 5f;
        private string _lastFailedFunction;
        private float _lastFailureRealtime = -FailureBackoffSec;

        private bool ShouldCall(string functionName)
        {
            return functionName switch
            {
                "Awake" => _callAwake,
                "Start" => _callStart,
                "OnEnable" => _callOnEnable,
                "OnDisable" => _callOnDisable,
                "OnDestroy" => _callOnDestroy,
                "Update" => _callUpdate,
                _ => true
            };
        }

        private string GetGameObjectPath()
        {
            if (gameObject == null) return "<destroyed>";
            var path = gameObject.name;
            var parent = gameObject.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }
            return path;
        }

        #endregion
    }
}
