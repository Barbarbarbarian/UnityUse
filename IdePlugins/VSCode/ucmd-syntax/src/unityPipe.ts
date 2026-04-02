import * as net from 'net';

/**
 * Unity Named Pipe 客户端
 *
 * 协议：4 字节 Little-Endian Int32 长度前缀 + UTF-8 JSON body
 */
export class UnityPipeClient {
    private socket: net.Socket | null = null;
    private connected = false;

    /**
     * 连接到 Unity named pipe
     * @param pipeName Unity 项目名称（自动构造完整管道路径）
     */
    connect(pipeName: string): Promise<void> {
        return new Promise((resolve, reject) => {
            const socket = new net.Socket();
            this.socket = socket;

            const pipePath = process.platform === 'win32'
                ? `\\\\.\\pipe\\unity_use_${pipeName}`
                : `/tmp/unity_use_${pipeName}`;

            socket.on('error', (err) => {
                this.connected = false;
                reject(new Error(`Pipe connection error: ${err.message}`));
            });

            socket.on('close', () => {
                this.connected = false;
            });

            socket.connect(pipePath, () => {
                this.connected = true;
                resolve();
            });
        });
    }

    /**
     * 发送命令并等待响应
     * @param command 命令名称
     * @param params 参数对象（会被序列化为 JSON）
     */
    sendCommand(command: string, params?: Record<string, unknown>): Promise<any> {
        return new Promise((resolve, reject) => {
            if (!this.socket || !this.connected) {
                reject(new Error('Not connected to Unity'));
                return;
            }

            const id = `dbg_${Date.now()}_${Math.random().toString(36).substring(2, 8)}`;
            const request = {
                id,
                command,
                parameters_json: params ? JSON.stringify(params) : null,
            };

            const message = JSON.stringify(request);
            const body = Buffer.from(message, 'utf-8');
            const header = Buffer.alloc(4);
            header.writeInt32LE(body.length, 0);

            // 设置超时
            const timeout = setTimeout(() => {
                reject(new Error(`Command '${command}' timed out (30s)`));
            }, 30000);

            // 接收响应
            let responseBuffer = Buffer.alloc(0);

            const onData = (data: Buffer) => {
                responseBuffer = Buffer.concat([responseBuffer, data]);

                // 尝试解析长度前缀
                while (responseBuffer.length >= 4) {
                    const length = responseBuffer.readInt32LE(0);
                    if (length < 0) {
                        clearTimeout(timeout);
                        this.socket!.removeListener('data', onData);
                        reject(new Error(`Invalid message length: ${length}`));
                        return;
                    }
                    if (responseBuffer.length < 4 + length) {
                        // 数据不完整，等待更多数据
                        return;
                    }

                    // 提取完整消息
                    const jsonStr = responseBuffer.subarray(4, 4 + length).toString('utf-8');
                    clearTimeout(timeout);
                    this.socket!.removeListener('data', onData);

                    // 保留多余数据
                    responseBuffer = responseBuffer.subarray(4 + length);

                    try {
                        const response = JSON.parse(jsonStr);
                        if (!response.success) {
                            reject(new Error(response.result?.error || `Command '${command}' failed`));
                        } else {
                            resolve(response.result);
                        }
                    } catch (e) {
                        reject(new Error(`Failed to parse response: ${(e as Error).message}`));
                    }
                    return;
                }
            };

            this.socket.on('data', onData);

            // 发送请求
            this.socket.write(Buffer.concat([header, body]));
        });
    }

    /**
     * 断开连接
     */
    disconnect(): void {
        if (this.socket) {
            this.connected = false;
            this.socket.destroy();
            this.socket = null;
        }
    }

    /**
     * 是否已连接
     */
    isConnected(): boolean {
        return this.connected;
    }
}
