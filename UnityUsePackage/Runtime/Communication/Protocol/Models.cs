namespace UnityUse.Runtime.Communication.Protocol
{
    using System.Collections.Generic;
    using UnityUse.Runtime.Models;

    /// <summary>命令请求</summary>
    public class Request
    {
        public string id { get; set; }
        public string command { get; set; }
        public string parameters_json { get; set; }
    }

    /// <summary>成功响应</summary>
    public class Response
    {
        public string id { get; set; }
        public bool success { get; set; }
        public object result { get; set; }
    }

    /// <summary>错误响应</summary>
    public class ErrorResponse
    {
        public string Error { get; set; }
    }

    /// <summary>Ping 结果（Editor/Runtime 共用）</summary>
    public class PingResult
    {
        public string status { get; set; }
        public string timestamp { get; set; }
        public string product_name { get; set; }
        public string unity_version { get; set; }
        public string scene_name { get; set; }
        public string render_pipeline { get; set; }
        public string current_scene { get; set; }
        public bool is_playing { get; set; }
        public bool is_editor { get; set; }
        /// <summary>Application.runInBackground——false 时编辑器/播放器失焦即暂停播放循环（后台采样/自动化必须知道）</summary>
        public bool run_in_background { get; set; }
        /// <summary>编辑器 Interaction Mode（仅 Editor 填充，Runtime Player 为 null）。
        /// default/monitor_refresh_rate/custom 时编辑器失焦会被节流，后台命令显著变慢；
        /// no_throttling 为不节流。控制面板"允许后台运行"开关即切换此项 + run_in_background。</summary>
        public string editor_interaction_mode { get; set; }
        /// <summary>UnityUse 包是否以 Junction/符号链接形式导入(仅 Editor;开发配置是
        /// Packages/&lt;junction 名&gt; 指向源码仓库)。true = 实时联动源码仓库:源码改动会被
        /// 本编辑器看到,但 Unity 的变更扫描偶发漏文件,改完需强制重导入验证;
        /// false = 普通导入(拷贝/embedded),源码仓库的后续改动与本编辑器无关。</summary>
        public bool package_is_link { get; set; }
        /// <summary>UnityUse 包在本项目的导入路径(Packages/ 下的相对形式,如
        /// "Packages/UnityUsePackage"——junction 名因宿主项目而异,不要猜测)。</summary>
        public string package_path { get; set; }
        public string log_file_path { get; set; }
        /// <summary>Unity 项目根目录（Assets 的父目录）。Editor 才有意义；Runtime Player 为构建路径。</summary>
        public string project_path { get; set; }
        /// <summary>项目内可复用的 addon 摘要。仅 ping 带 include_addons=true 且为 Editor 时填充。</summary>
        public List<AddonInfo> addons;
    }
}
