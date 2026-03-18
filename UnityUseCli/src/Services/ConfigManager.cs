// ConfigManager 已迁移到 UnityUseCore
// CLI 直接使用 Core 版本，此文件仅保留命名空间导出

namespace UnityUse.Cli.Services;

// 将 Core 的 ConfigManager 导入到 Cli.Services 命名空间
// 这样 using UnityUse.Cli.Services; 仍然可以使用 ConfigManager
using ConfigManager = global::UnityUse.Core.Services.ConfigManager;
