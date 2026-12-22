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

    [ExportGroup("Player & Hand Settings")]
    [Export] public string HeldAmmoMetaKey = "itemInHand";
    [Export] public string HandSocketName = "HandAttachment";

    [ExportGroup("Cannon Settings")]
    [Export] public float LaunchImpulse = 85.0f;
    [Export] public float RecoilImpulse = 15.0f;

    public bool IsLoaded { get; private set; } = false;
    public string LoadedAmmoId { get; private set; } = string.Empty;

    private readonly List<Node3D> _playersInZone = new();
    private Node3D _activeOperator = null;
    private RigidBody3D _loadedProjectile = null;
    private Node _originalLoaderPlayer = null;
    private Node _originalHandParent = null;
    private Transform3D _originalHandTransform = Transform3D.Identity;
    private uint _originalCollisionLayer = 1;
    private uint _originalCollisionMask = 1;

    public override void _Ready()
    {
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
        Node3D localPlayer = GetLocalPlayerInZone();
        if (localPlayer == null) return;

        bool isAiming = Aimer != null && Aimer.IsControlActive;
        bool isPushing = Mover != null && Mover.IsPushing;
        if (_activeOperator != null && _activeOperator != localPlayer) return;

        if (@event.IsActionPressed(LoadAction) && !isAiming && !isPushing)
        {
            if (!IsLoaded) TryLoadCannon(localPlayer);
            else UnloadCannon(localPlayer);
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

    private bool TryLoadCannon(Node3D loaderPlayer)
    {
        if (IsLoaded || loaderPlayer == null || MuzzlePoint == null || !loaderPlayer.HasMeta(HeldAmmoMetaKey))
            return false;

        string ammoId = loaderPlayer.GetMeta(HeldAmmoMetaKey).AsString();
        if (string.IsNullOrEmpty(ammoId)) return false;

        RigidBody3D projectile = FindProjectileInPlayer(loaderPlayer, ammoId);
        if (projectile == null) return false;

        _loadedProjectile = projectile;
        _originalLoaderPlayer = loaderPlayer;
        _originalHandParent = projectile.GetParent();
        _originalHandTransform = projectile.Transform;
        _originalCollisionLayer = projectile.CollisionLayer;
        _originalCollisionMask = projectile.CollisionMask;

        projectile.Reparent(GetTree().CurrentScene ?? GetTree().Root);
        AddCollisionExceptionWith(projectile);

        projectile.LinearVelocity = Vector3.Zero;
        projectile.AngularVelocity = Vector3.Zero;
        projectile.Freeze = true;
        projectile.Visible = false;
        projectile.ProcessMode = ProcessModeEnum.Disabled;
        projectile.GlobalTransform = MuzzlePoint.GlobalTransform;

        LoadedAmmoId = ammoId;
        IsLoaded = true;
        loaderPlayer.SetMeta(HeldAmmoMetaKey, string.Empty);
        return true;
    }

    private bool UnloadCannon(Node3D unloaderPlayer)
    {
        if (!IsLoaded || unloaderPlayer == null) return false;

        string currentHandItem = unloaderPlayer.HasMeta(HeldAmmoMetaKey)
            ? unloaderPlayer.GetMeta(HeldAmmoMetaKey).AsString()
            : string.Empty;

        if (!string.IsNullOrEmpty(currentHandItem)) return false;

        if (_loadedProjectile != null && IsInstanceValid(_loadedProjectile))
        {
            RemoveCollisionExceptionWith(_loadedProjectile);

            if (unloaderPlayer == _originalLoaderPlayer && _originalHandParent != null && IsInstanceValid(_originalHandParent))
            {
                _loadedProjectile.Reparent(_originalHandParent);
                _loadedProjectile.Transform = _originalHandTransform;
            }
            else
            {
                Node3D targetHand = unloaderPlayer.FindChild(HandSocketName, true, false) as Node3D;
                _loadedProjectile.Reparent(targetHand ?? unloaderPlayer);
                _loadedProjectile.Transform = Transform3D.Identity;
            }

            _loadedProjectile.LinearVelocity = Vector3.Zero;
            _loadedProjectile.AngularVelocity = Vector3.Zero;
            _loadedProjectile.Freeze = true;
            _loadedProjectile.Visible = true;
            _loadedProjectile.ProcessMode = ProcessModeEnum.Inherit;
        }

        unloaderPlayer.SetMeta(HeldAmmoMetaKey, LoadedAmmoId);
        ClearLoadedState();
        return true;
    }

    private bool Fire()
    {
        if (!IsLoaded || _loadedProjectile == null || !IsInstanceValid(_loadedProjectile) || MuzzlePoint == null)
            return false;

        RigidBody3D projectile = _loadedProjectile;
        Vector3 forwardDir = -MuzzlePoint.GlobalTransform.Basis.Z.Normalized();

        projectile.GlobalTransform = MuzzlePoint.GlobalTransform;
        projectile.LinearVelocity = Vector3.Zero;
        projectile.AngularVelocity = Vector3.Zero;
        projectile.CollisionLayer = _originalCollisionLayer == 0 ? 1u : _originalCollisionLayer;
        projectile.CollisionMask = _originalCollisionMask == 0 ? 1u : _originalCollisionMask;

        projectile.Visible = true;
        projectile.ProcessMode = ProcessModeEnum.Inherit;
        projectile.Freeze = false;
        projectile.Sleeping = false;

        projectile.ApplyCentralImpulse(forwardDir * LaunchImpulse);
        ApplyCentralImpulse(-forwardDir * RecoilImpulse);

        RestoreCollisionLater(projectile);
        ClearLoadedState();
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

    private void ClearLoadedState()
    {
        _loadedProjectile = null;
        _originalLoaderPlayer = null;
        _originalHandParent = null;
        _originalHandTransform = Transform3D.Identity;
        LoadedAmmoId = string.Empty;
        IsLoaded = false;
    }

    private async void RestoreCollisionLater(RigidBody3D projectile)
    {
        await ToSignal(GetTree().CreateTimer(0.2f), SceneTreeTimer.SignalName.Timeout);
        if (IsInstanceValid(this) && IsInstanceValid(projectile))
            RemoveCollisionExceptionWith(projectile);
    }

    private RigidBody3D FindProjectileInPlayer(Node playerRoot, string ammoId)
    {
        RigidBody3D fallback = null;
        foreach (Node child in playerRoot.FindChildren("*", "RigidBody3D", true, false))
        {
            if (child is RigidBody3D rb && rb != playerRoot)
            {
                if (rb.Name == ammoId ||
                    (rb.HasMeta("id") && rb.GetMeta("id").AsString() == ammoId) ||
                    (rb.HasMeta("itemId") && rb.GetMeta("itemId").AsString() == ammoId))
                {
                    return rb;
                }
                fallback ??= rb;
            }
        }
        return fallback;
    }
}
