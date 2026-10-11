using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse.Runtime.Utils;

namespace UnityUse.Test
{
	/// <summary>
	/// RuntimeComponentPrinter 的字段挂载注记（2026-10-09 假字段清理）：
	/// 欧拉角紧邻旋转字段行（"-- " 前缀），不再作为 rotation_euler 独立"字段"追加。
	/// </summary>
	[TestFixture]
	public class RuntimeComponentPrinterTests
	{
		[Test]
		public void RotationEulerNote_AdjacentToRotationField()
		{
			var go = new GameObject("RtPrinterProbe");
			try
			{
				go.transform.localEulerAngles = new Vector3(30f, 0f, 0f);
				var text = RuntimeComponentPrinter.GetComponentProperties(go.transform);

				var lines = text.Split('\n').Select(l => l.Trim()).ToList();
				var rotationIdx = lines.FindIndex(l => l.StartsWith("m_LocalRotation:"));
				Assert.GreaterOrEqual(rotationIdx, 0, "反射文本含 m_LocalRotation 行（m_ 名原样透传，Prettify 只处理支持字段）: " + text);
				Assert.Less(rotationIdx, lines.Count - 1, "注记行应存在");
				StringAssert.StartsWith("-- euler:", lines[rotationIdx + 1],
					"注记行必须紧邻宿主字段（运行时用单横线风格）");
				StringAssert.Contains("30.00", lines[rotationIdx + 1], "局部欧拉值");

				CollectionAssert.DoesNotContain(lines.Select(l => l.TrimEnd()).ToList(),
					"rotation_euler: (30.00, 0.00, 0.00)", "假字段行不再出现在运行时文本里");
			}
			finally
			{
				Object.DestroyImmediate(go);
			}
		}
	}
}
