using Godot;

/// <summary>
/// Управляемая лодка/корабль. Корпус — RigidBody3D; плавучесть, сопротивление воды и течение
/// считает WaterZone (Архимед по точкам коллайдеров). Этот скрипт добавляет только то, чего
/// у воды нет: винт (тяга), руль (момент), торможение, остойчивость и посадку игрока за штурвал.
///
/// Управление (когда игрок в HelmZone и нажал клавишу взаимодействия):
///   W / S — ход вперёд / тормоз, затем задний ход
///   A / D — руль влево / вправо (работает только на ходу — как у настоящего руля)
///   Space (BrakeAction) — резкое торможение
///   F (InteractAction)  — сесть за штурвал / покинуть штурвал
/// </summary>
public partial class BoatController : RigidBody3D
{
	[ExportGroup("Nodes")]
	[Export] public Area3D HelmZone;        // зона на палубе, где игрок может встать за штурвал
	[Export] public Node3D ThrusterPoint;   // точка приложения тяги (корма, чуть ниже ватерлинии)
	[Export] public Node3D PlayerSeat;      // куда встаёт рулевой (необязательно)
	[Export] public Label PromptLabel;      // готовая надпись-подсказка (необязательно)

	[ExportGroup("Interaction")]
	[Export] public StringName InteractAction = "interact";
	[Export] public Key FallbackInteractKey = Key.F; // используется, если у действия нет назначенной клавиши
	[Export(PropertyHint.Layers3DPhysics)] public uint PlayerLayerMask = 2; // слой игрока (CollisionLayer = 2)
	[Export] public bool ShowPrompt = true;

	[ExportGroup("Input Actions")]
	[Export] public string ForwardAction = "move_forward";
	[Export] public string BackAction = "move_back";
	[Export] public string BrakeAction = "jump";        // ручной тормоз; пустая строка — отключить
	[Export] public string SteerLeftAction = "move_left";
	[Export] public string SteerRightAction = "move_right";

	[ExportGroup("Propulsion (единицы — ускорение, м/с² на массу корпуса)")]
	[Export] public float EngineAcceleration = 18.0f;   // тяга винта на полном ходу
	[Export] public float MaxForwardSpeed = 5.5f;
	[Export] public float ReverseAcceleration = 9.0f;
	[Export] public float MaxReverseSpeed = 2.5f;
	[Export] public float BrakeDeceleration = 22.0f;
	[Export] public float StopThreshold = 0.25f;        // ниже этой скорости лодка считается стоящей
	[Export] public Vector3 ThrusterOffset = new Vector3(0.0f, -0.15f, 1.8f); // если ThrusterPoint не задан

	[ExportGroup("Steering")]
	[Export] public float RudderTorque = 4.0f;          // момент руля (м/с² на массу)
	[Export] public float SteerResponse = 5.0f;         // скорость перекладки руля (1/с)
	[Export] public float MinSteerSpeed = 0.35f;        // на меньшем ходу руль не действует
	[Export] public float ReverseSteerFactor = 0.5f;    // эффективность руля на заднем ходу

	[ExportGroup("Hull")]
	[Export] public float LateralDrag = 5.0f;           // гашение бокового сноса (киль)
	[Export] public float KeelDepth = 0.35f;            // на сколько ниже центра корпуса его нижняя точка (проверка «в воде»)

	[ExportGroup("Остойчивость (киль)")]
	// Центр масс в локальных координатах корпуса. Ниже центра корпуса (0, -0.28, 0) — как балласт в киле:
	// корпус сам стремится встать ровно, а винт/руль меньше «кувыркают» лодку.
	[Export] public Vector3 CenterOfMassOffset = new Vector3(0.0f, -0.28f, 0.0f);
	[Export] public float UprightStrength = 6.0f;       // момент выравнивания = Mass * strength * угол(рад)
	[Export] public float SoftTiltDegrees = 16.0f;      // до этого крена — мягко, дальше — жёсткий возврат
	[Export] public float HardTiltStrength = 60.0f;     // доп. жёсткость за пределом SoftTiltDegrees
	[Export] public float TiltDamping = 1.2f;           // гашение крена/тангажа (рыскание не трогаем)
	[Export] public float PitchDamping = 6.0f;          // доп. гашение продольной качки (нос вверх-вниз), 1/с
	[Export] public float MaxTiltRate = 1.2f;           // предел скорости крена/тангажа, рад/с (0 — выкл.)
	[Export] public float MaxTiltBrake = 30.0f;         // тормоз у предела скорости крена/тангажа (0 — только жёсткий порог)
	[Export] public float ThrustPitchUp = 0.0f;         // лёгкий подъём носа на разгоне (0 — выкл.)

	[ExportGroup("Driver")]
	[Export] public float FollowStrength = 18.0f;       // как жёстко игрок держится за палубу
	[Export] public float TurnFollowStrength = 14.0f;   // как быстро игрок доворачивается за корпусом

	[ExportGroup("Spawn")]
	[Export] public bool SnapToWaterOnStart = true;     // при старте поставить корпус на воду
	[Export] public float SpawnSink = 0.10f;            // на сколько центр корпуса ниже поверхности

	[ExportGroup("Диагностика")]
	[Export] public bool DebugLog = false;              // печатать наклон/скорость/регистрацию в воде раз в 0.5 с

	// --- Состояние ---
	public bool IsDriven => _driver != null && IsInstanceValid(_driver);
	public RigidBody3D Driver => IsDriven ? _driver : null;
	public bool HasPlayerInHelmZone => _playerInZone != null && IsInstanceValid(_playerInZone);

	private WaterZone _water;
	private float _waterSearchTimer;
	private RigidBody3D _playerInZone;
	private RigidBody3D _driver;
	private Vector3 _seatLocalOffset;
	private float _rudder;
	private bool _canReverse;
	private Label _prompt;
	private string _keyLabel = "F";
	private int _promptState = -1;
	private float _debugTimer;

	private const float MaxFollowStep = 0.6f; // ограничение «догоняющей» скорости игрока

	public override void _Ready()
	{
		if (HelmZone == null) HelmZone = GetNodeOrNull<Area3D>("HelmZone");
		if (ThrusterPoint == null) ThrusterPoint = GetNodeOrNull<Node3D>("ThrusterPoint");
		if (PlayerSeat == null) PlayerSeat = GetNodeOrNull<Node3D>("PlayerSeat");

		// Балласт в киле: центр масс ниже геометрического центра корпуса
		CenterOfMassMode = RigidBody3D.CenterOfMassModeEnum.Custom;
		CenterOfMass = CenterOfMassOffset;

		EnsureInteractAction();
		_keyLabel = ResolveKeyLabel();

		if (HelmZone != null)
		{
			HelmZone.CollisionMask |= PlayerLayerMask;
			HelmZone.Monitoring = true;
			HelmZone.BodyEntered += OnHelmZoneBodyEntered;
			HelmZone.BodyExited += OnHelmZoneBodyExited;
		}

		BuildPrompt();

		if (SnapToWaterOnStart) CallDeferred(nameof(SnapToWater));
		CallDeferred(nameof(ScanHelmZoneOverlaps));
	}

	// ------------------------------------------------------------------ ввод

	public override void _UnhandledInput(InputEvent @event)
	{
		if (@event.IsEcho() || !@event.IsActionPressed(InteractAction)) return;

		if (IsDriven)
		{
			ReleaseControl();
			GetViewport().SetInputAsHandled();
		}
		else if (HasPlayerInHelmZone)
		{
			TakeControl(_playerInZone);
			GetViewport().SetInputAsHandled();
		}
	}

	// ------------------------------------------------------------------ физика

	public override void _PhysicsProcess(double delta)
	{
		float dt = (float)delta;
		if (dt <= 0.0f) return;

		// Горизонтальные оси корпуса (без наклона от волн)
		Vector3 f = -GlobalTransform.Basis.Z; f.Y = 0.0f;
		Vector3 forward = f.LengthSquared() > 0.0001f ? f.Normalized() : Vector3.Forward;
		Vector3 r = GlobalTransform.Basis.X; r.Y = 0.0f;
		Vector3 right = r.LengthSquared() > 0.0001f ? r.Normalized() : Vector3.Right;

		float forwardSpeed = LinearVelocity.Dot(forward);
		float lateralSpeed = LinearVelocity.Dot(right);
		bool inWater = IsInWater();

		if (inWater)
		{
			// Киль: боковой снос гасим заметно сильнее, чем ход вдоль корпуса.
			if (LateralDrag > 0.0f && Mathf.Abs(lateralSpeed) > 0.01f)
				ApplyCentralForce(-right * (lateralSpeed * Mass * LateralDrag));

			// Остойчивость: жёсткое выравнивание корпуса + гашение крена/тангажа.
			ApplyStability();
		}

		if (DebugLog)
		{
			_debugTimer -= dt;
			if (_debugTimer <= 0.0f)
			{
				_debugTimer = 0.5f;
				float tiltDeg = Mathf.RadToDeg(Mathf.Acos(Mathf.Clamp(GlobalTransform.Basis.Y.Normalized().Dot(Vector3.Up), -1.0f, 1.0f)));
				float noseDeg = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(-GlobalTransform.Basis.Z.Y, -1.0f, 1.0f)));
				WaterZone w = ResolveWater();
				GD.Print($"[Boat] tilt={tiltDeg:F1}° nose={noseDeg:F1}° ang={AngularVelocity.Length():F2} рад/с v={forwardSpeed:F2} м/с " +
					$"inWater={inWater} registered={w != null && w.ContainsBody(this)} driven={IsDriven}");
			}
		}

		if (!IsDriven)
		{
			_rudder = Mathf.MoveToward(_rudder, 0.0f, SteerResponse * dt);
			UpdatePrompt();
			return;
		}

		// Руль: A/D, перекладка плавная
		float steerInput = Input.GetAxis(SteerRightAction, SteerLeftAction);
		_rudder = Mathf.MoveToward(_rudder, steerInput, SteerResponse * dt);

		if (inWater)
		{
			HandleThrottle(forward, forwardSpeed, dt);
			HandleRudder(forwardSpeed);
		}

		FollowDriver();
		UpdatePrompt();
	}

	private void HandleThrottle(Vector3 forward, float forwardSpeed, float dt)
	{
		bool wantsForward = Input.IsActionPressed(ForwardAction);
		bool wantsBack = Input.IsActionPressed(BackAction);
		bool wantsBrake = !string.IsNullOrEmpty(BrakeAction) && Input.IsActionPressed(BrakeAction);

		// Ручной тормоз (по умолчанию Space)
		if (wantsBrake)
		{
			ApplyBrake(forward, forwardSpeed, dt, BrakeDeceleration * 1.5f);
			_canReverse = false;
			return;
		}

		if (wantsForward)
		{
			_canReverse = false;

			if (forwardSpeed < -StopThreshold)
			{
				// Ещё идём назад — сначала гасим кормовой ход
				ApplyBrake(forward, forwardSpeed, dt, BrakeDeceleration);
			}
			else
			{
				// Тяга плавно сходит на нет у MaxForwardSpeed, чтобы не было рывка на пределе
				float band = Mathf.Max(0.5f, MaxForwardSpeed * 0.15f);
				float throttle = Mathf.Clamp((MaxForwardSpeed - forwardSpeed) / band, 0.0f, 1.0f);
				if (throttle > 0.0f) ApplyThrust(forward, Mass * EngineAcceleration * throttle, throttle);
			}
			return;
		}

		if (wantsBack)
		{
			if (forwardSpeed > StopThreshold)
			{
				// Идём вперёд — S работает как тормоз, реверс сразу не даём
				ApplyBrake(forward, forwardSpeed, dt, BrakeDeceleration);
				_canReverse = false;
			}
			else if (!_canReverse)
			{
				// Почти встали — только теперь разрешаем задний ход
				_canReverse = true;
			}
			else
			{
				float backSpeed = -forwardSpeed; // положительная скорость заднего хода
				float band = Mathf.Max(0.5f, MaxReverseSpeed * 0.2f);
				float throttle = Mathf.Clamp((MaxReverseSpeed - backSpeed) / band, 0.0f, 1.0f);
				if (throttle > 0.0f) ApplyThrust(-forward, Mass * ReverseAcceleration * throttle, -throttle);
			}
			return;
		}

		// Ничего не нажато — лодка сама тормозится о воду (LinearDrag в WaterZone)
		if (Mathf.Abs(forwardSpeed) <= StopThreshold) _canReverse = true;
	}

	/// <summary>
	/// Тяга винта. Приложена в плоскости центра масс (вертикальный рычаг обнулён) — иначе рычаг
	/// «корма ниже ЦМ» даёт паразитный тангаж, который на волне складывается с качкой и валит корпус.
	/// Небольшой подъём носа на разгоне задаётся отдельным моментом ThrustPitchUp.
	/// </summary>
	private void ApplyThrust(Vector3 direction, float force, float throttle)
	{
		Vector3 point = ThrusterPoint != null ? ThrusterPoint.GlobalPosition : ToGlobal(ThrusterOffset);
		Vector3 offset = point - ToGlobal(CenterOfMassOffset);
		offset.Y = 0.0f;
		ApplyForce(direction * force, offset);

		if (ThrustPitchUp > 0.0f && Mathf.Abs(throttle) > 0.0001f)
		{
			Vector3 rightAxis = GlobalTransform.Basis.X;
			rightAxis.Y = 0.0f;
			if (rightAxis.LengthSquared() > 0.0001f)
				ApplyTorque(-rightAxis.Normalized() * (Mass * ThrustPitchUp * throttle));
		}
	}

	private void ApplyBrake(Vector3 forward, float forwardSpeed, float dt, float deceleration)
	{
		float abs = Mathf.Abs(forwardSpeed);
		if (abs < 0.03f) return;

		// Не даём силе перебросить скорость через ноль за один шаг
		float used = Mathf.Min(deceleration, abs / Mathf.Max(dt, 0.0001f) * 0.9f);
		ApplyCentralForce(-forward * Mathf.Sign(forwardSpeed) * Mass * used);
	}

	private void HandleRudder(float forwardSpeed)
	{
		if (Mathf.Abs(_rudder) < 0.01f) return;

		float absSpeed = Mathf.Abs(forwardSpeed);
		if (absSpeed < MinSteerSpeed) return; // на месте руль не работает — нужен ход

		// Эффективность руля растёт с ходом и выходит на максимум к половине максимальной скорости
		float authority = Mathf.Clamp(absSpeed / Mathf.Max(0.01f, MaxForwardSpeed * 0.5f), 0.0f, 1.0f);
		// На заднем ходу руль перекладывает корму в обратную сторону, как у машины
		float direction = forwardSpeed >= 0.0f ? 1.0f : -ReverseSteerFactor;

		// Ось Y: положительный момент — поворот влево, поэтому минус
		ApplyTorque(Vector3.Up * (-_rudder * RudderTorque * Mass * authority * direction));
	}

	/// <summary>
	/// Остойчивость. Три момента:
	///  1) возврат в вертикаль: ось = up × worldUp (длина = sin угла), крутящий момент = Mass × strength × угол;
	///     за пределом SoftTiltDegrees жёсткость резко растёт (HardTiltStrength) — корпус не ложится на борт;
	///  2) гашение крена/тангажа по поперечной составляющей угловой скорости (рыскание не трогаем);
	///  3) отдельное, более сильное гашение продольной качки (PitchDamping): корпус длинный, момент инерции
	///     по тангажу в ~5 раз больше, чем по крену, а сопротивление воды то же — без этого нос раскачивается
	///     на волне почти без затухания (период ~0.9 с) и попадает в резонанс с волной на ходу.
	/// Плюс предел скорости крена/тангажа MaxTiltRate: у предела тормозим моментом (плавно), жёсткое
	/// ограничение скорости — только аварийная страховка на двойном пороге.
	/// </summary>
	private void ApplyStability()
	{
		Vector3 up = GlobalTransform.Basis.Y.Normalized();
		float tilt = Mathf.Acos(Mathf.Clamp(up.Dot(Vector3.Up), -1.0f, 1.0f)); // 0..π
		Vector3 tiltAxis = up.Cross(Vector3.Up);                               // длина = sin(tilt)

		Vector3 torque = Vector3.Zero;

		if (tiltAxis.LengthSquared() > 1e-8f && tilt > 0.0005f)
		{
			float soft = Mathf.DegToRad(Mathf.Clamp(SoftTiltDegrees, 1.0f, 89.0f));
			float hardSpan = Mathf.Max(0.05f, Mathf.Pi * 0.5f - soft);
			float strength = UprightStrength;
			if (tilt > soft) strength += HardTiltStrength * Mathf.Min(2.0f, (tilt - soft) / hardSpan);
			torque += tiltAxis.Normalized() * (Mass * strength * tilt);
		}

		// Поперечное вращение = всё, кроме вращения вокруг мировой вертикали (рыскание)
		Vector3 ang = AngularVelocity;
		Vector3 yawPart = Vector3.Up * ang.Dot(Vector3.Up);
		Vector3 tiltRate = ang - yawPart;

		if (TiltDamping > 0.0f)
			torque += -tiltRate * (Mass * TiltDamping);

		// Продольная качка: гасим отдельно и сильнее крена (по оси «право» корпуса)
		Vector3 pitchAxis = GlobalTransform.Basis.X.Normalized();
		float pitchRate = ang.Dot(pitchAxis);
		if (PitchDamping > 0.0f)
			torque += -pitchAxis * (pitchRate * Mass * PitchDamping);

		// У предела скорости крена/тангажа — плавный тормоз моментом (без ступеньки)
		float rate = tiltRate.Length();
		if (MaxTiltRate > 0.0f && MaxTiltBrake > 0.0f && rate > MaxTiltRate)
			torque += -tiltRate * (Mass * MaxTiltBrake * (rate - MaxTiltRate));

		if (torque != Vector3.Zero)
			ApplyTorque(torque);

		// Жёсткая страховка: только если скорость всё же превысила двойной порог (сильный удар)
		if (MaxTiltRate > 0.0f)
		{
			float hard = MaxTiltRate * 2.0f;
			if (rate > hard)
				AngularVelocity = yawPart + tiltRate * (hard / rate);
		}
	}

	// ------------------------------------------------------------------ игрок за штурвалом

	public void TakeControl(RigidBody3D player)
	{
		if (player == null || !IsInstanceValid(player)) return;
		if (_driver == player) return;
		if (_driver != null) ReleaseControl();

		_driver = player;
		_rudder = 0.0f;
		_canReverse = false;

		_seatLocalOffset = PlayerSeat != null ? ToLocal(PlayerSeat.GlobalPosition) : ToLocal(player.GlobalPosition);

		player.SetMeta("is_driving_boat", true);
		AddCollisionExceptionWith(player); // чтобы игрока не трясло о палубу при следовании

		Sleeping = false;
	}

	public void ReleaseControl()
	{
		if (_driver != null && IsInstanceValid(_driver))
		{
			RemoveCollisionExceptionWith(_driver);
			if (_driver.HasMeta("is_driving_boat")) _driver.RemoveMeta("is_driving_boat");
		}

		_driver = null;
		_rudder = 0.0f;
		_canReverse = false;
	}

	private void FollowDriver()
	{
		if (_driver == null || !IsInstanceValid(_driver))
		{
			ReleaseControl();
			return;
		}

		// Точка на палубе, где должен стоять рулевой
		Vector3 targetPoint = ToGlobal(_seatLocalOffset);

		// Скорость корпуса в этой точке (поступательная + вращательная)
		Vector3 boatPointVelocity = LinearVelocity + AngularVelocity.Cross(targetPoint - GlobalPosition);

		// Догоняющая поправка: держит игрока на месте, пока лодка качается и поворачивает
		Vector3 diff = (targetPoint - _driver.GlobalPosition).LimitLength(MaxFollowStep);
		_driver.LinearVelocity = boatPointVelocity + diff * FollowStrength;

		// Разворачиваем игрока вслед за корпусом — камера смотрит по ходу лодки
		float yawError = Mathf.AngleDifference(HeadingYaw(_driver.GlobalTransform.Basis), HeadingYaw(GlobalTransform.Basis));
		_driver.AngularVelocity = new Vector3(0.0f, yawError * TurnFollowStrength, 0.0f);
	}

	private static float HeadingYaw(Basis basis)
	{
		Vector3 f = -basis.Z;
		f.Y = 0.0f;
		return f.LengthSquared() > 0.0001f ? Mathf.Atan2(-f.X, -f.Z) : 0.0f;
	}

	// ------------------------------------------------------------------ зона штурвала

	private void OnHelmZoneBodyEntered(Node3D body)
	{
		if (body is not RigidBody3D rb || !rb.IsInGroup("player")) return;

		_playerInZone = rb;
	}

	private void OnHelmZoneBodyExited(Node3D body)
	{
		if (body is not RigidBody3D rb) return;

		if (_playerInZone == rb) _playerInZone = null;
		if (_driver == rb) ReleaseControl(); // выпал из зоны (спрыгнул) — управление снимается
	}

	private void ScanHelmZoneOverlaps()
	{
		if (HelmZone == null) return;
		foreach (Node3D body in HelmZone.GetOverlappingBodies())
			if (body is RigidBody3D rb) OnHelmZoneBodyEntered(rb);
	}

	// ------------------------------------------------------------------ вода

	private bool IsInWater()
	{
		WaterZone water = ResolveWater();
		if (water == null) return false;
		// Корпус зарегистрирован в зоне воды и его НИЖНЯЯ точка ниже поверхности (волны учитываются).
		// Раньше проверяли центр корпуса: при осадке ~0.1 м волна (±0.25 м) переключала флаг на каждом
		// гребне — вместе с ним на мгновения гас/возвращался руль, тяга и остойчивость.
		Vector3 keel = GlobalPosition - GlobalTransform.Basis.Y.Normalized() * KeelDepth;
		return water.ContainsBody(this) && water.GetSubmersion(keel) > 0.0f;
	}

	private WaterZone ResolveWater()
	{
		if (_water != null && IsInstanceValid(_water)) return _water;

		_water = null;
		// Если воды в сцене нет — не ищем её каждый физкадр, а раз в секунду
		_waterSearchTimer -= (float)GetPhysicsProcessDeltaTime();
		if (_waterSearchTimer > 0.0f) return null;
		_waterSearchTimer = 1.0f;

		Node root = GetTree().CurrentScene ?? GetTree().Root;
		_water = FindFirstOfType<WaterZone>(root);
		return _water;
	}

	private static T FindFirstOfType<T>(Node root) where T : Node
	{
		if (root is T match) return match;
		foreach (Node child in root.GetChildren())
		{
			T found = FindFirstOfType<T>(child);
			if (found != null) return found;
		}
		return null;
	}

	private void SnapToWater()
	{
		WaterZone water = ResolveWater();
		if (water == null) return;

		Vector3 p = GlobalPosition;
		GlobalPosition = new Vector3(p.X, water.GetSurfaceY(p) - SpawnSink, p.Z);
		LinearVelocity = Vector3.Zero;
		AngularVelocity = Vector3.Zero;
	}

	// ------------------------------------------------------------------ действие «interact» и подсказка

	private void EnsureInteractAction()
	{
		if (!InputMap.HasAction(InteractAction)) InputMap.AddAction(InteractAction);
		if (InputMap.ActionGetEvents(InteractAction).Count > 0) return;

		// В project.godot действие interact есть, но без клавиш — назначаем F на лету
		InputMap.ActionAddEvent(InteractAction, new InputEventKey { PhysicalKeycode = FallbackInteractKey });
	}

	private string ResolveKeyLabel()
	{
		foreach (InputEvent ev in InputMap.ActionGetEvents(InteractAction))
		{
			if (ev is InputEventKey key)
			{
				Key code = key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode;
				return OS.GetKeycodeString(code);
			}
		}
		return OS.GetKeycodeString(FallbackInteractKey);
	}

	private void BuildPrompt()
	{
		if (!ShowPrompt) return;

		if (PromptLabel != null)
		{
			_prompt = PromptLabel;
			return;
		}

		var layer = new CanvasLayer { Name = "BoatPromptLayer", Layer = 20 };
		AddChild(layer);

		_prompt = new Label { Name = "BoatPrompt", Visible = false };
		_prompt.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
		_prompt.OffsetLeft = -200;
		_prompt.OffsetRight = 200;
		_prompt.OffsetTop = -120;
		_prompt.OffsetBottom = -78;
		_prompt.HorizontalAlignment = HorizontalAlignment.Center;
		_prompt.AddThemeFontSizeOverride("font_size", 20);
		_prompt.AddThemeColorOverride("font_color", Colors.White);
		_prompt.AddThemeColorOverride("font_outline_color", Colors.Black);
		_prompt.AddThemeConstantOverride("outline_size", 6);
		_prompt.MouseFilter = Control.MouseFilterEnum.Ignore;
		layer.AddChild(_prompt);
	}

	private void UpdatePrompt()
	{
		if (_prompt == null) return;

		int state = IsDriven ? 2 : (HasPlayerInHelmZone ? 1 : 0);
		if (state == _promptState) return;
		_promptState = state;

		_prompt.Visible = state != 0;
		if (state == 2) _prompt.Text = $"[{_keyLabel}] покинуть штурвал";
		else if (state == 1) _prompt.Text = $"[{_keyLabel}] встать за штурвал";
	}
}
