namespace UnityUse.Runtime.Communication.Protocol
{
    using System.Collections.Generic;
    using UnityUse.Runtime.Models;

    /// <summary>命令请求</summary>
    internal class Request
    {
        public string id { get; set; }
        public string command { get; set; }
        public string parameters_json { get; set; }

        /// <summary>
        /// 线协议版本槽位（NU-69，1.0 冻结闸门）。缺席（槽位引入前的旧客户端）读作 1——
        /// 旧客户端说的本来就是 v1 语义。Newtonsoft 默认忽略未知字段，新旧双向兼容。
        /// </summary>
        public int protocol_version { get; set; } = 1;
    }

    /// <summary>成功响应</summary>
    internal class Response
    {
        public string id { get; set; }
        public bool success { get; set; }
        public object result { get; set; }
    }

    /// <summary>错误响应</summary>
    internal class ErrorResponse
    {
        public string Error { get; set; }

        /// <summary>线协议版本槽位（NU-69）——server→client 方向的能力声明，默认盖 1。</summary>
        public int protocol_version { get; set; } = 1;
    }

    /// <summary>Ping 结果（Editor/Runtime 共用）</summary>
    internal class PingResult
    {
        public string status { get; set; }
        public string product_name { get; set; }
        public string unity_version { get; set; }
        public string scene_name { get; set; }
        public string render_pipeline { get; set; }
        public string current_scene { get; set; }
        public bool is_playing { get; set; }
        public bool is_editor { get; set; }
        /// <summary>Application.runInBackground——Play Mode 下 false 时失焦会暂停播放循环（后台采样/自动化必须知道）</summary>
        public bool run_in_background { get; set; }
        /// <summary>编辑器 Interaction Mode（仅 Editor 填充，Runtime Player 为 null）。
        /// 此偏好控制前台 update 的外层空闲等待；no_throttling 只取消前台等待，
        /// 失焦 EditMode 在所有模式下仍会降频。控制面板开关同时设置此项与 run_in_background。</summary>
        public string editor_interaction_mode { get; set; }
        /// <summary>UnityUse 包是否以 Junction/符号链接形式导入(仅 Editor;开发配置是
        /// Packages/&lt;junction 名&gt; 指向源码仓库)。true = 实时联动源码仓库:源码改动会被
        /// 本编辑器看到,但 Unity 的变更扫描偶发漏文件,改完需强制重导入验证;
        /// false = 普通导入(拷贝/embedded),源码仓库的后续改动与本编辑器无关。</summary>
        public bool package_is_link { get; set; }
        /// <summary>UnityUse 包在本项目的导入路径(Packages/ 下的相对形式,如
        /// "Packages/UnityUsePackage"——junction 名因宿主项目而异,不要猜测)。</summary>
        public string package_path { get; set; }
        /// <summary>所连工程里 UnityUse 包的版本（package.json 的 version，由 Directory.Build.props 派生）。
        /// 仅 Editor 且定位到本包时填充——与 CLI 的 version 并报，可对出「CLI 已更新、工程里的包还是旧版」。</summary>
        public string package_version { get; set; }
        public string log_file_path { get; set; }
        /// <summary>Unity 项目根目录（Assets 的父目录）。Editor 才有意义；Runtime Player 为构建路径。</summary>
        public string project_path { get; set; }
        /// <summary>项目内可复用的 addon 摘要。仅 ping 带 include_addons=true 且为 Editor 时填充。</summary>
        public List<AddonInfo> addons { get; set; }
    }
}
