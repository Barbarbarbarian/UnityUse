using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityUse.Test.Dummies {
	[Serializable]
	public class DummyInlineConfig {
		public int level = 1;
		public string label = "default";
	}

	public class DummyMonoBehaviour : MonoBehaviour, DummyInterface {
		public string PublicField = "Public Field";
		private string _privateField = "Private Field";
		#pragma warning disable CS0414
		[SerializeField] private string _privateSerializedField = "Private SerializedField";
		#pragma warning restore CS0414

		// 用于测试 TryGetProperty null sentinel 修复
		[SerializeField] private GameObject _nullableRef;

		// 用于测试内联 [SerializeField] class 字段的 PropUtils 行为（不能置 null）
		[SerializeField] private DummyInlineConfig _inlineConfig = new DummyInlineConfig();

		// 用于测试 TrySetArrayElement 索引赋值序列化
		[SerializeField] private List<string> _stringListSerializeField = new List<string> { "alpha", "beta", "gamma" };

		// 用于测试"值类型字段根"的成员赋值（d.publicVector.x = v：值类型字段是变量，C# 允许原地修改）
		public Vector3 publicVector = new Vector3(1f, 2f, 3f);

		// PropUtils not-found 诊断测试（2026-09 LLM-feedback 批次）：模拟 Unity 内置组件的
		// 序列化名约定（m_ 前缀私有字段）与 TMP 风格的小写运行时属性名（font vs m_fontAsset）
		[SerializeField] private string m_fontAsset = null;
		public string font => m_fontAsset;
		
		public List<string> StringList = new () {"Apple", "Banana", "Orange" };
		
		public string PrivateFieldProp {
			get => _privateField;
			set {
				_privateField = value;
				PublicEventOnPropSet?.Invoke(value);
			}
		}

		public event Action<string> PublicEventOnPropSet;


		public string InterfacePublicProperty { get; set; } = "Interface Public Property";
		public string InterfaceMethod(string param) {
			var msg = "Hello " + param;
			Debug.Log(msg);
			return msg;
		}

		private void Awake() {
			InterfaceMethod("DummyMonoBehaviour.Awake");
		}
		
		private async void Start() {
			await Task.Delay(500);
			InterfaceMethod("DummyMonoBehaviour.Start");
		}
	}
}