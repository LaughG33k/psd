using Godot;
using System.Collections.Generic;

public partial class CannonController : RigidBody3D
{
    [ExportGroup("Components")]
    [Export] public CannonAimer Aimer;
    [Export] public CannonMover Mover;
    [Export] public Marker3D MuzzlePoint;
    [Export] public Area3D InteractionZone;

    [ExportGroup("Input Actions")]
    [Export] public string LoadAction = "interact";
    [Export] public string AimAction = "aim";
    [Export] public string PushAction = "push_cannon";
    [Export] public string FireAction = "fire";

    [ExportGroup("Cannon Settings")]
    [Export] public float LaunchImpulse = 85.0f;
    [Export] public float RecoilImpulse = 15.0f;

    public bool IsLoaded => _loaded != null && IsInstanceValid(_loaded.Body) && !_loaded.Body.IsQueuedForDeletion();
    public string LoadedAmmoId => IsLoaded ? _loaded.Info.Id : string.Empty;

    private readonly List<Node3D> _playersInZone = new();
    private Node3D _activeOperator = null;
    private PlayerItemInteraction.Entry _loaded;

    public override void _Ready()
    {
        if (!InputMap.HasAction(LoadAction)) InputMap.AddAction(LoadAction);
        if (InputMap.ActionGetEvents(LoadAction).Count == 0)
            InputMap.ActionAddEvent(LoadAction, new InputEventKey { PhysicalKeycode = Key.F });
        InteractionZone.BodyEntered += OnBodyEntered;
        InteractionZone.BodyExited += OnBodyExited;
    }

    private void OnBodyEntered(Node3D body)
    {
        if (body != this && !IsAncestorOf(body) && body.IsInGroup("player") && !_playersInZone.Contains(body))
            _playersInZone.Add(body);
    }

    private void OnBodyExited(Node3D body)
    {
        if (!_playersInZone.Contains(body)) return;
        if (body == _activeOperator && Mover != null && Mover.IsPushing) return;

        _playersInZone.Remove(body);
        if (body == _activeOperator)
        {
            Aimer?.StopAiming();
            _activeOperator = null;
        }
    }

    public override void _Input(InputEvent @event)
    {
        if (@event.IsEcho()) return;
        Node3D localPlayer = GetLocalPlayerInZone();
        if (localPlayer == null) return;

        bool isAiming = Aimer != null && Aimer.IsControlActive;
        bool isPushing = Mover != null && Mover.IsPushing;
        if (_activeOperator != null && _activeOperator != localPlayer) return;

        if (@event.IsActionPressed(LoadAction) && !isAiming && !isPushing)
        {
            var items = localPlayer.GetNodeOrNull<PlayerItemInteraction>("PlayerItemInteraction");
            if (items == null || !items.CanInteractWithCannon || !InteractionZone.OverlapsBody(localPlayer)) return;

            bool toInventory = @event is InputEventWithModifiers modifiers && modifiers.ShiftPressed;
            if (IsLoaded)
            {
                if (items.ReceiveKernelFromCannon(_loaded, toInventory)) _loaded = null;
            }
            else if (!toInventory)
            {
                _loaded = items.TakeKernelForCannon(MuzzlePoint);
            }

            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed(PushAction) && Mover != null && !isAiming)
        {
            if (!isPushing && _activeOperator == null)
            {
                _activeOperator = localPlayer;
                Mover.StartPushing(localPlayer);
            }
            else if (isPushing && _activeOperator == localPlayer)
            {
                Mover.StopPushing();
                _activeOperator = null;
                if (!InteractionZone.OverlapsBody(localPlayer))
                    _playersInZone.Remove(localPlayer);
            }
        }

        if (@event.IsActionPressed(AimAction) && Aimer != null && !isPushing)
        {
            if (!isAiming && _activeOperator == null)
            {
                _activeOperator = localPlayer;
                Aimer.StartAiming(localPlayer);
            }
            else if (isAiming && _activeOperator == localPlayer)
            {
                Aimer.StopAiming();
                _activeOperator = null;
            }
        }

        if (@event.IsActionPressed(FireAction) && isAiming && _activeOperator == localPlayer)
            Fire();
    }

    private bool Fire()
    {
        var scene = GetTree().CurrentScene;
        if (!IsLoaded || !IsInstanceValid(MuzzlePoint) || scene == null) return false;

        RigidBody3D projectile = _loaded.Body;
        Vector3 forwardDir = -MuzzlePoint.GlobalTransform.Basis.Z.Normalized();
        var pose = new Transform3D(_loaded.WorldBasis, MuzzlePoint.GlobalPosition);
        AddCollisionExceptionWith(projectile);
        PlayerItemInteraction.RestoreWorldBody(_loaded, scene, pose);
        projectile.LinearVelocity = Vector3.Zero;
        projectile.AngularVelocity = Vector3.Zero;

        projectile.ApplyCentralImpulse(forwardDir * LaunchImpulse);
        ApplyCentralImpulse(-forwardDir * RecoilImpulse);

        RestoreCollisionLater(projectile);
        _loaded = null;
        return true;
    }

    private Node3D GetLocalPlayerInZone()
    {
        for (int i = _playersInZone.Count - 1; i >= 0; i--)
        {
            Node3D p = _playersInZone[i];
            if (p == null || !IsInstanceValid(p))
            {
                _playersInZone.RemoveAt(i);
                continue;
            }
            if (Multiplayer.HasMultiplayerPeer() && !p.IsMultiplayerAuthority())
                continue;
            return p;
        }
        return null;
    }

    private async void RestoreCollisionLater(RigidBody3D projectile)
    {
        await ToSignal(GetTree().CreateTimer(0.2f), SceneTreeTimer.SignalName.Timeout);
        if (IsInstanceValid(this) && IsInstanceValid(projectile))
            RemoveCollisionExceptionWith(projectile);
    }


}
