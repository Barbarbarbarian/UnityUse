#nullable enable
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityUse.Runtime.Models;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// Prefab 实例信息填充工具（Editor only）。
    /// 利用 UnityEditor.PrefabUtility 检测场景物体是否为 prefab 实例、嵌套、variant、override。
    /// Runtime（独立构建 Player）无对应 API，由调用方负责条件调用。
    /// </summary>
    internal static class PrefabInfoHelper
    {
        /// <summary>
        /// 填充 GameObjectInfo 的 prefab 基础字段（is_prefab_instance / asset_path / type / status / nearest+outermost root）。
        /// includeOverrides=true 时同时填充 override 摘要与详情。
        /// </summary>
        public static void FillPrefabInfo(GameObjectInfo info, GameObject go, bool includeOverrides)
        {
            if (go == null || info == null) return;

            // 非 prefab 实例：所有字段保持默认空值（ShouldSerialize 自动跳过）
            if (!PrefabUtility.IsPartOfPrefabInstance(go))
            {
                info.is_prefab_instance = false;
                return;
            }

            info.is_prefab_instance = true;

            // 实例状态
            var status = PrefabUtility.GetPrefabInstanceStatus(go);
            info.prefab_instance_status = status.ToString();

            // 最近/最外层实例根的场景路径（用于嵌套判断）
            var nearestRoot = PrefabUtility.GetNearestPrefabInstanceRoot(go);
            var outermostRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            info.nearest_prefab_instance_root = nearestRoot != null ? ScenePathUtil.GetPath(nearestRoot) : null;
            info.outermost_prefab_instance_root = outermostRoot != null ? ScenePathUtil.GetPath(outermostRoot) : null;

            // 源 Prefab 资产信息（基于最近实例根的源）
            var assetPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
            info.prefab_asset_path = string.IsNullOrEmpty(assetPath) ? null : assetPath;

            // 资产类型：Regular/Variant/Model/MissingAsset
            // 取最近实例根对应的源 prefab asset 来判定（避免内层物体本身类型为 NotAPrefab）
            if (nearestRoot != null)
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(nearestRoot);
                if (source != null)
                {
                    info.prefab_asset_type = PrefabUtility.GetPrefabAssetType(source).ToString();
                }
            }
            if (string.IsNullOrEmpty(info.prefab_asset_type))
            {
                // 回退：若拿不到 source，用 assetPath 加载主资产判断
                if (!string.IsNullOrEmpty(assetPath))
                {
                    var asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
                    if (asset != null)
                    {
                        info.prefab_asset_type = PrefabUtility.GetPrefabAssetType(asset).ToString();
                    }
                }
            }

            if (!includeOverrides)
            {
                // 即使不展开 override 详情，也基于 outermost root 计算 has_overrides 摘要（与详情路径一致）。
                if (outermostRoot != null)
                {
                    FillOverrides(info, outermostRoot, detail: false);
                }
                return;
            }

            // Override 总是基于【最外层实例根】计算：Unity 的 PrefabUtility.GetObjectOverrides /
            // GetAddedComponents / GetRemovedComponents / GetAddedGameObjects 内部强制走
            // GetOutermostPrefabInstanceRoot，没有公开 API 能查"嵌套实例相对其直接源"的 override。
            // 因此对嵌套实例（如 CameraSetup 嵌套于 MainSceneObj）查询时，返回的是外层实例的 override。
            // override_scope_root 字段会标明归属，CLI 据此向用户说明。
            if (outermostRoot == null) return;

            FillOverrides(info, outermostRoot, detail: true);
        }

        /// <summary>
        /// 收集 prefab 实例根的 override 摘要与详情，填入 info。
        /// 基于 outermost instance root（Unity API 强制行为，详见方法注释），记录 override_scope_root 以标明归属。
        /// CLI 通过比较 override_scope_root 与 nearest_prefab_instance_root 判断是否为嵌套查询并提示用户。
        /// detail=false 时只填摘要计数与 has_overrides，不展开详情列表。
        /// </summary>
        private static void FillOverrides(GameObjectInfo info, GameObject outermostRoot, bool detail)
        {
            // 标明 override 归属的最外层实例根（始终等于 outermost_prefab_instance_root）。
            info.override_scope_root = ScenePathUtil.GetPath(outermostRoot);

            // 属性级 override
            var objOverrides = PrefabUtility.GetObjectOverrides(outermostRoot);
            // 新增组件
            var addedComps = PrefabUtility.GetAddedComponents(outermostRoot);
            // 删除组件
            var removedComps = PrefabUtility.GetRemovedComponents(outermostRoot);
            // 新增子物体
            var addedGos = PrefabUtility.GetAddedGameObjects(outermostRoot);

            info.object_override_count = objOverrides?.Count ?? 0;
            info.added_component_count = addedComps?.Count ?? 0;
            info.removed_component_count = removedComps?.Count ?? 0;
            info.added_gameobject_count = addedGos?.Count ?? 0;
            info.removed_gameobject_count = 0; // Unity 未提供 GetRemovedGameObjects 公开 API，置 0

            info.has_overrides = info.object_override_count > 0
                || info.added_component_count > 0
                || info.removed_component_count > 0
                || info.added_gameobject_count > 0;

            // 详情列表（仅 detail=true 时填充）
            if (detail && objOverrides != null && objOverrides.Count > 0)
            {
                info.prefab_overrides = new List<PrefabOverrideDetail>(objOverrides.Count);
                foreach (var ov in objOverrides)
                {
                    // ObjectOverride 公共结构体只暴露 instanceObject（被修改的物体/组件），
                    // 不直接暴露 propertyPath（属性路径需通过 SerializedObject 遍历，开销大且路径细碎，
                    // 这里记录被修改对象所在 GameObject 的场景路径 + 类型名）
                    var io = ov.instanceObject;
                    var ownerGo = io as GameObject ?? (io is Component c ? c.gameObject : null);
                    var typeName = io != null ? io.GetType().Name : "Unknown";
                    info.prefab_overrides.Add(new PrefabOverrideDetail
                    {
                        path = ownerGo != null ? $"{ScenePathUtil.GetPath(ownerGo)} ({typeName})" : typeName,
                        type = "modified"
                    });
                }
            }

            if (detail && addedComps != null && addedComps.Count > 0)
            {
                info.prefab_added_components = new List<PrefabAddedComponent>(addedComps.Count);
                foreach (var ac in addedComps)
                {
                    var comp = ac.instanceComponent;
                    info.prefab_added_components.Add(new PrefabAddedComponent
                    {
                        path = comp != null ? ScenePathUtil.GetPath(comp.gameObject) : "",
                        type = comp != null ? comp.GetType().Name : "Unknown"
                    });
                }
            }

            if (detail && removedComps != null && removedComps.Count > 0)
            {
                info.prefab_removed_components = new List<PrefabRemovedComponent>(removedComps.Count);
                foreach (var rc in removedComps)
                {
                    // RemovedComponent: containingInstanceGameObject = 实例上原组件所属物体, assetComponent = 源 prefab 上仍存在的组件
                    var owner = rc.containingInstanceGameObject;
                    var srcComp = rc.assetComponent;
                    info.prefab_removed_components.Add(new PrefabRemovedComponent
                    {
                        path = owner != null ? ScenePathUtil.GetPath(owner) : "",
                        type = srcComp != null ? srcComp.GetType().Name : "Unknown"
                    });
                }
            }

            if (detail && addedGos != null && addedGos.Count > 0)
            {
                info.prefab_added_gameobjects = new List<PrefabAddedGameObject>(addedGos.Count);
                foreach (var ag in addedGos)
                {
                    var addedGo = ag.instanceGameObject;
                    info.prefab_added_gameobjects.Add(new PrefabAddedGameObject
                    {
                        path = addedGo != null ? ScenePathUtil.GetPath(addedGo) : "",
                        name = addedGo != null ? addedGo.name : "Unknown"
                    });
                }
            }
        }
    }
}
