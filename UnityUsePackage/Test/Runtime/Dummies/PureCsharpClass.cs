using System;

namespace UnityUse.Editor.Tests.Dummies {
	public class PureCsharpClass {
		public string PublicField = "Public Field";
		private string _privateField = "Private Field";
		
		public string PrivateFieldProp {
			get => _privateField;
			set {
				_privateField = value;
				PublicEventOnPropSet?.Invoke(value);
			}
		}

		public event Action<string> PublicEventOnPropSet;
	}
}