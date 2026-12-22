using Godot;

public partial class CannonMover : Node
{
	[ExportGroup("Nodes")]
	[Export] public RigidBody3D CannonBody;        // Корневой RigidBody3D пушки
	[Export] public Node3D FrontLeftWheelPivot;    // Поворотный узел левого переднего колеса
	[Export] public Node3D FrontRightWheelPivot;   // Поворотный узел правого переднего колеса

	[ExportGroup("Input Actions")]
	[Export] public string ForwardAction = "move_forward";   // Клавиша W
	[Export] public string BrakeAction = "move_back";        // Клавиша S (тормоз / задний ход)
	[Export] public string SteerLeftAction = "move_left";    // Клавиша A
	[Export] public string SteerRightAction = "move_right";  // Клавиша D

	[ExportGroup("Movement & Steering")]
	[Export] public float PushForce = 700.0f;          // Сила толкания вперед
	[Export] public float ReverseForce = 500.0f;       // Сила тяги назад
	[Export] public float BrakeForce = 1400.0f;        // Сила торможения
	[Export] public float MaxSpeed = 3.5f;             // Макс. скорость вперед (м/с)
	[Export] public float MaxReverseSpeed = 2.0f;      // Макс. скорость назад (м/с)
	[Export] public float StopThreshold = 0.08f;       // Порог скорости, ниже которого пушка считается стоящей
	[Export] public float MaxSteerAngleDeg = 35.0f;    // Макс. угол поворота передних колес
	[Export] public float SteerSpeedDeg = 90.0f;       // Скорость поворота колес (град/сек)
	[Export] public float TurnTorqueFactor = 2.2f;     // Коэффициент разворота корпуса при движении
	[Export] public float LateralGrip = 2.0f;          // Сцепление колес (гашение бокового сноса)

	public bool IsPushing { get; private set; } = false;

	private Node3D _pusherPlayer = null;
	private Vector3 _playerLocalOffset;
	private float _currentSteerAngleRad = 0.0f;
	private bool _canReverse = false; // Разрешен ли задний ход после полной остановки

	public override void _Ready()
	{
		if (CannonBody == null)
			CannonBody = GetParent<RigidBody3D>();
	}

	public void StartPushing(Node3D player)
	{
		if (IsPushing || player == null || CannonBody == null) return;

		_pusherPlayer = player;
		IsPushing = true;
		_canReverse = false;

		if (player is PhysicsBody3D playerBody)
			CannonBody.AddCollisionExceptionWith(playerBody);

		CannonBody.LinearVelocity = Vector3.Zero;
		CannonBody.AngularVelocity = Vector3.Zero;

		_playerLocalOffset = CannonBody.ToLocal(player.GlobalPosition);
		player.SetMeta("is_pushing_cannon", true);
	}

	public void StopPushing()
	{
		if (!IsPushing) return;

		if (_pusherPlayer != null && IsInstanceValid(_pusherPlayer))
		{
			if (_pusherPlayer.HasMeta("is_pushing_cannon"))
				_pusherPlayer.RemoveMeta("is_pushing_cannon");

			if (_pusherPlayer is PhysicsBody3D playerBody && CannonBody != null)
				CannonBody.RemoveCollisionExceptionWith(playerBody);
		}

		IsPushing = false;
		_canReverse = false;
		_pusherPlayer = null;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (CannonBody == null) return;
		float dt = (float)delta;

		Vector3 forwardDir = -CannonBody.GlobalTransform.Basis.Z;
		Vector3 rightDir = CannonBody.GlobalTransform.Basis.X;

		float forwardSpeed = CannonBody.LinearVelocity.Dot(forwardDir);
		float lateralSpeed = CannonBody.LinearVelocity.Dot(rightDir);

		// 1. Гасим боковое скольжение
		Vector3 antiSlideForce = -rightDir * lateralSpeed * CannonBody.Mass * LateralGrip;
		CannonBody.ApplyCentralForce(antiSlideForce);

		if (!IsPushing || _pusherPlayer == null || !IsInstanceValid(_pusherPlayer))
			return;

		// 2. Поворот передних колес (A / D)
		float steerInput = Input.GetAxis(SteerRightAction, SteerLeftAction);
		float targetSteerRad = steerInput * Mathf.DegToRad(MaxSteerAngleDeg);
		float steerStep = Mathf.DegToRad(SteerSpeedDeg) * dt;
		_currentSteerAngleRad = Mathf.MoveToward(_currentSteerAngleRad, targetSteerRad, steerStep);

		ApplyWheelSteerVisuals();

		// 3. Движение вперед (W), торможение и задний ход после остановки (S)
		bool isForwardPressed = Input.IsActionPressed(ForwardAction);
		bool isBrakePressed = Input.IsActionPressed(BrakeAction);

		if (isForwardPressed)
		{
			_canReverse = false; // При движении вперед блокируем мгновенный реверс

			// Если пушка катилась назад — сначала гасим скорость до нуля, потом разгоняем вперед
			if (forwardSpeed < -StopThreshold)
			{
				CannonBody.ApplyCentralForce(forwardDir * BrakeForce);
			}
			else if (forwardSpeed < MaxSpeed)
			{
				CannonBody.ApplyCentralForce(forwardDir * PushForce);
			}
		}
		else if (isBrakePressed)
		{
			if (forwardSpeed > StopThreshold)
			{
				// Пушка еще едет вперед — применяем тормоз и запрещаем задний ход
				_canReverse = false;
				CannonBody.ApplyCentralForce(-forwardDir * BrakeForce);
			}
			else if (!_canReverse)
			{
				// Скорость упала ниже порога: полностью фиксируем остановку и разрешаем реверс
				CannonBody.LinearVelocity = new Vector3(0, CannonBody.LinearVelocity.Y, 0);
				_canReverse = true;
			}
			else
			{
				// Пушка уже стояла на месте — плавно тянем её назад
				if (forwardSpeed > -MaxReverseSpeed)
				{
					CannonBody.ApplyCentralForce(-forwardDir * ReverseForce);
				}
			}
		}
		else
		{
			// Если ни W, ни S не нажаты, и пушка почти остановилась — разрешаем последующий реверс
			if (Mathf.Abs(forwardSpeed) <= StopThreshold)
			{
				_canReverse = true;
			}
		}

		// 4. Поворот лафета при движении (инвертируется при движении назад, как у настоящего транспорта)
		if (Mathf.Abs(forwardSpeed) > 0.1f && Mathf.Abs(_currentSteerAngleRad) > 0.01f)
		{
			float turnDirection = Mathf.Sign(forwardSpeed);
			float yawAngularVel = _currentSteerAngleRad * Mathf.Abs(forwardSpeed) * TurnTorqueFactor * turnDirection;
			CannonBody.AngularVelocity = new Vector3(0, yawAngularVel, 0);
		}
		else
		{
			CannonBody.AngularVelocity = new Vector3(
				0,
				Mathf.MoveToward(CannonBody.AngularVelocity.Y, 0, 15.0f * dt),
				0
			);
		}

		// 5. Игрок следует за пушкой
		UpdatePlayerPosition(forwardDir);
	}

	private void ApplyWheelSteerVisuals()
	{
		if (FrontLeftWheelPivot != null)
		{
			Vector3 rot = FrontLeftWheelPivot.Rotation;
			FrontLeftWheelPivot.Rotation = new Vector3(rot.X, _currentSteerAngleRad, rot.Z);
		}

		if (FrontRightWheelPivot != null)
		{
			Vector3 rot = FrontRightWheelPivot.Rotation;
			FrontRightWheelPivot.Rotation = new Vector3(rot.X, _currentSteerAngleRad, rot.Z);
		}
	}

	private void UpdatePlayerPosition(Vector3 cannonForward)
	{
		if (_pusherPlayer is RigidBody3D playerRb)
		{
			Vector3 targetGlobalPos = CannonBody.ToGlobal(_playerLocalOffset);
			Vector3 diff = targetGlobalPos - playerRb.GlobalPosition;

			float followStrength = 25.0f;
			playerRb.LinearVelocity = new Vector3(
				diff.X * followStrength,
				playerRb.LinearVelocity.Y,
				diff.Z * followStrength
			);
		}

		Vector3 lookDir = new Vector3(cannonForward.X, 0, cannonForward.Z);
		if (lookDir.LengthSquared() > 0.001f)
		{
			_pusherPlayer.LookAt(_pusherPlayer.GlobalPosition + lookDir, Vector3.Up);
		}
	}
}
