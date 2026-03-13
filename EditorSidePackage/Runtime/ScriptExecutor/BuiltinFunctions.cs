using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityMcp.ScriptExecutor.Models;

namespace UnityMcp.ScriptExecutor
{
    /// <summary>
    /// 内置函数和变量注册
    /// </summary>
    public static class BuiltinFunctions
    {
        /// <summary>
        /// 注册所有预定义变量
        /// </summary>
        public static void RegisterVariables(ExecutionContext context)
        {
#if UNITY_EDITOR
            // 编辑器模式：获取当前选中物体
            var selectedObject = UnityEditor.Selection.activeGameObject;
            context.BuiltinVariables["Selection"] = new SelectionWrapper();
#else
            // 运行时模式：无选中物体
            GameObject selectedObject = null;
#endif

            // 预定义变量
            context.BuiltinVariables["transform"] = selectedObject?.transform;
            context.BuiltinVariables["gameObject"] = selectedObject;
            context.BuiltinVariables["Time"] = new TimeWrapper();
            context.BuiltinVariables["Debug"] = new DebugWrapper(context);
            context.BuiltinVariables["Input"] = new InputWrapper();
            context.BuiltinVariables["Physics"] = new PhysicsWrapper();

            // 常用静态值
            context.BuiltinVariables["Vector3"] = new Vector3Wrapper();
            context.BuiltinVariables["Vector2"] = new Vector2Wrapper();
            context.BuiltinVariables["Quaternion"] = new QuaternionWrapper();
            context.BuiltinVariables["Color"] = new ColorWrapper();

            // Unity 类型枚举
            context.BuiltinVariables["PrimitiveType"] = new PrimitiveTypeWrapper();
        }

        /// <summary>
        /// 调用全局方法
        /// </summary>
        public static object InvokeGlobalMethod(ExecutionContext context, string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "print":
                case "log":
                    if (args.Length > 0)
                    {
                        context.Result.output.Add(args[0]?.ToString() ?? "null");
                    }
                    return null;

                case "warn":
                case "logWarning":
                    if (args.Length > 0)
                    {
                        context.Result.output.Add($"[Warning] {args[0]}");
                    }
                    return null;

                case "error":
                case "logError":
                    if (args.Length > 0)
                    {
                        context.Result.output.Add($"[Error] {args[0]}");
                    }
                    return null;
            }

            return null;
        }

        /// <summary>
        /// 处理静态类型方法调用（如 GameObject.Find）
        /// </summary>
        public static object InvokeStaticMethod(string typeName, string methodName, object[] args, string typeArgument)
        {
            var type = ReflectionHelper.ResolveType(typeName);
            if (type == null) return null;

            // 特殊处理常用 Unity API
            switch (typeName)
            {
                case "GameObject":
                    return InvokeGameObjectStaticMethod(methodName, args, typeArgument);

                case "Object":
                case "UnityEngine.Object":
                    return InvokeObjectStaticMethod(methodName, args, typeArgument);
            }

            // 通用反射调用
            try
            {
                var method = FindBestMethod(type, methodName, args, typeArgument);
                if (method != null)
                {
                    return method.Invoke(null, args);
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[ScriptExecutor] InvokeStaticMethod failed: {typeName}.{methodName}: {e.Message}");
            }

            return null;
        }

        /// <summary>
        /// 按优先级顺序查找最佳匹配的方法
        /// </summary>
        private static MethodInfo FindBestMethod(Type type, string methodName, object[] args, string typeArgument)
        {
            var argCount = args?.Length ?? 0;
            var argTypes = args?.Select(a => a?.GetType()).ToArray() ?? Array.Empty<Type>();

            // 获取所有同名方法
            var candidates = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == methodName)
                .ToList();

            // 1. 精确匹配：参数数量和类型都完全匹配
            foreach (var method in candidates)
            {
                var parameters = method.GetParameters();
                if (parameters.Length != argCount) continue;

                bool exactMatch = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (argTypes[i] == null)
                    {
                        if (parameters[i].ParameterType.IsValueType)
                            exactMatch = false;
                    }
                    else if (parameters[i].ParameterType != argTypes[i])
                    {
                        exactMatch = false;
                    }
                }

                if (exactMatch)
                    return ProcessGenericMethod(method, typeArgument);
            }

            // 2. 可赋值匹配：参数类型可以赋值
            foreach (var method in candidates)
            {
                var parameters = method.GetParameters();
                if (parameters.Length != argCount) continue;

                bool assignable = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (argTypes[i] == null)
                    {
                        if (parameters[i].ParameterType.IsValueType &&
                            Nullable.GetUnderlyingType(parameters[i].ParameterType) == null)
                            assignable = false;
                    }
                    else if (!parameters[i].ParameterType.IsAssignableFrom(argTypes[i]))
                    {
                        assignable = false;
                    }
                }

                if (assignable)
                    return ProcessGenericMethod(method, typeArgument);
            }

            // 3. 可转换匹配：参数类型可以转换
            foreach (var method in candidates)
            {
                var parameters = method.GetParameters();
                if (parameters.Length != argCount) continue;

                bool convertible = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (argTypes[i] == null)
                    {
                        if (parameters[i].ParameterType.IsValueType &&
                            Nullable.GetUnderlyingType(parameters[i].ParameterType) == null)
                            convertible = false;
                    }
                    else if (!IsConvertibleTo(argTypes[i], parameters[i].ParameterType))
                    {
                        convertible = false;
                    }
                }

                if (convertible)
                {
                    // 转换参数
                    for (int i = 0; i < args.Length; i++)
                    {
                        args[i] = ReflectionHelper.ConvertValue(args[i], parameters[i].ParameterType);
                    }
                    return ProcessGenericMethod(method, typeArgument);
                }
            }

            // 4. 默认参数匹配：参数数量少于方法参数，但多余参数有默认值
            foreach (var method in candidates)
            {
                var parameters = method.GetParameters();
                if (parameters.Length < argCount) continue;

                // 检查多余参数是否都有默认值
                bool hasDefaults = true;
                for (int i = argCount; i < parameters.Length; i++)
                {
                    if (!parameters[i].HasDefaultValue)
                    {
                        hasDefaults = false;
                        break;
                    }
                }

                if (!hasDefaults) continue;

                // 检查已有参数是否匹配
                bool match = true;
                for (int i = 0; i < argCount; i++)
                {
                    if (argTypes[i] == null)
                    {
                        if (parameters[i].ParameterType.IsValueType &&
                            Nullable.GetUnderlyingType(parameters[i].ParameterType) == null)
                            match = false;
                    }
                    else if (!IsConvertibleTo(argTypes[i], parameters[i].ParameterType))
                    {
                        match = false;
                    }
                }

                if (match)
                {
                    // 扩展参数数组，填充默认值
                    var expandedArgs = new object[parameters.Length];
                    for (int i = 0; i < argCount; i++)
                    {
                        expandedArgs[i] = ReflectionHelper.ConvertValue(args[i], parameters[i].ParameterType);
                    }
                    for (int i = argCount; i < parameters.Length; i++)
                    {
                        expandedArgs[i] = parameters[i].DefaultValue;
                    }
                    args = expandedArgs;
                    return ProcessGenericMethod(method, typeArgument);
                }
            }

            return null;
        }

        /// <summary>
        /// 处理泛型方法
        /// </summary>
        private static MethodInfo ProcessGenericMethod(MethodInfo method, string typeArgument)
        {
            if (method.IsGenericMethodDefinition && !string.IsNullOrEmpty(typeArgument))
            {
                var genericType = ReflectionHelper.ResolveType(typeArgument);
                if (genericType != null)
                {
                    return method.MakeGenericMethod(genericType);
                }
            }
            return method;
        }

        /// <summary>
        /// 检查类型是否可转换
        /// </summary>
        private static bool IsConvertibleTo(Type sourceType, Type targetType)
        {
            if (targetType.IsAssignableFrom(sourceType))
                return true;

            // 数值类型互转
            if (IsNumericType(sourceType) && IsNumericType(targetType))
                return true;

            // 枚举转换
            if (targetType.IsEnum && (sourceType == typeof(int) || sourceType == typeof(string)))
                return true;

            return false;
        }

        /// <summary>
        /// 检查是否是数值类型
        /// </summary>
        private static bool IsNumericType(Type type)
        {
            return type == typeof(int) || type == typeof(long) || type == typeof(short) ||
                   type == typeof(byte) || type == typeof(float) || type == typeof(double) ||
                   type == typeof(decimal) || type == typeof(uint) || type == typeof(ulong) ||
                   type == typeof(ushort) || type == typeof(sbyte);
        }

        private static object InvokeGameObjectStaticMethod(string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "Find":
                    if (args.Length > 0 && args[0] is string name)
                    {
                        return GameObject.Find(name);
                    }
                    return null;

                case "CreatePrimitive":
                    if (args.Length > 0)
                    {
                        var primitiveType = ConvertToPrimitiveType(args[0]);
                        return GameObject.CreatePrimitive(primitiveType);
                    }
                    return null;

                case "FindGameObjectWithTag":
                    if (args.Length > 0 && args[0] is string tag)
                    {
                        return GameObject.FindGameObjectWithTag(tag);
                    }
                    return null;

                case "FindGameObjectsWithTag":
                    if (args.Length > 0 && args[0] is string tag2)
                    {
                        return GameObject.FindGameObjectsWithTag(tag2);
                    }
                    return null;
            }

            return null;
        }

        private static object InvokeObjectStaticMethod(string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "Destroy":
                    if (args.Length > 0 && args[0] is UnityEngine.Object obj)
                    {
                        UnityEngine.Object.Destroy(obj);
                    }
                    return null;

                case "DestroyImmediate":
                    // 安全起见不实现
                    return null;

                case "Instantiate":
                    if (args.Length > 0 && args[0] is UnityEngine.Object original)
                    {
                        return UnityEngine.Object.Instantiate(original);
                    }
                    return null;

                case "FindObjectsOfType":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var method = typeof(UnityEngine.Object).GetMethod("FindObjectsOfType",
                                BindingFlags.Public | BindingFlags.Static);
                            var genericMethod = method.MakeGenericMethod(type);
                            return genericMethod.Invoke(null, new object[] { false });
                        }
                    }
                    return null;

                case "FindObjectOfType":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var method = typeof(UnityEngine.Object).GetMethod("FindObjectOfType",
                                BindingFlags.Public | BindingFlags.Static);
                            var genericMethod = method.MakeGenericMethod(type);
                            return genericMethod.Invoke(null, new object[] { false });
                        }
                    }
                    return null;
            }

            return null;
        }

        private static PrimitiveType ConvertToPrimitiveType(object value)
        {
            if (value is PrimitiveType pt) return pt;
            if (value is int intVal) return (PrimitiveType)intVal;
            if (value is string strVal && Enum.TryParse<PrimitiveType>(strVal, out var result))
            {
                return result;
            }
            return PrimitiveType.Cube;
        }
    }

    #region Wrapper Classes

#if UNITY_EDITOR
    /// <summary>
    /// Selection 包装器（仅编辑器模式）
    /// </summary>
    public class SelectionWrapper
    {
        public GameObject activeGameObject => UnityEditor.Selection.activeGameObject;
        public GameObject[] gameObjects => UnityEditor.Selection.gameObjects;
        public UnityEngine.Object activeObject => UnityEditor.Selection.activeObject;

        public void SetActive(GameObject go)
        {
            UnityEditor.Selection.activeGameObject = go;
        }
    }
#endif

    /// <summary>
    /// Time 包装器
    /// </summary>
    public class TimeWrapper
    {
        public float time => UnityEngine.Time.time;
        public float deltaTime => UnityEngine.Time.deltaTime;
        public float fixedDeltaTime => UnityEngine.Time.fixedDeltaTime;
        public int frameCount => UnityEngine.Time.frameCount;
        public float timeScale
        {
            get => UnityEngine.Time.timeScale;
            set => UnityEngine.Time.timeScale = value;
        }
    }

    /// <summary>
    /// Debug 包装器
    /// </summary>
    public class DebugWrapper
    {
        private readonly ExecutionContext _context;

        public DebugWrapper(ExecutionContext context)
        {
            _context = context;
        }

        public void Log(object message)
        {
            _context.Result.output.Add(message?.ToString() ?? "null");
            UnityEngine.Debug.Log(message);
        }

        public void LogWarning(object message)
        {
            _context.Result.output.Add($"[Warning] {message}");
            UnityEngine.Debug.LogWarning(message);
        }

        public void LogError(object message)
        {
            _context.Result.output.Add($"[Error] {message}");
            UnityEngine.Debug.LogError(message);
        }
    }

    /// <summary>
    /// Input 包装器（只读）
    /// </summary>
    public class InputWrapper
    {
        public Vector3 mousePosition => UnityEngine.Input.mousePosition;
        public bool anyKey => UnityEngine.Input.anyKey;
        public bool anyKeyDown => UnityEngine.Input.anyKeyDown;

        public bool GetKey(string name) => UnityEngine.Input.GetKey(name);
        public bool GetKeyDown(string name) => UnityEngine.Input.GetKeyDown(name);
        public bool GetKeyUp(string name) => UnityEngine.Input.GetKeyUp(name);
        public bool GetMouseButton(int button) => UnityEngine.Input.GetMouseButton(button);
    }

    /// <summary>
    /// Physics 包装器
    /// </summary>
    public class PhysicsWrapper
    {
        public float gravity
        {
            get => UnityEngine.Physics.gravity.y;
            set => UnityEngine.Physics.gravity = new Vector3(0, value, 0);
        }

        // 常用方法可以在这里添加
    }

    /// <summary>
    /// Vector3 包装器（提供静态属性）
    /// </summary>
    public class Vector3Wrapper
    {
        public Vector3 zero => Vector3.zero;
        public Vector3 one => Vector3.one;
        public Vector3 up => Vector3.up;
        public Vector3 down => Vector3.down;
        public Vector3 left => Vector3.left;
        public Vector3 right => Vector3.right;
        public Vector3 forward => Vector3.forward;
        public Vector3 back => Vector3.back;

        public float Distance(Vector3 a, Vector3 b) => Vector3.Distance(a, b);
        public Vector3 Lerp(Vector3 a, Vector3 b, float t) => Vector3.Lerp(a, b, t);
        public Vector3 Normalize(Vector3 v) => Vector3.Normalize(v);
    }

    /// <summary>
    /// Vector2 包装器
    /// </summary>
    public class Vector2Wrapper
    {
        public Vector2 zero => Vector2.zero;
        public Vector2 one => Vector2.one;
        public Vector2 up => Vector2.up;
        public Vector2 down => Vector2.down;
        public Vector2 left => Vector2.left;
        public Vector2 right => Vector2.right;

        public float Distance(Vector2 a, Vector2 b) => Vector2.Distance(a, b);
    }

    /// <summary>
    /// Quaternion 包装器
    /// </summary>
    public class QuaternionWrapper
    {
        public Quaternion identity => Quaternion.identity;

        public Quaternion Euler(float x, float y, float z) => Quaternion.Euler(x, y, z);
        public Quaternion Euler(Vector3 euler) => Quaternion.Euler(euler);
        public Quaternion LookRotation(Vector3 forward) => Quaternion.LookRotation(forward);
        public Quaternion LookRotation(Vector3 forward, Vector3 up) => Quaternion.LookRotation(forward, up);
        public Quaternion Slerp(Quaternion a, Quaternion b, float t) => Quaternion.Slerp(a, b, t);
    }

    /// <summary>
    /// Color 包装器
    /// </summary>
    public class ColorWrapper
    {
        public Color white => Color.white;
        public Color black => Color.black;
        public Color red => Color.red;
        public Color green => Color.green;
        public Color blue => Color.blue;
        public Color yellow => Color.yellow;
        public Color cyan => Color.cyan;
        public Color magenta => Color.magenta;
        public Color gray => Color.gray;
        public Color clear => Color.clear;
    }

    /// <summary>
    /// PrimitiveType 包装器
    /// </summary>
    public class PrimitiveTypeWrapper
    {
        public int Sphere => (int)PrimitiveType.Sphere;
        public int Cube => (int)PrimitiveType.Cube;
        public int Plane => (int)PrimitiveType.Plane;
        public int Cylinder => (int)PrimitiveType.Cylinder;
        public int Capsule => (int)PrimitiveType.Capsule;
    }

    #endregion
}
