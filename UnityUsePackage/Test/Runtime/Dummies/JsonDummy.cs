using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityUse.Test.Dummies
{
	[Serializable]
	public class JsonPlayerData
	{
		public string name;
		public int level;
		public float health;
		public bool isActive;
		public Vector3 position;
		public List<string> inventory;
	}

	[Serializable]
	public class JsonConfigWrapper
	{
		public string[] items;
		public List<int> scores;
	}
}
