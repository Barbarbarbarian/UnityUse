#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UnityUse.Runtime.TestFixtures
{
    /// <summary>
    /// 最小可拖拽 UI（演练场靶标）：验证拖拽链路时让物体可见地跟随。
    /// OnDrag 按屏幕 delta 平移自身（折算 Canvas scaleFactor）；OnBeginDrag 置顶
    /// （SetAsLastSibling——被拖物体压在其他格子下面会"看起来消失"）；DropCount /
    /// WorldSpawns 供 get_object 断言。
    /// 运动由本组件（代表被测游戏逻辑）产生——UIS 后端只喂输入/事件，与真实游戏同构。
    ///
    /// 拖出 UI（指针射线不再命中自身以外的 UI）→ 隐藏 Slot 自身（现实语义：物品离开
    /// 背包），在指针地表位置生成同色 Sphere 并跟随指针，松手落位；Slot 保持隐藏，
    /// 下次拖拽开始时恢复。Shader 兼容链 URP Lit → Standard → Sprites/Default。
    /// </summary>
    public class UIDragDrop : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        /// <summary>完成的拖放次数（get_object 属性断言用）。</summary>
        public int DropCount;

        /// <summary>拖出 UI 生成世界物体的次数（get_object 属性断言用）。</summary>
        public int WorldSpawns;

        private RectTransform? _rt;
        private CanvasGroup? _group;
        private Canvas? _canvas;
        private GameObject? _spawned;
        private int _spawnCounter;
        private bool _exitedToWorld;

        // 惰性初始化：编辑模式（无 [ExecuteAlways]）下 AddComponent 不触发 Awake，
        // 缓存依赖 Awake 会让 headless 单测与狗食拿到 null
        private void EnsureRefs()
        {
            if (_rt == null)
            {
                _rt = (RectTransform)transform;
                _group = GetComponent<CanvasGroup>();
                _canvas = GetComponentInParent<Canvas>();
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            EnsureRefs();
            transform.SetAsLastSibling();
            RestoreVisual();                      // 上一次拖出后的隐藏态在此恢复
            if (_group != null) _group.alpha = 0.6f;
            _spawned = null;                      // 新的一次拖拽重新判定生成
            _exitedToWorld = false;
        }

        public void OnDrag(PointerEventData eventData)
        {
            EnsureRefs();
            var scale = _canvas != null ? _canvas.scaleFactor : 1f;
            if (scale <= 0f) scale = 1f;
            _rt!.anchoredPosition += eventData.delta / scale;

            // 指针离开 UI（自身以外的射线无命中）→ 隐藏 Slot（物品离开背包），
            // 在指针地表位置生成同色 primitive 并跟随指针直到松手
            if (!_exitedToWorld && !IsOverUIExcludeSelf(eventData))
            {
                _exitedToWorld = true;
                if (_group != null) { _group.alpha = 0f; _group.blocksRaycasts = false; }
                _spawned = SpawnWorldEcho(eventData.position);
            }
            if (_spawned != null)
                _spawned.transform.position = PointerWorldPos(eventData.position);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            EnsureRefs();
            DropCount++;
            // 拖出世界后保持隐藏（物品留在了世界里）；普通拖放恢复不透明
            if (!_exitedToWorld && _group != null) _group.alpha = 1f;
            _spawned = null;
        }

        private void RestoreVisual()
        {
            if (_group != null) { _group.alpha = 1f; _group.blocksRaycasts = true; }
        }

        /// <summary>指针是否命中自身以外的 UI（被拖物体自己不算——它永远跟手）。无 EventSystem 视为不在 UI 上。</summary>
        private bool IsOverUIExcludeSelf(PointerEventData eventData)
        {
            var es = EventSystem.current;
            if (es == null)
            {
                var systems = Object.FindObjectsOfType<EventSystem>();
                if (systems.Length > 0) es = systems[0];
            }
            if (es == null) return false;

            var hits = new List<RaycastResult>();
            es.RaycastAll(eventData, hits);
            foreach (var hit in hits)
                if (!hit.gameObject.transform.IsChildOf(transform))
                    return true;
            return false;
        }

        private GameObject SpawnWorldEcho(Vector2 screenPos)
        {
            var img = GetComponent<Image>();
            var color = img != null ? img.color : Color.white;

            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = $"UisSpawn_{name}_{++_spawnCounter}";   // 带序号：同名多次生成时 get_object/find 不歧义
            go.transform.position = PointerWorldPos(screenPos);

            // 移除自带的 Collider：否则球停在指针下方时，跟随射线会先命中球体
            // （而非地面）造成位置自反馈抖动（2026-09-16 用户验证发现）
            var collider = go.GetComponent<Collider>();
            if (collider != null)
            {
                if (Application.isPlaying) Destroy(collider);
                else DestroyImmediate(collider);
            }

            var renderer = go.GetComponent<Renderer>();
            var shader = Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("Standard")
                         ?? Shader.Find("Sprites/Default");
            string readback = "none";
            if (shader != null)
            {
                var mat = new Material(shader);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
                renderer.material = mat;
                // 回读用局部 mat 而非 renderer.material：编辑模式读 .material getter
                // 会再实例化一份泄漏副本（Unity 刷 "Instantiating material" 警告）
                readback = mat.color.ToString();
            }
            Debug.Log($"[UIDragDrop] {name}: spawned '{go.name}' at pointer ({screenPos.x:F0},{screenPos.y:F0}) " +
                      $"shader={shader?.name ?? "NULL"} colorReadback={readback}");

            WorldSpawns++;
            return go;
        }

        /// <summary>
        /// 指针的世界落点：优先物理射线贴合命中面（镜头俯视地面时生成物贴地而非悬空，
        /// 抬起半个半径防嵌入）；无命中（天空）回退相机前方 10 米；无相机按屏幕比例近似。
        /// </summary>
        private static Vector3 PointerWorldPos(Vector2 screenPos)
        {
            var cam = Camera.main;
            if (cam != null)
            {
                var ray = cam.ScreenPointToRay(new Vector3(screenPos.x, screenPos.y, 0f));
                if (Physics.Raycast(ray, out var hit, 500f))
                    return hit.point + Vector3.up * 0.5f;
                return ray.origin + ray.direction * 10f;
            }
            return new Vector3(screenPos.x / 100f, screenPos.y / 100f, 0f);
        }
    }
}
