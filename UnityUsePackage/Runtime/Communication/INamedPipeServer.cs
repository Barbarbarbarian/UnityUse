#nullable enable
using System;

namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// 命名管道服务端接口。Editor/Runtime 共用。
    /// </summary>
    internal interface INamedPipeServer
    {
        string PipeName { get; }
        bool IsRunning { get; }
        bool IsConnected { get; }
        void Start();
        void Stop();
        void SendMessage(string message, string? commandLabel = null);
        event Action OnConnected;
        event Action OnDisconnected;
        event Action<string> OnMessageReceived;
    }
}
