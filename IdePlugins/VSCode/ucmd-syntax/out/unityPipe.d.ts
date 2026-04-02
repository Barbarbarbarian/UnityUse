/**
 * Unity Named Pipe 客户端
 *
 * 协议：4 字节 Little-Endian Int32 长度前缀 + UTF-8 JSON body
 */
export declare class UnityPipeClient {
    private socket;
    private connected;
    /**
     * 连接到 Unity named pipe
     * @param pipeName Unity 项目名称（自动构造完整管道路径）
     */
    connect(pipeName: string): Promise<void>;
    /**
     * 发送命令并等待响应
     * @param command 命令名称
     * @param params 参数对象（会被序列化为 JSON）
     */
    sendCommand(command: string, params?: Record<string, unknown>): Promise<any>;
    /**
     * 断开连接
     */
    disconnect(): void;
    /**
     * 是否已连接
     */
    isConnected(): boolean;
}
