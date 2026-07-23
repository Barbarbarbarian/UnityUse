using UnityEngine;

namespace UnityUse.Samples {
	/// <summary>
	/// 用于测试 create_scriptable_object addon 的 ScriptableObject 原型。
	/// 覆盖三种序列化字段形态：公共字段、[SerializeField] 私有字段、[field:SerializeField] 属性。
	/// </summary>
	public class ScriptableObjectAssetSample : ScriptableObject {
		public int IntValue;
		public float FloatValue;
		public string StringValue = "";
		public bool BoolValue;
		[SerializeField] private string PrivateSerializedField;
		[field: SerializeField] public Vector3 SerializedVectorProp { get; set; }
	}
}
