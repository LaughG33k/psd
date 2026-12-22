using Godot;

public partial class PlayerController : RigidBody3D
{
	[Export] public RigidBody3D Player;

	[ExportCategory("Auto-Setup Player Dimensions")]
	[Export] public float PlayerHeight = 1.8f; // Полный рост игрока в метрах
	[Export] public float PlayerRadius = 0.4f; // Радиус капсулы игрока

	[ExportCategory("Movement Settings")]
	[Export] public float MoveSpeed = 6.0f;
	[Export] public float CrouchSpeed = 3.0f;
	[Export] public float Acceleration = 50.0f;
	[Export] public float Deceleration = 40.0f;
	[Export] public float JumpImpulse = 6.5f;

	[ExportCategory("Crouch Settings")]
	[Export] public Node3D CameraPivot; // Если оставить пустым, скрипт сам найдет дочернюю Camera3D
	[Export] public float CrouchHeightRatio = 0.65f; // Уменьшение высоты на 35%
	[Export] public float CrouchTransitionSpeed = 12.0f;

	[ExportCategory("Slopes & Camera")]
	[Export] public float MaxSlopeAngle = 45.0f;
	[Export] public float MouseSensitivity = 0.003f;

	// Ссылки на автоматически созданные узлы
	private CollisionShape3D _playerCollider;
	private CapsuleShape3D _capsuleShape;
	private Area3D _groundDetector;
	private Area3D _ceilingDetector;

	private float _targetYaw = 0.0f;
	private Vector3 _moveDirection = Vector3.Zero;
	private bool _jumpRequested = false;

	private bool _isCrouching = false;
	private float _standingHeight;
	private float _standingColliderY;
	private float _standingCameraY;

	private SceneNodeFinder _scNodeFinder;
	private Node3D _wrldActions;

	public override void _Ready()
	{

		AddToGroup("player");
		
		_scNodeFinder = new SceneNodeFinder(this);

		_wrldActions = _scNodeFinder.GetNode3D("WorldActions");

		if (_wrldActions == null) {
			return;
		}

		


		if (Player == null) Player = this;

		_targetYaw = Player.Rotation.Y;
		Input.MouseMode = Input.MouseModeEnum.Captured;

		// 1. Автоматически настраиваем физику самого RigidBody3D
		SetupRigidBodyPhysics();

		// 2. Автоматически создаем или настраиваем основной коллайдер и сенсоры
		SetupCollidersAndDetectors();

		// 3. Автоматически находим камеру, если она не привязана в инспекторе
		if (CameraPivot == null)
		{
			CameraPivot = GetNodeOrNull<Camera3D>("Camera3D");
		}
		if (CameraPivot != null)
		{
			_standingCameraY = CameraPivot.Position.Y;
		}
	}

	private void SetupRigidBodyPhysics()
	{
		CanSleep = false;
		ContactMonitor = true;
		MaxContactsReported = 8;

		// Блокируем заваливание на бок (X и Z), оставляя Y свободным для поворота мышью
		AxisLockAngularX = true;
		AxisLockAngularZ = true;
		AxisLockAngularY = false;

		// Назначаем физический материал без трения, чтобы не цепляться за стены
		if (PhysicsMaterialOverride == null)
		{
			PhysicsMaterialOverride = new PhysicsMaterial { Friction = 0.0f };
		}

		// Игрок находится на 2-м слое и сталкивается с 1-м слоем (окружение)
		CollisionLayer = 2;
		CollisionMask = 1;
	}

	private void SetupCollidersAndDetectors()
	{
		// Ищем существующий CollisionShape3D или создаем новый
		_playerCollider = GetNodeOrNull<CollisionShape3D>("CollisionShape3D");
		if (_playerCollider == null)
		{
			_playerCollider = new CollisionShape3D { Name = "PlayerCollider" };
			AddChild(_playerCollider);
		}

		if (_playerCollider.Shape is CapsuleShape3D existingCapsule)
		{
			_capsuleShape = (CapsuleShape3D)existingCapsule.Duplicate();
			PlayerHeight = _capsuleShape.Height;
			PlayerRadius = _capsuleShape.Radius;
		}
		else
		{
			_capsuleShape = new CapsuleShape3D
			{
				Height = PlayerHeight,
				Radius = PlayerRadius
			};
			// Ставим центр капсулы так, чтобы ноги находились ровно в Y = 0
			_playerCollider.Position = new Vector3(0, PlayerHeight * 0.5f, 0);
		}

		_playerCollider.Shape = _capsuleShape;
		_standingHeight = _capsuleShape.Height;
		_standingColliderY = _playerCollider.Position.Y;

		// Вычисляем нижнюю и верхнюю Y-координаты капсулы
		float bottomY = _standingColliderY - (_standingHeight * 0.5f);
		float topY = _standingColliderY + (_standingHeight * 0.5f);

		// --- Создаем GroundDetector (Area3D под ногами) ---
		_groundDetector = new Area3D
		{
			Name = "GroundDetector",
			CollisionLayer = 0, // Никому не мешает
			CollisionMask = 1   // Видит только 1-й слой (пол/землю), игнорируя самого игрока
		};
		AddChild(_groundDetector);

		var groundShape = new CollisionShape3D
		{
			Shape = new CylinderShape3D
			{
				Height = 0.14f,
				Radius = PlayerRadius * 0.85f // Чуть уже капсулы, чтобы не цеплять стены
			},
			Position = new Vector3(0, bottomY, 0)
		};
		_groundDetector.AddChild(groundShape);

		// --- Создаем CeilingDetector (Area3D над головой в зоне приседа) ---
		float crouchDrop = _standingHeight * (1.0f - CrouchHeightRatio); // Те самые 35% высоты

		_ceilingDetector = new Area3D
		{
			Name = "CeilingDetector",
			CollisionLayer = 0,
			CollisionMask = 1
		};
		AddChild(_ceilingDetector);

		var ceilingShape = new CollisionShape3D
		{
			Shape = new CylinderShape3D
			{
				Height = crouchDrop,
				Radius = PlayerRadius * 0.85f
			},
			// Размещаем цилиндр ровно в той зоне, которую освобождает голова при приседании
			Position = new Vector3(0, topY - (crouchDrop * 0.5f), 0)
		};
		_ceilingDetector.AddChild(ceilingShape);
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		MouseLookHandler(@event);

		if (@event.IsActionPressed("ui_cancel"))
		{
			Input.MouseMode = Input.MouseMode == Input.MouseModeEnum.Captured
				? Input.MouseModeEnum.Visible
				: Input.MouseModeEnum.Captured;
		}
	}

	public override void _PhysicsProcess(double delta)
	{

		if (HasMeta("is_pushing_cannon")) return;

		
		_moveDirection = Vector3.Zero;
		InputHandler();
		Crouch((float)delta);
	}

	public override void _IntegrateForces(PhysicsDirectBodyState3D state)
	{
		if (HasMeta("is_pushing_cannon")) return;
		// 1. Поворот мышью через физику
		float angleDiff = Mathf.AngleDifference(Player.Rotation.Y, _targetYaw);
		Vector3 angVel = state.AngularVelocity;
		angVel.X = 0;
		angVel.Z = 0;
		angVel.Y = angleDiff / state.Step;
		state.AngularVelocity = angVel;

		// 2. Проверка земли и нормали склона
		bool isGrounded = IsOnGroundArea();
		Vector3 floorNormal = GetFloorNormal(state);

		// 3. Движение по плоскости и склонам
		Vector3 currentVel = state.LinearVelocity;
		Vector3 moveDir = _moveDirection.Normalized();
		float currentMaxSpeed = _isCrouching ? CrouchSpeed : MoveSpeed;

		if (isGrounded)
		{
			Vector3 slopeDirection = moveDir.Slide(floorNormal).Normalized();

			if (moveDir != Vector3.Zero)
			{
				Vector3 targetVel = slopeDirection * currentMaxSpeed;
				currentVel = currentVel.MoveToward(targetVel, Acceleration * state.Step);
			}
			else
			{
				currentVel = currentVel.MoveToward(Vector3.Zero, Deceleration * state.Step);
				state.ApplyCentralForce(-state.TotalGravity * Mass);
			}
		}
		else
		{
			if (moveDir != Vector3.Zero)
			{
				Vector3 targetHoriz = moveDir * currentMaxSpeed;
				currentVel.X = Mathf.MoveToward(currentVel.X, targetHoriz.X, (Acceleration * 0.5f) * state.Step);
				currentVel.Z = Mathf.MoveToward(currentVel.Z, targetHoriz.Z, (Acceleration * 0.5f) * state.Step);
			}
		}

		state.LinearVelocity = currentVel;

		// 4. Прыжок
		if (_jumpRequested && isGrounded && !HasCeilingAbove())
		{
			Jump();
		}
		_jumpRequested = false;
	}

	private bool IsOnGroundArea()
	{
		return _groundDetector != null && _groundDetector.GetOverlappingBodies().Count > 0;
	}

	private bool HasCeilingAbove()
	{
		return _ceilingDetector != null && _ceilingDetector.GetOverlappingBodies().Count > 0;
	}

	private Vector3 GetFloorNormal(PhysicsDirectBodyState3D state)
	{
		Vector3 bestNormal = Vector3.Up;
		float smallestAngle = MaxSlopeAngle;

		for (int i = 0; i < state.GetContactCount(); i++)
		{
			Vector3 normal = state.GetContactLocalNormal(i);
			float angle = Mathf.RadToDeg(normal.AngleTo(Vector3.Up));
			if (angle <= smallestAngle)
			{
				smallestAngle = angle;
				bestNormal = normal;
			}
		}
		return bestNormal;
	}

	public void Crouch(float delta)
	{
		if (_capsuleShape == null) return;

		if (Input.IsActionPressed("crouch"))
		{
			_isCrouching = true;
		}
		else if (_isCrouching && !HasCeilingAbove())
		{
			_isCrouching = false;
		}

		float targetHeight = _isCrouching ? _standingHeight * CrouchHeightRatio : _standingHeight;
		_capsuleShape.Height = Mathf.Lerp(_capsuleShape.Height, targetHeight, CrouchTransitionSpeed * delta);

		float heightDifference = _standingHeight - _capsuleShape.Height;
		Vector3 colPos = _playerCollider.Position;
		colPos.Y = _standingColliderY - (heightDifference * 0.5f);
		_playerCollider.Position = colPos;

		if (CameraPivot != null)
		{
			Vector3 camPos = CameraPivot.Position;
			camPos.Y = _standingCameraY - heightDifference;
			CameraPivot.Position = camPos;
		}
	}

	public void MouseLookHandler(InputEvent @event)
	{
		if (@event is InputEventMouseMotion mouseMotion && Input.MouseMode == Input.MouseModeEnum.Captured)
		{
			_targetYaw -= mouseMotion.Relative.X * MouseSensitivity;
		}
	}

	public void InputHandler()
	{
		if (Input.IsActionPressed("move_forward")) MoveForward();
		if (Input.IsActionPressed("move_back")) MoveBack();
		if (Input.IsActionPressed("move_right")) MoveRight();
		if (Input.IsActionPressed("move_left")) MoveLeft();
		if (Input.IsActionJustPressed("jump")) _jumpRequested = true;
	}

	public void MoveForward() => _moveDirection += -Player.GlobalTransform.Basis.Z;
	public void MoveBack() => _moveDirection += Player.GlobalTransform.Basis.Z;
	public void MoveRight() => _moveDirection += Player.GlobalTransform.Basis.X;
	public void MoveLeft() => _moveDirection += -Player.GlobalTransform.Basis.X;

	public void Jump()
	{
		Player.ApplyCentralImpulse(Vector3.Up * JumpImpulse);
	}
}
