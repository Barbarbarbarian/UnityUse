namespace UnityUse.Core.Models;

/// <summary>
/// list_hierarchy 命令参数
/// </summary>
public class ListHierarchyParameters
{
    public string? Path { get; set; }
    public int? InstanceId { get; set; }
    public int Depth { get; set; } = 1;
    public bool IncludeInactive { get; set; } = true;
    public string? AssetPath { get; set; }
    public bool ScriptsOnly { get; set; } = false;
    /// <summary>
    /// 是否为每个节点填充 prefab 实例信息（is_prefab_instance / prefab_asset_path / type / status / nearest+outermost root）。
    /// 仅 Editor（含 Editor Play Mode）支持；Runtime（Player）忽略。默认 false。
    /// </summary>
    public bool IncludePrefabInfo { get; set; } = false;
}

/// <summary>
/// get_object 命令参数
/// </summary>
public class GetObjectParameters
{
    public string? ScenePath { get; set; }
    public int? InstanceId { get; set; }
    public string? AssetPath { get; set; }
    /// <summary>
    /// 是否填充 prefab 实例信息。仅 Editor（含 Editor Play Mode）支持；Runtime（Player）忽略。默认 false。
    /// </summary>
    public bool IncludePrefabInfo { get; set; } = false;
    /// <summary>
    /// 是否展开 prefab override 详情（added/removed components、added gameobjects、object overrides 列表 + 摘要计数）。
    /// 依赖 include_prefab_info=true。仅 Editor。默认 false。
    /// </summary>
    public bool IncludePrefabOverrides { get; set; } = false;
    /// <summary>
    /// 是否附带子物体导航摘要（children_summary：total/truncated/items，items 为一页 stub，
    /// 上限 100）。替代"childCount>0 但无子物体信息"的下钻盲区。默认 false。
    /// </summary>
    public bool Children { get; set; } = false;
    /// <summary>
    /// 字段过滤（2026-10）：只返回按名匹配（忽略大小写，条目 key 去 m_ 前缀后比较）的字段，
    /// 未命中名进结果 missing 列表。null/空 = 全量转储。仅 Editor 支持（Player 连接会显式报错）。
    /// </summary>
    public List<string>? Props { get; set; }
}

/// <summary>
/// find 命令参数
/// </summary>
public class FindParameters
{
    public string Query { get; set; } = "";
    public bool UseRegex { get; set; } = false;
    public string? Type { get; set; }
    public bool IncludeInactive { get; set; } = true;
    public int MaxResults { get; set; } = 100;
    /// <summary>
    /// 搜索根节点路径，指定后只在该物体及其子物体中搜索
    /// </summary>
    public string? Path { get; set; }
    /// <summary>
    /// 搜索根节点的 InstanceId，指定后只在该物体及其子物体中搜索（优先于 Path）
    /// </summary>
    public int? InstanceId { get; set; }
}

/// <summary>
/// 资产信息基类（GameObject、ScriptableObject 共享字段）
/// </summary>
public class AssetInfo
{
    public int InstanceId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? AssetPath { get; set; }
    public string? AssetGuid { get; set; }
    public string? AssetType { get; set; }
}

/// <summary>
/// GameObject 信息
/// </summary>
public class GameObjectInfo : AssetInfo
{
    public string Path { get; set; } = string.Empty;
    public bool Active { get; set; }            // activeInHierarchy - 层级中的实际激活状态
    public bool ActiveSelf { get; set; }        // activeSelf - 物体自身的激活状态
    public int ChildCount { get; set; }
    public string Tag { get; set; } = "Untagged";
    public int Layer { get; set; }
    public List<string> Components { get; set; } = new();
    public List<ComponentDetail>? ComponentDetails { get; set; }
}

/// <summary>
/// ScriptableObject 资产信息
/// </summary>
public class ScriptableObjectInfo : AssetInfo
{
    public string? SoType { get; set; }
    public List<SoField> SerializedFields { get; set; } = new();
}

/// <summary>
/// ScriptableObject 的单个序列化字段
/// </summary>
public class SoField
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

/// <summary>
/// 组件详细信息
/// </summary>
public class ComponentDetail
{
    public string Type { get; set; } = string.Empty;
    public bool? Enabled { get; set; }  // null 表示组件没有 enabled 属性（如 Transform）
    public string Properties { get; set; } = string.Empty;
}

/// <summary>
/// list_hierarchy 命令响应
/// </summary>
public class ListHierarchyResponse
{
    public string Path { get; set; } = string.Empty;
    public List<GameObjectInfo> Children { get; set; } = new();
}

/// <summary>
/// get_object 命令响应（单个资产或 GameObject 信息）
/// </summary>
public class GetObjectResponse
{
    public AssetInfo? Object { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// find 命令响应
/// </summary>
public class FindResponse
{
    public string Query { get; set; } = string.Empty;
    public List<GameObjectInfo> Results { get; set; } = new();
    public int Count { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// find_references (xref) 命令参数
/// </summary>
public class FindReferencesParameters
{
    public string? TargetPath { get; set; }
    public int? TargetInstanceId { get; set; }
    public int MaxResults { get; set; } = 50;
}

/// <summary>
/// find_references 命令响应
/// </summary>
public class FindReferencesResponse
{
    public ReferenceTargetInfo? Target { get; set; }
    public List<ReferenceInfo> References { get; set; } = new();
    public int Count { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 引用查找的目标物体信息
/// </summary>
public class ReferenceTargetInfo
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public int InstanceId { get; set; }
}

/// <summary>
/// 单条引用信息
/// </summary>
public class ReferenceInfo
{
    public ReferenceTargetInfo Source { get; set; } = new();
    public string Component { get; set; } = "";
    public string Property { get; set; } = "";
    public string MatchedType { get; set; } = "";
}
