namespace UnityUse.Core.Models;

/// <summary>
/// Addon metadata
/// </summary>
public class AddonInfo
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Category { get; set; }
    public List<AddonParameter>? Parameters { get; set; }
}

/// <summary>
/// Addon parameter definition
/// </summary>
public class AddonParameter
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string? DefaultValue { get; set; }
    public string? Description { get; set; }
}
