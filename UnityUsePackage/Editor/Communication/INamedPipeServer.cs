using System;

namespace UnityUse.Editor
{
    /// <summary>
    /// 命名管道服务端接口
    /// </summary>
    public interface INamedPipeServer
    {
        /// <summary>
        /// 命名管道名称
        /// </summary>
        string PipeName { get; }

        /// <summary>
        /// 服务是否运行中
        /// </summary>
        bool IsRunning { get; }

        /// <summary>
        /// 客户端是否已连接
        /// </summary>
        bool IsConnected { get; }

        /// <summary>
        /// 启动服务
        /// </summary>
        void Start();

        /// <summary>
        /// 停止服务
        /// </summary>
        void Stop();

        /// <summary>
        /// 发送消息
        /// </summary>
        /// <param name="message">JSON 消息</param>
        void SendMessage(string message);

        /// <summary>
        /// 客户端连接事件
        /// </summary>
        event Action OnConnected;

        /// <summary>
        /// 客户端断开事件
        /// </summary>
        event Action OnDisconnected;

        /// <summary>
        /// 收到消息事件
        /// </summary>
        event Action<string> OnMessageReceived;
    }
}