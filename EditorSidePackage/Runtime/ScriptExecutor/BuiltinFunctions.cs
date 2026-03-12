using System;
using System.Collections.Generic;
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
                var method = type.GetMethod(methodName,
                    BindingFlags.Public | BindingFlags.Static);
                if (method != null)
                {
                    if (method.IsGenericMethodDefinition && !string.IsNullOrEmpty(typeArgument))
                    {
                        var genericType = ReflectionHelper.ResolveType(typeArgument);
                        if (genericType != null)
                        {
                            method = method.MakeGenericMethod(genericType);
                        }
                    }
                    return method.Invoke(null, args);
                }
            }
            catch
            {
                // 忽略
            }

            return null;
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
