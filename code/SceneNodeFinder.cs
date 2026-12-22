using Godot;

public partial class SceneNodeFinder : RefCounted
{
	private readonly Node _contextNode;

	// В конструктор передаем любой узел, который уже находится в дереве сцены (обычно this)
	public SceneNodeFinder(Node contextNode)
	{
		_contextNode = contextNode;
	}

	// Основной метод: находит и возвращает Node3D с основной сцены по имени
	public Node3D GetNode3D(string nodeName)
	{
		Node mainScene = _contextNode?.GetTree()?.CurrentScene;
		if (mainScene == null || string.IsNullOrEmpty(nodeName))
			return null;

		if (mainScene.Name == nodeName && mainScene is Node3D root3D)
			return root3D;

		return mainScene.FindChild(nodeName, recursive: true, owned: false) as Node3D;
	}

	// Универсальный вариант: позволяет сразу достать конкретный тип (например, RigidBody3D, Camera3D или свой класс)
	public T GetNode<T>(string nodeName) where T : Node3D
	{
		return GetNode3D(nodeName) as T;
	}
}
