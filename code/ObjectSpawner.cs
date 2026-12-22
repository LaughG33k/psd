using Godot;

public partial class ObjectSpawner : RefCounted
{
	// Публичные поля для управления извне
	public bool isActive = false;
	public Node3D Player;
	public RigidBody3D TargetObject; // Изначально выключенный физический объект на сцене

	// Названия действий из Project -> Project Settings -> Input Map
	public string PlaceActionName = "place_object";
	public string CancelActionName = "cancel_spawn";

	// Настройки дистанции и смещения, если луч ни во что не попал
	public float AirSpawnDistance = 2.5f;
	public float AirSpawnHeightOffset = 0.5f;

	// Цвет полупрозрачного предпросмотра
	public Color PreviewColor = new Color(0.2f, 0.8f, 1.0f, 0.45f);

	private readonly Node3D _worldRoot;
	private Camera3D _camera;
	private RayCast3D _lookRay;
	private bool _isCameraInitialized = false;

	private Node3D _previewRoot;
	private RigidBody3D _loadedPreviewSource;
	private float _bottomOffset = 0.5f;
	private Vector3 _targetSpawnPos = Vector3.Zero;

	public ObjectSpawner(Node3D worldRoot)
	{
		_worldRoot = worldRoot;
		SetupPreviewContainer();
	}

	private void SetupPreviewContainer()
	{
		_previewRoot = new Node3D { Name = "SpawnerPreviewRoot", Visible = false };
		_worldRoot.AddChild(_previewRoot);
	}

	// ОСНОВНОЙ МЕТОД: вызывай его каждый кадр (в _PhysicsProcess) из управляющего класса на сцене
	public void ProcessSpawner()
	{
		// 1. Отмена по назначенной клавише — прячет предпросмотр и возвращает все в исходное состояние
		if (isActive && !string.IsNullOrEmpty(CancelActionName) && InputMap.HasAction(CancelActionName))
		{
			if (Input.IsActionJustPressed(CancelActionName))
			{
				ResetState();
				return;
			}
		}

		// 2. Если спавнер не активен или не передан игрок / физический объект — прячем предпросмотр
		if (!isActive || Player == null || !GodotObject.IsInstanceValid(Player) ||
			TargetObject == null || !GodotObject.IsInstanceValid(TargetObject))
		{
			HidePreview();
			return;
		}

		// 3. Подтягиваем камеру и луч из игрока строго ОДИН РАЗ
		if (!_isCameraInitialized)
		{
			InitCameraAndRayOnce();
		}

		if (_camera == null || _lookRay == null)
		{
			HidePreview();
			return;
		}

		// 4. Если передан новый объект — строим по его мешам силуэт предпросмотра и считаем отступ коллайдера
		if (_loadedPreviewSource != TargetObject)
		{
			BuildPreviewFromRigidBody(TargetObject);
		}

		// 5. Вычисляем координаты (поверх поверхности под лучом ИЛИ перед игроком в воздухе)
		CalculateTargetPosition();
		_previewRoot.Visible = true;
		_previewRoot.GlobalPosition = _targetSpawnPos;

		// 6. Размещаем физический объект только при нажатии назначенной клавиши
		if (!string.IsNullOrEmpty(PlaceActionName) && InputMap.HasAction(PlaceActionName))
		{
			if (Input.IsActionJustPressed(PlaceActionName))
			{
				PlacePhysicalObject();
			}
		}
	}

	/// <summary>
	/// Статический метод для прямого спавна (перемещения и активации) RigidBody3D по заданным координатам
	/// </summary>
	public static void SpawnPhysicalObject(RigidBody3D targetObject, Vector3 spawnPosition)
	{
		if (targetObject == null || !GodotObject.IsInstanceValid(targetObject))
			return;

		targetObject.LinearVelocity = Vector3.Zero;
		targetObject.AngularVelocity = Vector3.Zero;
		targetObject.GlobalPosition = spawnPosition;

		targetObject.Visible = true;
		targetObject.ProcessMode = Node.ProcessModeEnum.Inherit;
		targetObject.Freeze = false;
		targetObject.Sleeping = false;
	}

	private void InitCameraAndRayOnce()
	{
		_camera = FindNodeRecursive<Camera3D>(Player);
		if (_camera != null)
		{
			_lookRay = FindNodeRecursive<RayCast3D>(_camera);
		}

		if (_camera != null && _lookRay != null)
		{
			_isCameraInitialized = true;
		}
	}

	public void ResetState()
	{
		isActive = false;
		_loadedPreviewSource = null;
		HidePreview();
	}

	private void HidePreview()
	{
		if (_previewRoot != null && GodotObject.IsInstanceValid(_previewRoot))
		{
			_previewRoot.Visible = false;
		}
	}

	private void BuildPreviewFromRigidBody(RigidBody3D sourceBody)
	{
		_loadedPreviewSource = sourceBody;

		foreach (Node child in _previewRoot.GetChildren())
		{
			child.QueueFree();
		}

		var previewMat = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			AlbedoColor = PreviewColor,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
		};

		float lowestY = float.MaxValue;
		bool hasBounds = false;

		// 1. Копируем визуальные меши для предпросмотра
		CopyMeshesRecursive(sourceBody, Transform3D.Identity, true, previewMat, ref lowestY, ref hasBounds);

		// 2. Уточняем нижнюю границу по физическому коллайдеру, чтобы RigidBody3D встал ровно на поверхность
		CollisionShape3D colShape = FindNodeRecursive<CollisionShape3D>(sourceBody);
		if (colShape != null && colShape.Shape != null)
		{
			Aabb shapeAabb = colShape.Shape.GetDebugMesh().GetAabb();
			float colBottom = (colShape.Transform * shapeAabb.Position).Y;
			if (colBottom < lowestY)
			{
				lowestY = colBottom;
				hasBounds = true;
			}
		}

		_bottomOffset = (hasBounds && lowestY < 0f) ? Mathf.Abs(lowestY) + 0.01f : 0.01f;
	}

	private void CopyMeshesRecursive(Node current, Transform3D parentTransform, bool isRoot, Material mat, ref float lowestY, ref bool hasBounds)
	{
		Transform3D currentTransform = parentTransform;
		if (!isRoot && current is Node3D node3D)
		{
			currentTransform = parentTransform * node3D.Transform;
		}

		if (current is MeshInstance3D meshInst && meshInst.Mesh != null)
		{
			hasBounds = true;
			Aabb aabb = meshInst.Mesh.GetAabb();
			float meshBottom = (currentTransform * aabb.Position).Y;
			if (meshBottom < lowestY) lowestY = meshBottom;

			var ghostMesh = new MeshInstance3D
			{
				Mesh = meshInst.Mesh,
				Transform = currentTransform,
				MaterialOverride = mat,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
			};
			_previewRoot.AddChild(ghostMesh);
		}

		foreach (Node child in current.GetChildren())
		{
			CopyMeshesRecursive(child, currentTransform, false, mat, ref lowestY, ref hasBounds);
		}
	}

	private void CalculateTargetPosition()
	{
		_lookRay.ForceRaycastUpdate();

		if (_lookRay.IsColliding())
		{
			Vector3 hitPoint = _lookRay.GetCollisionPoint();
			Vector3 hitNormal = _lookRay.GetCollisionNormal();
			_targetSpawnPos = hitPoint + (hitNormal * _bottomOffset);
		}
		else
		{
			Vector3 forwardDir = -Player.GlobalTransform.Basis.Z;
			forwardDir.Y = 0;
			forwardDir = forwardDir.Normalized();

			_targetSpawnPos = Player.GlobalPosition
				+ (forwardDir * AirSpawnDistance)
				+ (Vector3.Up * AirSpawnHeightOffset);
		}
	}

	// Перемещает физический RigidBody3D в нужные координаты, включает его и пробуждает физику
	private void PlacePhysicalObject()
	{
		SpawnPhysicalObject(TargetObject, _targetSpawnPos);

		TargetObject = null;
		ResetState();
	}

	private T FindNodeRecursive<T>(Node root) where T : Node
	{
		if (root is T match) return match;
		foreach (Node child in root.GetChildren())
		{
			T found = FindNodeRecursive<T>(child);
			if (found != null) return found;
		}
		return null;
	}
}
