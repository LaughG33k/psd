using Godot;

/// <summary>
/// Управляемая лодка/корабль. Корпус — RigidBody3D; плавучесть, сопротивление воды и течение
/// считает WaterZone (Архимед по точкам коллайдеров). Этот скрипт добавляет только то, чего
/// у воды нет: винт (тяга), руль (момент), торможение и посадку игрока за штурвал.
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
	[Export] public float UprightStrength = 2.0f;       // доп. выравнивание корпуса (0 — выключить)

	[ExportGroup("Driver")]
	[Export] public float FollowStrength = 18.0f;       // как жёстко игрок держится за палубу
	[Export] public float TurnFollowStrength = 14.0f;   // как быстро игрок доворачивается за корпусом

	[ExportGroup("Spawn")]
	[Export] public bool SnapToWaterOnStart = true;     // при старте поставить корпус на воду
	[Export] public float SpawnSink = 0.10f;            // на сколько центр корпуса ниже поверхности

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

	private const float MaxFollowStep = 0.6f; // ограничение «догоняющей» скорости игрока

	public override void _Ready()
	{
		if (HelmZone == null) HelmZone = GetNodeOrNull<Area3D>("HelmZone");
		if (ThrusterPoint == null) ThrusterPoint = GetNodeOrNull<Node3D>("ThrusterPoint");
		if (PlayerSeat == null) PlayerSeat = GetNodeOrNull<Node3D>("PlayerSeat");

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

			// Мягкое самовыравнивание: страховка, чтобы волна не положила лодку на борт.
			if (UprightStrength > 0.0f)
			{
				Vector3 up = GlobalTransform.Basis.Y.Normalized();
				ApplyTorque(up.Cross(Vector3.Up) * (UprightStrength * Mass));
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
				if (throttle > 0.0f) ApplyThrust(forward, Mass * EngineAcceleration * throttle);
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
				if (throttle > 0.0f) ApplyThrust(-forward, Mass * ReverseAcceleration * throttle);
			}
			return;
		}

		// Ничего не нажато — лодка сама тормозится о воду (LinearDrag в WaterZone)
		if (Mathf.Abs(forwardSpeed) <= StopThreshold) _canReverse = true;
	}

	private void ApplyThrust(Vector3 direction, float force)
	{
		Vector3 point = ThrusterPoint != null ? ThrusterPoint.GlobalPosition : ToGlobal(ThrusterOffset);
		// Тяга приложена в корме и ниже центра масс: корпус естественно поднимает нос
		ApplyForce(direction * force, point - GlobalPosition);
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
		// Корпус зарегистрирован в зоне воды и центр корпуса ниже поверхности (волны учитываются)
		return water.ContainsBody(this) && water.GetSubmersion(GlobalPosition) > 0.0f;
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
