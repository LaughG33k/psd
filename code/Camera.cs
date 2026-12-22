using Godot;

public partial class Camera : Camera3D
{
	[ExportCategory("Camera Look Settings")]
	[Export] public float MouseSensitivity = 0.003f;
	[Export] public float MinPitchDegrees = -85.0f;
	[Export] public float MaxPitchDegrees = 85.0f;

	[ExportCategory("Crosshair Settings")]
	[Export] public bool ShowCrosshair = true;
	[Export] public float CrosshairRadius = 3.0f;
	[Export] public Color CrosshairColor = Colors.White;

	[ExportCategory("Interaction Ray Settings")]
	[Export] public float RayLength = 5.0f; // Дистанция луча в метрах
	[Export(PropertyHint.Layers3DPhysics)] public uint RayCollisionMask = 1; // Слои, с которыми сталкивается луч

	// Публичная ссылка на луч, чтобы другие скрипты могли проверять, куда смотрит игрок
	public RayCast3D LookRay { get; private set; }

	private CrosshairDrawer _crosshairUI;

	public override void _Ready()
	{
		// 1. Создаем невидимый луч от центра камеры вперед
		SetupLookRay();

		// 2. Создаем точку-прицел в центре экрана
		if (ShowCrosshair)
		{
			SetupCrosshairUI();
		}
	}

	private void SetupLookRay()
	{
		LookRay = new RayCast3D
		{
			Name = "CameraLookRay",
			TargetPosition = new Vector3(0, 0, -RayLength), // В Godot направление вперед — это -Z
			CollisionMask = RayCollisionMask,
			Enabled = true,
			CollideWithAreas = true,
			CollideWithBodies = true
		};
		AddChild(LookRay);
	}

	private void SetupCrosshairUI()
	{
		// CanvasLayer гарантирует, что прицел всегда будет поверх 3D-мира
		var canvasLayer = new CanvasLayer { Name = "CrosshairLayer" };
		AddChild(canvasLayer);

		_crosshairUI = new CrosshairDrawer(CrosshairRadius, CrosshairColor);
		canvasLayer.AddChild(_crosshairUI);
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		VerticalLookHandler(@event);
	}

	// Метод улавливает движение мыши вверх-вниз и поворачивает камеру
	public void VerticalLookHandler(InputEvent @event)
	{
		if (@event is InputEventMouseMotion mouseMotion && Input.MouseMode == Input.MouseModeEnum.Captured)
		{
			RotateX(-mouseMotion.Relative.Y * MouseSensitivity);

			Vector3 currentRotation = Rotation;
			currentRotation.X = Mathf.Clamp(
				currentRotation.X,
				Mathf.DegToRad(MinPitchDegrees),
				Mathf.DegToRad(MaxPitchDegrees)
			);
			Rotation = currentRotation;
		}
	}

	// Удобный публичный метод: возвращает объект, на который направлен прицел (или null)
	public GodotObject GetLookTarget()
	{
		if (LookRay != null && LookRay.IsColliding())
		{
			return LookRay.GetCollider();
		}
		return null;
	}

	// Возвращает точную 3D-координату попадания луча в поверхность
	public Vector3 GetLookHitPoint()
	{
		if (LookRay != null && LookRay.IsColliding())
		{
			return LookRay.GetCollisionPoint();
		}
		return GlobalPosition + (-GlobalTransform.Basis.Z * RayLength);
	}

	// Внутренний легкий UI-узел, рисующий идеальный круглый пиксельный прицел в центре экрана
	private partial class CrosshairDrawer : Control
	{
		private readonly float _radius;
		private readonly Color _color;

		public CrosshairDrawer(float radius, Color color)
		{
			_radius = radius;
			_color = color;
			// Растягиваем Control на весь экран и отключаем перехват кликов мыши
			SetAnchorsPreset(LayoutPreset.FullRect);
			MouseFilter = MouseFilterEnum.Ignore;
		}

		public override void _Draw()
		{
			// Находим точный центр текущего окна и рисуем круг
			Vector2 screenCenter = GetViewportRect().Size * 0.5f;
			DrawCircle(screenCenter, _radius, _color);
		}
	}
}
