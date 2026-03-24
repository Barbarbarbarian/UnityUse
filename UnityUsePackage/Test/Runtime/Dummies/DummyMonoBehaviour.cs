using System;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityUse.Editor.Tests.Dummies {
	public class DummyMonoBehaviour : MonoBehaviour, DummyInterface {
		public string PublicField = "Public Field";
		private string _privateField = "Private Field";
		[SerializeField] private string _privateSerializedField = "Private SerializedField";
		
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
			InterfaceMethod("DummyMonoBehaviour.Awake");
		}
	}
}