namespace UnityUse.Test.Dummies.SuffixOk
{
    /// <summary>
    /// 唯一短名探针（2026-10 asmdef 互操作批次）：带命名空间但短名全局唯一，
    /// 裸短名必须经唯一后缀兜底解析成功。放在测试程序集内——batch 域里
    /// UnityEditor 模块的加载集不保证（EditorBuildSettingsScene 实测未加载），
    /// 引擎/编辑器类型做探针不稳定。
    /// </summary>
    public class UniqueShortProbe
    {
        public static int Marker = 7;
    }
}

namespace UnityUse.Test.Dummies.SuffixAmbA
{
    /// <summary>
    /// 短名歧义探针 A（2026-10 asmdef 互操作批次）：与 SuffixAmbB.AmbGenericTwin 同短名。
    /// 唯一后缀兜底遇到多于一个命中时必须拒绝解析，由报错列出全部候选。
    /// </summary>
    public class AmbGenericTwin
    {
        public static int Marker = 1;
    }
}

namespace UnityUse.Test.Dummies.SuffixAmbB
{
    /// <summary>短名歧义探针 B：与 SuffixAmbA.AmbGenericTwin 同短名。</summary>
    public class AmbGenericTwin
    {
        public static int Marker = 2;
    }
}
