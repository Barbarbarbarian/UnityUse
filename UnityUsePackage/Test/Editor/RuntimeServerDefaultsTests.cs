#nullable enable
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityUse.Runtime;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UnityUseRuntimeServer 序列化默认值锁定（2026-10-21 两端显式开启）：
    /// _enableLanDiscovery 必须默认 false（LAN 发现是 opt-in——默认响应探测会把
    /// "IP/端口/产品名"变成局域网一问一答的枚举原语）；_tcpPort 默认 62211 不变
    /// （已放置组件的场景里序列化值不受字段默认值变化影响，只有新放置的受管）。
    /// 组件无 ExecuteInEditMode——EditMode 下 AddComponent 不触发 Awake，零副作用。
    /// </summary>
    [TestFixture]
    public class RuntimeServerDefaultsTests
    {
        [Test]
        public void UnityUseRuntimeServer_LanDiscovery_DefaultsOff_TcpPortUnchanged()
        {
            var go = new GameObject("RuntimeServerDefaultsProbe");
            try
            {
                var comp = go.AddComponent<UnityUseRuntimeServer>();
                var type = typeof(UnityUseRuntimeServer);

                var discovery = (bool)type.GetField("_enableLanDiscovery",
                    BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(comp)!;
                var tcpPort = (int)type.GetField("_tcpPort",
                    BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(comp)!;

                Assert.IsFalse(discovery,
                    "LAN discovery must default to OFF — both ends opt in (client: scan/pair --include-lan)");
                Assert.AreEqual(0, tcpPort,
                    "TCP must default to OFF (2026-10-27): network listeners are explicit opt-in; " +
                    "existing placed components keep their serialized port (62211)");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
