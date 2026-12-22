using Godot;

/// <summary>
/// Плавание игрока в воде: гашение гравитации, плавучесть от WaterZone, ход по горизонтали,
/// ныряние (DiveAction, по умолчанию crouch), всплытие (SurfaceAction, по умолчанию jump),
/// а у самой поверхности — короткий выпрыг (хоп), чтобы выбраться на берег или палубу.
/// Вызывается из PlayerController в ветке in_water.
/// </summary>
public class PlayerMovementInWater
{
	// Горизонтальный ход (синхронизируется из экспортов PlayerController)
	public float SwimSpeed { get; set; } = 2.6f;
	public float WaterAcceleration { get; set; } = 12.5f;
	public float WaterDeceleration { get; set; } = 8.0f;

	// Вертикаль
	public float DiveSpeed { get; set; } = 2.4f;               // скорость ныряния, м/с вниз
	public float SurfaceSpeed { get; set; } = 2.8f;            // скорость всплытия, м/с вверх
	public float VerticalAcceleration { get; set; } = 25.0f;   // как быстро набирается вертикальная скорость

	// Выпрыгивание из воды у поверхности (Space, когда игрок уже не под водой)
	public float SurfaceHopSpeed { get; set; } = 3.4f;         // скорость подъёма во время выпрыга, м/с
	public float SurfaceHopTime { get; set; } = 0.5f;          // сколько держится подъём, с
	public float SurfaceHopMaxBuoyancy { get; set; } = 1.0f;   // глубже этого — Space работает как обычное всплытие

	// Подъём за выпрыг ≈ Speed * Time - Speed² / (2 * VerticalAcceleration):
	// по умолчанию 3.4 * 0.5 - 0.23 ≈ 1.47 м от уровня плавания (ступни выходят из воды).

	public string DiveAction { get; set; } = "crouch";
	public string SurfaceAction { get; set; } = "jump";

	private readonly RigidBody3D _body;
	private float _hopLeft = 0f; // > 0 — идёт выпрыг

	public PlayerMovementInWater(RigidBody3D body)
	{
		_body = body;
	}

	/// <summary>Доля погружения игрока 0..1 (0 — ступни на поверхности, 1 — с головой). Ставит WaterZone.</summary>
	public float Submersion => _body.HasMeta("water_submersion_ratio")
		? _body.GetMeta("water_submersion_ratio").AsSingle()
		: 0f;

	/// <summary>Сбросить незаконченный выпрыг (игрок вышел из воды или управление забрали).</summary>
	public void CancelHop()
	{
		_hopLeft = 0f;
	}

	/// <param name="surfaceRequested">Space нажали в этом физкадре (флаг из PlayerController).</param>
	public void ProcessWaterMovement(PhysicsDirectBodyState3D state, Vector3 moveDirection, bool isGrounded, bool surfaceRequested = false)
	{
		// Компенсируем гравитацию, чтобы она не тянула игрока на дно
		state.ApplyCentralForce(-state.TotalGravity * _body.Mass);

		Vector3 currentVel = state.LinearVelocity;
		Vector3 moveDir = moveDirection.Normalized();

		// Плавучесть от WaterZone: > 0 — игрок глубже уровня плавания (тянет вверх),
		// < 0 — мельче (тянет вниз), 0 — равновесие (PlayerSubmersion).
		float buoyancy = _body.HasMeta("water_buoyancy_vel") ? _body.GetMeta("water_buoyancy_vel").AsSingle() : 0f;

		// Стоя на дне/палубе, вниз не тянем: иначе игрока вжимает в опору и он не может оттолкнуться
		if (isGrounded && buoyancy < 0f) buoyancy = 0f;

		bool wantsDive = Input.IsActionPressed(DiveAction);
		bool wantsSurface = Input.IsActionPressed(SurfaceAction) || surfaceRequested;

		// --- Выпрыг у поверхности ---
		// Space, когда игрок уже не под водой (уровень плавания или мелководье с опорой под ногами):
		// короткий рывок вверх. Глубже (buoyancy > SurfaceHopMaxBuoyancy) Space — обычное быстрое всплытие.
		if (surfaceRequested && buoyancy <= SurfaceHopMaxBuoyancy && _hopLeft <= 0f)
		{
			_hopLeft = SurfaceHopTime;
		}
		if (wantsDive)
		{
			_hopLeft = 0f; // нырнул — выпрыг гасим
		}

		float targetVerticalVel;
		if (_hopLeft > 0f)
		{
			_hopLeft -= state.Step;
			targetVerticalVel = SurfaceHopSpeed;
		}
		else if (wantsDive)
		{
			// Ныряние. На дне (isGrounded) давить вниз некуда — держим 0
			targetVerticalVel = isGrounded ? 0f : -DiveSpeed;
		}
		else if (wantsSurface && buoyancy > SurfaceHopMaxBuoyancy)
		{
			// Глубоко под водой: Space — быстрое всплытие к уровню плавания
			targetVerticalVel = Mathf.Max(buoyancy, SurfaceSpeed);
		}
		else
		{
			targetVerticalVel = buoyancy;
		}

		currentVel.Y = Mathf.MoveToward(currentVel.Y, targetVerticalVel, VerticalAcceleration * state.Step);

		if (moveDir != Vector3.Zero)
		{
			Vector3 targetHoriz = moveDir * SwimSpeed;
			currentVel.X = Mathf.MoveToward(currentVel.X, targetHoriz.X, WaterAcceleration * state.Step);
			currentVel.Z = Mathf.MoveToward(currentVel.Z, targetHoriz.Z, WaterAcceleration * state.Step);
		}
		else
		{
			currentVel.X = Mathf.MoveToward(currentVel.X, 0.0f, WaterDeceleration * state.Step);
			currentVel.Z = Mathf.MoveToward(currentVel.Z, 0.0f, WaterDeceleration * state.Step);
		}

		state.LinearVelocity = currentVel;
	}
}
