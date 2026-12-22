using Godot;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public partial class ObjectPool : RefCounted
{
	public Dictionary<string, RigidBody3D> InactivePool { get; } = new();
	public Dictionary<string, RigidBody3D> ActivePool { get; } = new();

	// Путь к папке с префабами
	public string PrefabsFolderPath { get; set; } = "res://Prefabs";

	private int _counter = 0;
	private readonly Dictionary<string, PackedScene> _prefabs = new();
	private readonly Node _worldRoot;
	private IdWithObj idWithObj = new IdWithObj{};

	public ObjectPool(Node worldRoot, string prefabsFolderPath = "res://Prefabs")
	{
		_worldRoot = worldRoot;
		PrefabsFolderPath = prefabsFolderPath;

	}

	public void RegisterFromGroup(string groupName = "pool_object")
	{
		if (_worldRoot == null) return;

		foreach (Node node in _worldRoot.GetTree().GetNodesInGroup(groupName))
		{
			if (node is RigidBody3D rb)
			{
				RegisterExistingObj(rb);
			}
		}
	}

	public void RegisterExistingObj(RigidBody3D rb)
	{
		if (rb == null || !GodotObject.IsInstanceValid(rb)) return;

		string baseName = Regex.Replace(rb.Name.ToString(), @"[\d_]+$", "");
		if (string.IsNullOrEmpty(baseName)) baseName = rb.Name.ToString();

		string fullId = $"{baseName}_{_counter++}";
		rb.Name = fullId;

		if (!rb.Visible || rb.ProcessMode == Node.ProcessModeEnum.Disabled || rb.Freeze)
		{
			rb.Visible = false;
			rb.Freeze = true;
			rb.ProcessMode = Node.ProcessModeEnum.Disabled;
			InactivePool[fullId] = rb;
		}
		else
		{
			ActivePool[fullId] = rb;
		}
	}

	public ref IdWithObj GetObjByID(string objectName)
	{


		if (string.IsNullOrEmpty(objectName)) return ref idWithObj ;

		string cleanName = objectName.GetBaseName();
		string prefix = $"{cleanName}_";


		foreach (var pair in InactivePool)
		{
			if (pair.Key.StartsWith(prefix) && pair.Value != null && GodotObject.IsInstanceValid(pair.Value))
			{
				idWithObj.Obj = pair.Value;
				idWithObj.id = pair.Key;
				return ref idWithObj;
			}
		}



		return ref idWithObj;
	}

	public bool RemoveFromInactive(string fullId)
	{
		if (string.IsNullOrEmpty(fullId)) return false;
		return InactivePool.Remove(fullId);
	}

	// Передаешь только название объекта (например, "box") — метод сам склеивает путь (PrefabsFolderPath + objectName) и создает объект
	public RigidBody3D CreateObj(string objectName, int count = 1)
	{
		if (string.IsNullOrEmpty(objectName) || count <= 0) return null;

		// Очищаем имя от расширения, если его вдруг передали (например, "box.tscn" -> "box")
		string cleanName = objectName.GetBaseName();

		// Метод сам собирает полный путь: указанная папка + название объекта + расширение
		PackedScene prefab = LoadPrefabByName(cleanName);
		if (prefab == null) return null;

		RigidBody3D firstCreated = null;

		for (int i = 0; i < count; i++)
		{
			Node instance = prefab.Instantiate();
			if (instance is not RigidBody3D rigidBody)
			{
				GD.PushError($"ObjectPool: префаб '{cleanName}' должен иметь корневой узел RigidBody3D!");
				instance.QueueFree();
				return firstCreated;
			}

			string fullId = $"{cleanName}_{_counter++}";

			rigidBody.Name = fullId;
			rigidBody.Sleeping = true;
			rigidBody.Visible = false;
			rigidBody.Freeze = true;
			rigidBody.ProcessMode = Node.ProcessModeEnum.Disabled;

			_worldRoot.AddChild(rigidBody);
			InactivePool[fullId] = rigidBody;

			if (firstCreated == null) firstCreated = rigidBody;
		}

		return firstCreated;
	}

	// Приватный метод загрузки: склеивает PrefabsFolderPath + cleanName
	private PackedScene LoadPrefabByName(string cleanName)
	{
		if (_prefabs.TryGetValue(cleanName, out PackedScene cachedPrefab) && cachedPrefab != null)
			return cachedPrefab;

		if (string.IsNullOrEmpty(PrefabsFolderPath))
		{
			GD.PushWarning("ObjectPool: путь к папке с префабами не задан!");
			return null;
		}

		// Собираем полный путь: путь к папке + название объекта + .tscn (или .scn)
		string tscnPath = PrefabsFolderPath.PathJoin($"{cleanName}.tscn");
		if (ResourceLoader.Exists(tscnPath) || FileAccess.FileExists(tscnPath + ".remap"))
		{
			PackedScene loaded = GD.Load<PackedScene>(tscnPath);
			if (loaded != null)
			{
				_prefabs[cleanName] = loaded;
				return loaded;
			}
		}

		string scnPath = PrefabsFolderPath.PathJoin($"{cleanName}.scn");
		if (ResourceLoader.Exists(scnPath) || FileAccess.FileExists(scnPath + ".remap"))
		{
			PackedScene loaded = GD.Load<PackedScene>(scnPath);
			if (loaded != null)
			{
				_prefabs[cleanName] = loaded;
				return loaded;
			}
		}

		GD.PushWarning($"ObjectPool: не удалось найти файл по пути '{tscnPath}'!");
		return null;
	}

	public bool ActivateObj(string fullId)
	{
		if (string.IsNullOrEmpty(fullId)) return false;

		if (InactivePool.TryGetValue(fullId, out RigidBody3D rigidBody))
		{
			InactivePool.Remove(fullId);
			ActivePool[fullId] = rigidBody;
			return true;
		}

		return false;
	}

	public bool DeleteObj(string fullId)
	{
		if (string.IsNullOrEmpty(fullId)) return false;

		if (ActivePool.TryGetValue(fullId, out RigidBody3D activeBody))
		{
			ActivePool.Remove(fullId);
			if (activeBody != null && GodotObject.IsInstanceValid(activeBody)) activeBody.QueueFree();
			return true;
		}

		if (InactivePool.TryGetValue(fullId, out RigidBody3D inactiveBody))
		{
			InactivePool.Remove(fullId);
			if (inactiveBody != null && GodotObject.IsInstanceValid(inactiveBody)) inactiveBody.QueueFree();
			return true;
		}

		return false;
	}
}

public struct IdWithObj(RigidBody3D obj, string id)
{
    public RigidBody3D Obj = obj;
    public string id = id;
}
