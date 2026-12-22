using Godot;
using System.Collections.Generic;

public partial class WaterZone : Area3D
{
	[ExportGroup("Wave Sync")]
	[Export] public MeshInstance3D WaterMesh;
	[Export] public float WaveSpeed = 1.2f, WaveHeight = 0.25f, WaveFrequency = 0.8f;

	[ExportGroup("Archimedes Physics")]
	[Export] public float WaterDensity = 15.0f;
	[Export] public float Gravity = 9.8f, LinearDrag = 3.5f, AngularDrag = 3.5f, DriftStrength = 1.8f;
	[Export] public Vector2 WaveDirection = new Vector2(1.0f, 0.8f);

	[ExportGroup("Player Buoyancy & Camera")]
	[Export(PropertyHint.Range, "0.4,0.85,0.01")] public float PlayerSubmersion = 0.72f;
	[Export] public float PlayerBuoyancySpeed = 14.0f;
	[Export] public CanvasLayer UnderwaterOverlay; // Ссылка на CanvasLayer с эффектом
	[Export] public bool MatchWaveSurfaceForCamera = true; // true = граница по волне, false = строго по верхней грани CollisionShape3D

	private class BodyData { public Vector3[] Points; public float Volume, Height; }
	private readonly Dictionary<RigidBody3D, BodyData> _bodies = new();
	private float _time, _baseWaterY;

	// Данные для отслеживания камеры игрока
	private RigidBody3D _playerBody;
	private Camera3D _playerCamera;
	private CollisionShape3D _waterCollider;
	private bool _isCameraUnderwater = false;

	public override void _Ready()
	{
		CollisionMask |= 2;

		BodyEntered += b => { if (b is RigidBody3D rb && !_bodies.ContainsKey(rb)) CallDeferred(MethodName.RegisterBody, rb); };
		BodyExited += b =>
		{
			if (b is RigidBody3D rb)
			{
				_bodies.Remove(rb);
				if (rb.IsInGroup("player"))
				{
					rb.SetMeta("in_water", false);
					rb.SetMeta("water_buoyancy_vel", 0.0f);
					_playerBody = null;
					_playerCamera = null;
					SetUnderwaterEffect(false);
				}
			}
		};

		WaterMesh ??= GetNodeOrNull<MeshInstance3D>("WaterMesh");
		_waterCollider ??= GetNodeOrNull<CollisionShape3D>("CollisionShape3D");
		UnderwaterOverlay ??= GetNodeOrNull<CanvasLayer>("UnderwaterOverlay");
		SetUnderwaterEffect(false);

		_baseWaterY = WaterMesh != null ? WaterMesh.GlobalPosition.Y : GlobalPosition.Y;

		if (WaterMesh?.GetActiveMaterial(0) is ShaderMaterial sm)
		{
			WaveSpeed = GetParam(sm, "wave_speed", WaveSpeed);
			WaveHeight = GetParam(sm, "wave_height", WaveHeight);
			WaveFrequency = GetParam(sm, "wave_frequency", WaveFrequency);
		}

		CallDeferred(MethodName.CheckInitialBodies);
	}

	private void CheckInitialBodies()
	{
		foreach (Node3D b in GetOverlappingBodies())
			if (b is RigidBody3D rb) RegisterBody(rb);
	}

	private void RegisterBody(RigidBody3D rb)
	{
		if (!IsInstanceValid(rb) || _bodies.ContainsKey(rb)) return;
		_bodies[rb] = AnalyzeShape(rb);


		if (rb.IsInGroup("player"))
		{
			// Реальное состояние воды выставит _PhysicsProcess по фактическому погружению ступней
			rb.SetMeta("in_water", false);
			_playerBody = rb;
			// Рекурсивно ищем активную камеру внутри игрока
			_playerCamera = FindCameraRecursive(rb) ?? GetViewport().GetCamera3D();
		}
	}

	private Camera3D FindCameraRecursive(Node root)
	{
		if (root is Camera3D cam) return cam;
		foreach (Node child in root.GetChildren())
		{
			var found = FindCameraRecursive(child);
			if (found != null) return found;
		}
		return null;
	}

	// Вычисляем верхнюю Y-координату коллайдера воды в мировых координатах
	private float GetColliderTopY()
	{
		if (_waterCollider != null && _waterCollider.Shape is BoxShape3D box)
		{
			float halfHeight = (box.Size.Y * Mathf.Abs(_waterCollider.GlobalBasis.Scale.Y)) * 0.5f;
			return _waterCollider.GlobalPosition.Y + halfHeight;
		}
		return _baseWaterY;
	}

	private void SetUnderwaterEffect(bool active)
	{
		if (_isCameraUnderwater == active) return;
		_isCameraUnderwater = active;
		if (UnderwaterOverlay != null)
		{
			UnderwaterOverlay.Visible = active;
		}
	}

	public override void _PhysicsProcess(double delta)
	{
		_time += (float)delta;
		if (WaterMesh?.GetActiveMaterial(0) is ShaderMaterial sm) sm.SetShaderParameter("custom_time", _time);

		// Проверяем погружение камеры игрока
		if (IsInstanceValid(_playerBody) && IsInstanceValid(_playerCamera))
		{
			Vector3 camPos = _playerCamera.GlobalPosition;
			float surfaceLimitY = MatchWaveSurfaceForCamera
				? (_baseWaterY + GetWaveY(camPos.X, camPos.Z, _time))
				: GetColliderTopY();

			// Если камера ниже верхней точки коллайдера (или волны) — включаем эффект, выше — выключаем
			SetUnderwaterEffect(camPos.Y < surfaceLimitY);
		}
		else if (_isCameraUnderwater)
		{
			SetUnderwaterEffect(false);
		}

		Vector2 dir = WaveDirection.Normalized();
		Vector3 drift = new Vector3(dir.X, 0, dir.Y) * DriftStrength;
		List<RigidBody3D> toRemove = null;

		foreach (var (body, data) in _bodies)
		{
			if (!IsInstanceValid(body)) { (toRemove ??= new()).Add(body); continue; }
			body.Sleeping = false;

			float volPerPt = data.Volume / data.Points.Length, submergedSum = 0f;
			bool isPlayer = body.IsInGroup("player");

			foreach (Vector3 pt in data.Points)
			{
				Vector3 wPt = body.ToGlobal(pt);
				float depth = (_baseWaterY + GetWaveY(wPt.X, wPt.Z, _time)) - wPt.Y;
				if (depth > 0f)
				{
					float frac = Mathf.Clamp(depth / data.Height, 0f, 1f);
					submergedSum += frac;
					if (!isPlayer)
						body.ApplyForce(Vector3.Up * (WaterDensity * Gravity * volPerPt * frac), wPt - body.GlobalPosition);
				}
			}

			float ratio = submergedSum / data.Points.Length;
			if (isPlayer)
			{
				// Вода действует на игрока только когда его ступни реально ниже поверхности.
				// Стоит на палубе/берегу выше воды -> ratio = 0 -> in_water = false, обычная ходьба.
				// Никаких внешних меток-«выключателей» (on_boat и т.п.) — залипнуть нечему.
				body.SetMeta("in_water", ratio > 0.001f);
				body.SetMeta("water_buoyancy_vel", (ratio - PlayerSubmersion) * PlayerBuoyancySpeed);
			}
			else if (ratio > 0f)
			{
				float drag = ratio * Mathf.Sqrt(data.Volume) * body.Mass;
				body.ApplyCentralForce(-body.LinearVelocity * LinearDrag * drag + drift * ratio * body.Mass);
				body.ApplyTorque(-body.AngularVelocity * AngularDrag * drag);
			}
		}
		toRemove?.ForEach(b => _bodies.Remove(b));
	}

	// ==================== Публичный API для лодок, кораблей, буёв и т.п. ====================

	/// <summary>Y-координата поверхности воды (с учётом волны) в данной точке мира.</summary>
	public float GetSurfaceY(Vector3 worldPosition) => _baseWaterY + GetWaveY(worldPosition.X, worldPosition.Z, _time);

	/// <summary>Глубина погружения точки: положительное значение — точка под поверхностью воды.</summary>
	public float GetSubmersion(Vector3 worldPosition) => GetSurfaceY(worldPosition) - worldPosition.Y;

	/// <summary>Находится ли точка внутри объёма воды и ниже её поверхности.</summary>
	public bool IsPointInWater(Vector3 worldPosition)
	{
		if (GetSubmersion(worldPosition) <= 0f) return false;

		if (_waterCollider != null && _waterCollider.Shape is BoxShape3D box)
		{
			Vector3 local = _waterCollider.GlobalTransform.AffineInverse() * worldPosition;
			Vector3 half = box.Size * 0.5f;
			if (Mathf.Abs(local.X) > half.X || Mathf.Abs(local.Z) > half.Z) return false;
		}
		return true;
	}

	/// <summary>Зарегистрировано ли тело в этой зоне (оно физически плавает: выталкивание, сопротивление, течение).</summary>
	public bool ContainsBody(RigidBody3D body) => body != null && _bodies.ContainsKey(body);

	private BodyData AnalyzeShape(RigidBody3D body)
	{
		Aabb aabb = new();
		bool init = false;
		float vol = 0f;

		foreach (Node n in body.GetChildren())
		{
			if (n is not CollisionShape3D cs || cs.Shape == null || cs.Disabled) continue;
			Vector3 s = cs.Scale.Abs();
			float sv = s.X * s.Y * s.Z;
			Aabb raw = cs.Shape.GetDebugMesh().GetAabb();
			Aabb local = new(cs.Position + raw.Position * s, raw.Size * s);
			aabb = init ? aabb.Merge(local) : local;
			init = true;

			vol += cs.Shape switch
			{
				BoxShape3D b => b.Size.X * b.Size.Y * b.Size.Z * sv,
				SphereShape3D sp => 4.18879f * Mathf.Pow(sp.Radius, 3) * sv,
				CapsuleShape3D cp => (4.18879f * Mathf.Pow(cp.Radius, 3) + Mathf.Pi * cp.Radius * cp.Radius * Mathf.Max(0f, cp.Height - 2f * cp.Radius)) * sv,
				CylinderShape3D cy => Mathf.Pi * cy.Radius * cy.Radius * cy.Height * sv,
				_ => local.Size.X * local.Size.Y * local.Size.Z * 0.65f
			};
		}

		if (!init)
		{
			bool isPlayer = body.IsInGroup("player");
			aabb = isPlayer ? new(new(-0.4f, 0f, -0.4f), new(0.8f, 1.8f, 0.8f)) : new(new(-0.5f, -0.5f, -0.5f), Vector3.One);
			vol = isPlayer ? 0.77f : 1f;
		}

		Vector3 min = aabb.Position, max = aabb.Position + aabb.Size, c = aabb.GetCenter();
		float y = body.IsInGroup("player") ? min.Y : min.Y + aabb.Size.Y * 0.25f;
		float mx = aabb.Size.X * 0.15f, mz = aabb.Size.Z * 0.15f;

		return new BodyData
		{
			Volume = Mathf.Max(vol, 0.01f),
			Height = Mathf.Max(aabb.Size.Y, 0.1f),
			Points = new Vector3[] { new(min.X + mx, y, min.Z + mz), new(max.X - mx, y, min.Z + mz), new(min.X + mx, y, max.Z - mz), new(max.X - mx, y, max.Z - mz), new(c.X, y, c.Z) }
		};
	}

	private float GetWaveY(float x, float z, float t) =>
		(Mathf.Sin(x * WaveFrequency + t * WaveSpeed) * Mathf.Cos(z * WaveFrequency * 0.8f + t * WaveSpeed * 0.9f)
		+ Mathf.Sin((x * 0.7f - z * 0.7f) * WaveFrequency * 1.4f + t * WaveSpeed * 1.3f) * 0.5f) * WaveHeight;

	private static float GetParam(ShaderMaterial m, string name, float def) =>
		m.GetShaderParameter(name) is { VariantType: not Variant.Type.Nil } v ? (float)v : def;
}
