using Godot;

public partial class CannonAimer : Node3D
{
    [ExportGroup("Nodes")]
    [Export] public Node3D BarrelNode;       // Дуло (наклон вверх/вниз вокруг X)
    [Export] public Marker3D MuzzlePoint;    // Точка среза ствола (направление -Z)

    [ExportGroup("Aiming Settings")]
    [Export] public float AimDelay = 0.25f;           // Задержка перед началом движения ствола (сек)
    [Export] public float PitchSpeedDeg = 30.0f;      // Скорость подъема/опускания дула (град/сек)
    [Export] public float AimThresholdDeg = 1.5f;     // Допуск угла для фиксации сведения
    [Export] public float MaxAimDistance = 150.0f;    // Дальность луча прицеливания
    [Export] public float MinElevationDeg = -10.0f;   // Мин. угол наклона дула
    [Export] public float MaxElevationDeg = 35.0f;    // Макс. угол наклона дула

    public bool IsControlActive { get; private set; } = false;
    public bool IsAimed { get; private set; } = false;

    private Node3D _operatorNode = null;
    private Rid _cannonRid;
    private float _delayTimer = 0.0f;

    public override void _Ready()
    {
        if (BarrelNode == null)
            BarrelNode = this;

        if (GetParent() is CollisionObject3D parentBody)
            _cannonRid = parentBody.GetRid();
    }

    public void StartAiming(Node3D operatorNode)
    {
        if (IsControlActive || operatorNode == null) return;

        _operatorNode = operatorNode;
        IsControlActive = true;
        IsAimed = false;
        _delayTimer = AimDelay;
    }

    public void StopAiming()
    {
        if (!IsControlActive) return;

        IsControlActive = false;
        IsAimed = false;
        _operatorNode = null;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!IsControlActive || _operatorNode == null || !IsInstanceValid(_operatorNode))
            return;

        float dt = (float)delta;

        if (_delayTimer > 0.0f)
        {
            _delayTimer -= dt;
            IsAimed = false;
            return;
        }

        Vector3 targetPoint = GetPlayerAimPoint();
        UpdatePitch(targetPoint, dt);
    }

    private Vector3 GetPlayerAimPoint()
    {
        Camera3D cam = GetViewport().GetCamera3D();
        if (cam == null)
            return MuzzlePoint.GlobalPosition + (-MuzzlePoint.GlobalTransform.Basis.Z * 50.0f);

        Vector2 screenCenter = GetViewport().GetVisibleRect().Size / 2.0f;
        Vector3 rayOrigin = cam.ProjectRayOrigin(screenCenter);
        Vector3 rayDir = cam.ProjectRayNormal(screenCenter);
        Vector3 rayEnd = rayOrigin + rayDir * MaxAimDistance;

        var spaceState = GetWorld3D().DirectSpaceState;
        var query = PhysicsRayQueryParameters3D.Create(rayOrigin, rayEnd);

        var excludeList = new Godot.Collections.Array<Rid>();
        if (_cannonRid.IsValid) excludeList.Add(_cannonRid);
        if (_operatorNode is CollisionObject3D playerCol) excludeList.Add(playerCol.GetRid());
        query.Exclude = excludeList;

        var result = spaceState.IntersectRay(query);
        if (result.Count > 0)
            return (Vector3)result["position"];

        return rayEnd;
    }

    private void UpdatePitch(Vector3 targetPoint, float dt)
    {
        // Переводим целевую точку в локальные координаты родителя ствола (лафета)
        Node3D carriageSpace = BarrelNode.GetParent() as Node3D ?? this;
        Vector3 localTarget = carriageSpace.ToLocal(targetPoint);

        // Вычисляем угол подъема по вертикали (Y) относительно горизонтальной дистанции (X, Z)
        float horizontalDist = new Vector2(localTarget.X, localTarget.Z).Length();
        float desiredPitch = Mathf.Atan2(localTarget.Y - BarrelNode.Position.Y, horizontalDist);
        desiredPitch = Mathf.Clamp(desiredPitch, Mathf.DegToRad(MinElevationDeg), Mathf.DegToRad(MaxElevationDeg));

        float pitchStep = Mathf.DegToRad(PitchSpeedDeg) * dt;
        float nextPitch = Mathf.MoveToward(BarrelNode.Rotation.X, desiredPitch, pitchStep);
        BarrelNode.Rotation = new Vector3(nextPitch, BarrelNode.Rotation.Y, BarrelNode.Rotation.Z);

        float pitchDiff = Mathf.Abs(Mathf.RadToDeg(nextPitch - desiredPitch));
        IsAimed = pitchDiff <= AimThresholdDeg;
    }
}
