## 完整示例

```csharp
// 创建红、蓝、黄三个立方体
var positions = new[] { new Vector3(-2, 0, 0), new Vector3(0, 0, 0), new Vector3(2, 0, 0) };
var colors = new[] { Color.red, Color.blue, Color.yellow };
var names = new[] { "RedCube", "BlueCube", "YellowCube" };

for (var i = 0; i < 3; i++) {
    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cube.name = names[i];
    cube.transform.position = positions[i];

    var renderer = cube.GetComponent<MeshRenderer>();
    var material = new Material(Shader.Find("Standard"));
    material.color = colors[i];
    renderer.material = material;
}
```
