#nullable enable
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityUse.Runtime;
using UnityUse.Runtime.Communication;

namespace UnityUse.Editor.Communication
{
    /// <summary>
    /// UnityUseRuntimeServer 的 Inspector（2026-10-27）：配对令牌的明文永不落
    /// 序列化数据——输入框只写内存，"Set" 即时算 sha256 存入 _pairingTokenHash，
    /// 场景文件/git/截图里只有哈希。配套显示：哈希状态、建议的客户端 pair 命令、
    /// 令牌生成按钮（32 字节随机，足够抵御在线爆破——握手侧还有 3 击断连）。
    /// </summary>
    [CustomEditor(typeof(UnityUseRuntimeServer))]
    [CanEditMultipleObjects]
    public class UnityUseRuntimeServerEditor : UnityEditor.Editor
    {
        private string _tokenInput = "";

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Pairing Token (TCP auth)", EditorStyles.boldLabel);

            var hashProp = serializedObject.FindProperty("_pairingTokenHash");
            var hash = hashProp.stringValue;

            if (string.IsNullOrEmpty(hash))
            {
                EditorGUILayout.HelpBox(
                    "No token set.\n" +
                    "- Development builds: TCP runs UNAUTHENTICATED (your machine, your call).\n" +
                    "- Release builds: TCP refuses to start (shipped binaries must not carry an " +
                    "unauthenticated command surface). Set a token to test release candidates.", MessageType.Info);
            }
            else
            {
                var looksLikeSha = hash.Length == 64 && IsLowerHex(hash);
                EditorGUILayout.HelpBox(
                    $"Token hash set ({(looksLikeSha ? "sha-256" : "custom secret, " + hash.Length + " chars")}).\n" +
                    "Clients pair with:  UnityUse pair <host>:<port> --token <your-token>\n" +
                    "The plaintext token is needed ONLY on the client side (.unityuse/connection); " +
                    "this component stores only the hash.", MessageType.None);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _tokenInput = EditorGUILayout.PasswordField("Token", _tokenInput);
                if (GUILayout.Button("Generate", GUILayout.Width(70)))
                {
                    var bytes = new byte[32];
                    using (var rng = RandomNumberGenerator.Create())
                    {
                        rng.GetBytes(bytes);
                    }
                    var sb = new StringBuilder(bytes.Length * 2);
                    foreach (var b in bytes) sb.Append(b.ToString("x2"));
                    _tokenInput = sb.ToString();
                    GUI.FocusControl(null); // 防止输入框缓存旧显示
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_tokenInput)))
                {
                    if (GUILayout.Button("Set (hashes plaintext)"))
                    {
                        hashProp.stringValue = HashTokenForInspector(_tokenInput);
                        serializedObject.ApplyModifiedProperties();
                        _tokenInput = "";
                        Debug.Log("[UnityUseRuntimeServer] Pairing token hash updated (plaintext discarded)");
                    }
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(hash)))
                {
                    if (GUILayout.Button("Clear"))
                    {
                        hashProp.stringValue = "";
                        serializedObject.ApplyModifiedProperties();
                    }
                }
            }
        }

        /// <summary>
        /// Inspector"Set"落盘的哈希——必须与握手校验用的是同一公式（TcpTransportServer 拿它当
        /// pairingHash 比对 proof），所以直接走 PairingAuth.HashToken，不在此处另写一份
        /// SHA-256 十六进制：两份实现各自演化会让"Inspector 设了令牌、客户端却永远握不上手"。
        /// </summary>
        internal static string HashTokenForInspector(string token) => PairingAuth.HashToken(token);

        private static bool IsLowerHex(string s)
        {
            foreach (var c in s)
            {
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')) return false;
            }
            return true;
        }
    }
}
