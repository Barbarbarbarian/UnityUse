using System.Linq;
using System.Reflection;
using UnityEngine;

namespace UnityUse.ScriptExecutor
{
    public static partial class BuiltinFunctions
    {
#if UNITY_EDITOR
        
        /// <summary>
        /// 处理 AssetDatabase 静态方法
        /// </summary>
        private static object InvokeAssetDatabaseMethod(string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "Refresh":
                    if (args.Length == 0)
                    {
                        UnityEditor.AssetDatabase.Refresh();
                        return null;
                    }

                    if (args.Length == 1 && args[0] is int importAssetOptions)
                    {
                        UnityEditor.AssetDatabase.Refresh((UnityEditor.ImportAssetOptions)importAssetOptions);
                        return null;
                    }

                    return null;

                case "LoadAssetAtPath":
                    if (args.Length >= 1 && args[0] is string path)
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument) ?? typeof(UnityEngine.Object);
                        return UnityEditor.AssetDatabase.LoadAssetAtPath(path, type);
                    }

                    return null;

                case "LoadMainAssetAtPath":
                    if (args.Length > 0 && args[0] is string mainPath)
                    {
                        return UnityEditor.AssetDatabase.LoadMainAssetAtPath(mainPath);
                    }

                    return null;

                case "LoadAllAssetsAtPath":
                    if (args.Length > 0 && args[0] is string allPath)
                    {
                        return UnityEditor.AssetDatabase.LoadAllAssetsAtPath(allPath);
                    }

                    return null;

                case "CreateAsset":
                    if (args.Length >= 2 && args[0] is UnityEngine.Object asset && args[1] is string assetPath)
                    {
                        UnityEditor.AssetDatabase.CreateAsset(asset, assetPath);
                        return null;
                    }

                    return null;

                case "DeleteAsset":
                    if (args.Length > 0 && args[0] is string deletePath)
                    {
                        return UnityEditor.AssetDatabase.DeleteAsset(deletePath);
                    }

                    return false;

                case "AssetPathToGUID":
                    if (args.Length > 0 && args[0] is string guidPath)
                    {
                        return UnityEditor.AssetDatabase.AssetPathToGUID(guidPath);
                    }

                    return null;

                case "GUIDToAssetPath":
                    if (args.Length > 0 && args[0] is string guid)
                    {
                        return UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                    }

                    return null;

                case "GetAssetPath":
                    if (args.Length > 0 && args[0] is UnityEngine.Object obj)
                    {
                        return UnityEditor.AssetDatabase.GetAssetPath(obj);
                    }

                    return null;

                case "FindAssets":
                    if (args.Length >= 1 && args[0] is string filter)
                    {
                        if (args.Length >= 2 && args[1] is string[] searchFolders)
                        {
                            return UnityEditor.AssetDatabase.FindAssets(filter, searchFolders);
                        }

                        return UnityEditor.AssetDatabase.FindAssets(filter);
                    }

                    return null;

                case "SaveAssets":
                    UnityEditor.AssetDatabase.SaveAssets();
                    return null;

                case "ImportAsset":
                    if (args.Length >= 1 && args[0] is string importPath)
                    {
                        var options = args.Length >= 2 && args[1] is int opt
                            ? (UnityEditor.ImportAssetOptions)opt
                            : UnityEditor.ImportAssetOptions.Default;
                        UnityEditor.AssetDatabase.ImportAsset(importPath, options);
                    }

                    return null;
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 处理 PrefabUtility 静态方法
        /// </summary>
        private static object InvokePrefabUtilityMethod(string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "InstantiatePrefab":
                    if (args.Length >= 1 && args[0] is UnityEngine.Object prefab)
                    {
                        return UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
                    }

                    return null;

                case "SaveAsPrefabAsset":
                    if (args.Length >= 1 && args[0] is GameObject saveGo && args[1] is string savePath)
                    {
                        return UnityEditor.PrefabUtility.SaveAsPrefabAsset(saveGo, savePath);
                    }

                    return null;

                case "SavePrefabAsset":
                    if (args.Length > 0 && args[0] is GameObject assetGo)
                    {
                        return UnityEditor.PrefabUtility.SavePrefabAsset(assetGo);
                    }

                    return null;

                case "ApplyPrefabInstance":
                    if (args.Length > 0 && args[0] is GameObject instanceGo)
                    {
                        UnityEditor.PrefabUtility.ApplyPrefabInstance(
                            instanceGo, UnityEditor.InteractionMode.UserAction);
                    }

                    return null;

                case "RevertPrefabInstance":
                    if (args.Length > 0 && args[0] is GameObject revertGo)
                    {
                        UnityEditor.PrefabUtility.RevertPrefabInstance(
                            revertGo, UnityEditor.InteractionMode.UserAction);
                    }

                    return null;

                case "GetPrefabAssetType":
                    if (args.Length > 0 && args[0] is UnityEngine.Object obj)
                    {
                        return UnityEditor.PrefabUtility.GetPrefabAssetType(obj).ToString();
                    }

                    return null;

                case "GetPrefabInstanceStatus":
                    if (args.Length > 0 && args[0] is UnityEngine.Object statusObj)
                    {
                        return UnityEditor.PrefabUtility.GetPrefabInstanceStatus(statusObj).ToString();
                    }

                    return null;

                case "GetCorrespondingObjectFromSource":
                    if (args.Length > 0)
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument) ?? typeof(UnityEngine.Object);
                        var method = typeof(UnityEditor.PrefabUtility)
                            .GetMethods(BindingFlags.Public | BindingFlags.Static)
                            .FirstOrDefault(m => m.Name == methodName && m.IsGenericMethodDefinition);
                        if (method != null)
                        {
                            return method.MakeGenericMethod(type).Invoke(null, args);
                        }
                    }

                    return null;

                case "GetOutermostPrefabInstanceRoot":
                    if (args.Length > 0 && args[0] is GameObject rootGo)
                    {
                        return UnityEditor.PrefabUtility.GetOutermostPrefabInstanceRoot(rootGo);
                    }

                    return null;

                case "IsPartOfPrefabInstance":
                    if (args.Length > 0 && args[0] is GameObject checkGo)
                    {
                        return UnityEditor.PrefabUtility.IsPartOfPrefabInstance(checkGo);
                    }

                    return null;
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 处理 EditorApplication 静态方法
        /// </summary>
        private static object InvokeEditorApplicationMethod(string methodName, object[] args)
        {
            switch (methodName)
            {
                case "LockReloadAssemblies":
                    UnityEditor.EditorApplication.LockReloadAssemblies();
                    return null;

                case "UnlockReloadAssemblies":
                    UnityEditor.EditorApplication.UnlockReloadAssemblies();
                    return null;

                case "QueuePlayerLoopUpdate":
                    UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                    return null;

                case "Beep":
                    UnityEditor.EditorApplication.Beep();
                    return null;

                case "Exit":
                    if (args.Length > 0 && args[0] is int exitCode)
                    {
                        UnityEditor.EditorApplication.Exit(exitCode);
                    }

                    return null;

                case "isPlaying":
                    return UnityEditor.EditorApplication.isPlaying;

                case "isPaused":
                    return UnityEditor.EditorApplication.isPaused;

                case "timeSinceStartup":
                    return UnityEditor.EditorApplication.timeSinceStartup;
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 处理 EditorUtility 静态方法
        /// </summary>
        private static object InvokeEditorUtilityMethod(string methodName, object[] args)
        {
            switch (methodName)
            {
                case "SetDirty":
                    if (args.Length > 0 && args[0] is UnityEngine.Object dirtyObj)
                    {
                        UnityEditor.EditorUtility.SetDirty(dirtyObj);
                    }

                    return null;

                case "IsDirty":
                    if (args.Length > 0 && args[0] is int instanceId)
                    {
                        return UnityEditor.EditorUtility.IsDirty(instanceId);
                    }

                    return false;

                case "SaveFilePanel":
                    if (args.Length >= 3 && args[0] is string title && args[1] is string directory &&
                        args[2] is string defaultName && args[3] is string extension)
                    {
                        return UnityEditor.EditorUtility.SaveFilePanel(title, directory, defaultName, extension);
                    }

                    return null;

                case "OpenFilePanel":
                    if (args.Length >= 3 && args[0] is string openTitle && args[1] is string openDirectory &&
                        args[2] is string openExtension)
                    {
                        return UnityEditor.EditorUtility.OpenFilePanel(openTitle, openDirectory, openExtension);
                    }

                    return null;

                case "OpenFolderPanel":
                    if (args.Length >= 2 && args[0] is string folderTitle && args[1] is string folderDirectory)
                    {
                        return UnityEditor.EditorUtility.OpenFolderPanel(folderTitle, folderDirectory, "");
                    }

                    return null;

                case "DisplayDialog":
                    if (args.Length >= 3 && args[0] is string dialogTitle && args[1] is string message &&
                        args[2] is string ok)
                    {
                        string cancel = args.Length >= 4 ? args[3] as string : "";
                        return UnityEditor.EditorUtility.DisplayDialog(dialogTitle, message, ok, cancel);
                    }

                    return false;

                case "FocusProjectWindow":
                    UnityEditor.EditorUtility.FocusProjectWindow();
                    return null;

                case "SetSelectedRenderState":
                    if (args.Length >= 2 && args[0] is Renderer renderer)
                    {
                        var renderState = args[1] is int stateInt
                            ? (UnityEditor.EditorSelectedRenderState)stateInt
                            : UnityEditor.EditorSelectedRenderState.Wireframe;
                        UnityEditor.EditorUtility.SetSelectedRenderState(renderer, renderState);
                    }

                    return null;
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 处理 Selection 静态方法
        /// </summary>
        private static object InvokeSelectionMethod(string methodName, object[] args)
        {
            switch (methodName)
            {
                case "get_activeGameObject":
                    return UnityEditor.Selection.activeGameObject;

                case "set_activeGameObject":
                    if (args.Length > 0)
                    {
                        UnityEditor.Selection.activeGameObject = args[0] as GameObject;
                    }

                    return null;

                case "get_activeObject":
                    return UnityEditor.Selection.activeObject;

                case "get_gameObjects":
                    return UnityEditor.Selection.gameObjects;

                case "get_objects":
                    return UnityEditor.Selection.objects;

                case "get_activeTransform":
                    return UnityEditor.Selection.activeTransform;

                case "get_selectionChanged":
                    // 返回事件，但不允许直接设置
                    return null;
            }

            return MethodNotHandled;
        }
#endif
    }
}