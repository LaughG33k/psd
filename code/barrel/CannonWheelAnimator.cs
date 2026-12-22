using Godot;

public partial class CannonWheelAnimator : Node3D
{
	[ExportGroup("Wheel Nodes")]
	[Export] public Node3D[] Wheels; // Массив всех 4 мешей колес

	[ExportGroup("Wheel Settings")]
	[Export] public float WheelRadius = 0.25f; // Радиус колеса в метрах

	private RigidBody3D _cannonBody;

	public override void _Ready()
	{
		// Получаем корневой RigidBody3D пушки (родитель узла WheelsVisuals)
		_cannonBody = GetParent<RigidBody3D>();
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_cannonBody == null || Wheels == null || WheelRadius <= 0.001f) return;

		// Вычисляем скорость движения пушки строго вперед/назад (вдоль -Z)
		Vector3 forwardDir = -_cannonBody.GlobalTransform.Basis.Z;
		float forwardSpeed = _cannonBody.LinearVelocity.Dot(forwardDir);

		// Вычисляем угол поворота за кадр физики без проскальзывания
		float angularStep = -(forwardSpeed * (float)delta) / WheelRadius;

		foreach (Node3D wheel in Wheels)
		{
			if (wheel != null)
			{
				// Вращаем каждый меш вокруг его локальной оси X
				wheel.RotateObjectLocal(Vector3.Right, angularStep);
			}
		}
	}
}
