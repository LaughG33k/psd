using Godot;

public class PlayerMovementInWater
{
    public float SwimSpeed { get; set; } = 2.6f;
    public float DiveSpeed { get; set; } = 2.4f;
    public float SurfaceSpeed { get; set; } = 2.8f;
    public float WaterAcceleration { get; set; } = 12.5f;
    public float WaterDeceleration { get; set; } = 8.0f;
    public float VerticalAcceleration { get; set; } = 20.0f;

    private readonly RigidBody3D _body;

    public PlayerMovementInWater(RigidBody3D body)
    {
        _body = body;
    }

    public bool IsInWater => _body.HasMeta("in_water") && (bool)_body.GetMeta("in_water");

    public void ProcessWaterMovement(PhysicsDirectBodyState3D state, Vector3 moveDirection)
    {
        // Компенсируем гравитацию, чтобы она не тянула игрока на дно
        state.ApplyCentralForce(-state.TotalGravity * _body.Mass);

        Vector3 currentVel = state.LinearVelocity;
        Vector3 moveDir = moveDirection.Normalized();

        // Получаем базовую скорость плавучести от WaterZone
        float targetVerticalVel = _body.HasMeta("water_buoyancy_vel") ? (float)_body.GetMeta("water_buoyancy_vel") : 0.0f;
        float submersion = _body.HasMeta("water_submersion_ratio") ? (float)_body.GetMeta("water_submersion_ratio") : 0.0f;

        // Ныряние на Ctrl (crouch) и выныривание на Space (jump)
        if (Input.IsActionPressed("crouch"))
        {
            targetVerticalVel = -DiveSpeed;
        }
        else if (Input.IsActionPressed("jump"))
        {
            targetVerticalVel = submersion <= 0.78f ? SurfaceSpeed * 1.4f : SurfaceSpeed;
        }

        currentVel.Y = Mathf.MoveToward(currentVel.Y, targetVerticalVel, VerticalAcceleration * state.Step);

        // Горизонтальное плавание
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
