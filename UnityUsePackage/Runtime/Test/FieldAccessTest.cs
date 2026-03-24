using UnityEngine;

namespace UnityUse.Samples {
	public class FieldAccessTest : MonoBehaviour {
		public float PublicField;
		[field: SerializeField] public float SerializedPublicProp { get; set; }
		[SerializeField] private float _serializedPrivateField;
	}
}