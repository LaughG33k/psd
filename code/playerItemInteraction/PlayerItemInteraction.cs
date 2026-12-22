using Godot;
using System;
using System.Collections.Generic;
using GDict = Godot.Collections.Dictionary;

/// <summary>Owns the world, stored and held transitions for opt-in RigidBody3D items.</summary>
public partial class PlayerItemInteraction : Node
{
    [ExportGroup("Nodes")]
    [Export] public Camera3D AimCamera { get; set; }
    [Export] public Node3D RightHandSocket { get; set; }
    [Export] public Node WorldActionsNode { get; set; }
    [Export] public Vector3 RightHandOffset { get; set; } = new(0.41f, -0.32f, -0.87f);

    [ExportGroup("Interaction")]
    [Export(PropertyHint.Layers3DPhysics)] public uint AimMask { get; set; } = 1;
    [Export(PropertyHint.Range, "0.5,10,0.1")] public float Reach { get; set; } = 4f;
    [Export(PropertyHint.Range, "0.8,3,0.1")] public float ReleaseDistance { get; set; } = 1.55f;
    [Export(PropertyHint.Range, "0.5,20,0.5")] public float ThrowSpeed { get; set; } = 8f;

    private const string PickupAction = "items_pickup", EquipAction = "items_equip_world";
    private const string ThrowAction = "items_throw", InventoryAction = "items_inventory";
    private const string MenuMeta = "item_inventory_open";
    private const int Capacity = 25;
    private readonly List<Entry>[] _slots = new List<Entry>[Capacity];
    private RigidBody3D _player;
    private Node3D _hand;
    private Node3D _storage;
    private Entry _held;
    private RigidBody3D _target;
    private InventoryGrid _grid;
    private CenterContainer _menu;
    private Label _hud, _inventoryStatus;
    private SpinBox _quantity;
    private Button _equip, _drop, _stow;
    private Input.MouseModeEnum _oldMouseMode;
    private int _selected = -1, _requestedSlot, _requestedCount;
    private int _dropSlot = -1, _dropRemaining, _dropRequested, _dropped;
    private int _serial;
    private double _dropDelay, _noticeTime;
    private string _message = "", _lastAction = "", _lastItem = "";
    private long _lastInstance;
    private bool _dirty = true, _inventoryDirty = true;
    private Command _command;
    private enum Command { None, Pickup, EquipWorld, Throw, EquipSlot, DropSlot, Stow }

    internal sealed class Entry
    {
        public RigidBody3D Body;
        public InventoryItem Info;
        public uint Layer, Mask;
        public bool TopLevel;
        public Node.ProcessModeEnum ProcessMode;
        public CollisionObject3D.DisableModeEnum DisableMode;
        public Basis WorldBasis;
        public Transform3D Grip;
        public long Instance;
    }

    public override void _Ready()
    {
        _player = GetParent() as RigidBody3D;
        AimCamera ??= _player?.GetNodeOrNull<Camera3D>("Camera3D");
        if (_player == null || AimCamera == null)
        {
            GD.PushWarning("PlayerItemInteraction: assign a player RigidBody3D parent and a Camera3D.");
            SetProcessInput(false);
            SetProcessUnhandledInput(false);
            SetPhysicsProcess(false);
            return;
        }
        if (RightHandSocket == null)
        {
            var marker = new Marker3D { Name = "ItemRightHand", Position = RightHandOffset };
            AimCamera.AddChild(marker);
            _hand = marker;
        }
        else _hand = RightHandSocket;
        _storage = new Node3D { Name = "StoredItems", Visible = false };
        AddChild(_storage);
        for (int i = 0; i < Capacity; i++) _slots[i] = new List<Entry>();
        BindDefault(PickupAction, Key.G);
        BindDefault(EquipAction, Key.Q);
        BindDefault(ThrowAction, Key.X);
        BindDefault(InventoryAction, Key.I);
        BuildUi();
    }

    private static void BindDefault(StringName action, Key key)
    {
        if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        if (InputMap.ActionGetEvents(action).Count == 0)
            InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
    }

    private static string KeyHint(StringName action)
    {
        var events = InputMap.ActionGetEvents(action);
        if (events.Count == 0) return action.ToString();
        if (events[0] is InputEventKey key)
            return OS.GetKeycodeString(key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode);
        return events[0].AsText();
    }

    private bool IsOpen => _menu != null && _menu.Visible;
    private bool Locked => _player is PlayerController controller && controller.IsControlLocked();
    private bool WorldInput => !IsOpen && !Locked && AimCamera.Current && Input.MouseMode == Input.MouseModeEnum.Captured;

    public override void _Input(InputEvent ev)
    {
        if (ev.IsEcho()) return;
        if (IsOpen && ev.IsActionPressed("ui_cancel"))
        {
            SetInventoryOpen(false);
            GetViewport().SetInputAsHandled();
        }
        else if (ev.IsActionPressed(InventoryAction) && (IsOpen || (AimCamera.Current && !Locked)))
        {
            SetInventoryOpen(!IsOpen);
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _UnhandledInput(InputEvent ev)
    {
        if (!WorldInput || ev.IsEcho()) return;
        var cmd = ev.IsActionPressed(PickupAction) ? Command.Pickup
            : ev.IsActionPressed(EquipAction) ? Command.EquipWorld
            : ev.IsActionPressed(ThrowAction) ? Command.Throw : Command.None;
        if (cmd == Command.None) return;
        QueueCommand(cmd);
        GetViewport().SetInputAsHandled();
    }

    private void QueueCommand(Command cmd, int slot = -1, int amount = 0)
    {
        if (_command != Command.None || _dropRemaining > 0) return;
        _command = cmd;
        _requestedSlot = slot;
        _requestedCount = amount;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsOpen && Locked) SetInventoryOpen(false);
        if (_noticeTime > 0) _noticeTime -= delta;
        PruneFreedItems();
        var target = WorldInput ? FindTarget() : null;
        if (target != _target) { _target = target; _dirty = true; }

        var cmd = _command;
        _command = Command.None;
        switch (cmd)
        {
            case Command.Pickup: if (WorldInput) Pickup(); break;
            case Command.EquipWorld: if (WorldInput) EquipWorld(); break;
            case Command.Throw: if (WorldInput) ThrowHeld(); break;
            case Command.EquipSlot: if (IsOpen && !Locked) EquipSlot(_requestedSlot); break;
            case Command.Stow: if (IsOpen && !Locked) StowHeld(); break;
            case Command.DropSlot: if (IsOpen && !Locked) StartDrop(_requestedSlot, _requestedCount); break;
        }
        if (_dropRemaining > 0)
        {
            _dropDelay -= delta;
            if (Locked) StopDrop(true);
            else if (_dropDelay <= 0) DropNext();
        }
        if (_inventoryDirty) RefreshInventory();
        RefreshHud();
        Publish();
    }

    private RigidBody3D FindTarget()
    {
        var rect = GetViewport().GetVisibleRect();
        var center = rect.Position + rect.Size * 0.5f;
        Vector3 start = AimCamera.ProjectRayOrigin(center);
        var query = PhysicsRayQueryParameters3D.Create(start, start + AimCamera.ProjectRayNormal(center) * Reach, AimMask);
        query.CollideWithAreas = false;
        query.HitFromInside = true;
        query.Exclude = new Godot.Collections.Array<Rid> { _player.GetRid() };
        var hit = AimCamera.GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count == 0 || hit["collider"].AsGodotObject() is not RigidBody3D body || body == _player) return null;
        if (!body.IsVisibleInTree() || body.ProcessMode == ProcessModeEnum.Disabled || body.IsQueuedForDeletion()) return null;
        if (string.IsNullOrWhiteSpace(TextMeta(body, "item_id"))) return null;
        return ReleaseShapes(body).Count > 0 ? body : null;
    }

    private static string TextMeta(Node node, string key, string fallback = "") => node.GetMeta(key, fallback).AsString();
    private static Entry Capture(RigidBody3D body)
    {
        var info = new InventoryItem(TextMeta(body, "item_id").Trim(), TextMeta(body, "item_name", body.Name.ToString()),
            body.GetMeta("item_icon", "").VariantType == Variant.Type.Object ? body.GetMeta("item_icon").AsGodotObject() as Texture2D : null,
            Mathf.Clamp(body.GetMeta("item_max_stack", 1).AsInt32(), 1, 999));
        Vector3 degrees = body.GetMeta("item_hand_rotation_deg", Vector3.Zero).AsVector3();
        return new Entry
        {
            Body = body, Info = info, Instance = (long)body.GetInstanceId(), Layer = body.CollisionLayer, Mask = body.CollisionMask,
            ProcessMode = body.ProcessMode, DisableMode = body.DisableMode, TopLevel = body.TopLevel, WorldBasis = body.GlobalTransform.Basis,
            Grip = new Transform3D(Basis.FromEuler(degrees * (Mathf.Pi / 180f)), body.GetMeta("item_hand_offset", Vector3.Zero).AsVector3())
        };
    }

    private static bool Alive(Entry entry) => entry != null && IsInstanceValid(entry.Body) && !entry.Body.IsQueuedForDeletion();

    private void PruneFreedItems()
    {
        if (_held != null && !Alive(_held)) { ClearHand(); Changed(); }
        foreach (var slot in _slots)
            if (slot.RemoveAll(entry => !Alive(entry)) > 0) Changed();
    }

    private int FindSlot(Entry entry, int freeing = -1)
    {
        int empty = -1;
        for (int i = 0; i < Capacity; i++)
        {
            var slot = _slots[i];
            int count = slot.Count - (i == freeing ? 1 : 0);
            if (count == 0) { if (empty < 0) empty = i; continue; }
            var info = slot[0].Info;
            if (info.Id == entry.Info.Id && info.MaxStack == entry.Info.MaxStack && count < info.MaxStack) return i;
        }
        return empty;
    }

    private void Park(Entry entry, Node3D destination, bool show)
    {
        var body = entry.Body;
        body.Freeze = true;
        body.LinearVelocity = Vector3.Zero;
        body.AngularVelocity = Vector3.Zero;
        body.CollisionLayer = 0;
        body.CollisionMask = 0;
        body.DisableMode = CollisionObject3D.DisableModeEnum.Remove;
        body.ProcessMode = ProcessModeEnum.Disabled;
        body.TopLevel = false;
        body.Reparent(destination, false);
        body.Transform = show ? entry.Grip : Transform3D.Identity;
        body.Visible = show;
        if (_target == body) { _target = null; _dirty = true; }
    }

    private void Store(Entry entry, int slot)
    {
        Park(entry, _storage, false);
        _slots[slot].Add(entry);
    }

    private void Hold(Entry entry)
    {
        Park(entry, _hand, true);
        _held = entry;
        _player.SetMeta("right_hand_body", entry.Body);
    }

    internal bool CanInteractWithCannon => IsInsideTree() &&
        IsInstanceValid(_hand) && IsInstanceValid(AimCamera) && WorldInput;

    internal Entry TakeKernelForCannon(Node3D chamber)
    {
        if (!CanInteractWithCannon || !Alive(_held) || _held.Info.Id != "kernel" ||
            !IsInstanceValid(chamber) || !chamber.IsInsideTree()) return null;

        var entry = _held;
        Park(entry, chamber, false);
        ClearHand();
        Record("cannon_load", entry, "Пушка заряжена.");
        return entry;
    }

    internal bool ReceiveKernelFromCannon(Entry entry, bool toInventory)
    {
        if (!CanInteractWithCannon || !Alive(entry)) return false;
        PruneFreedItems();
        if (toInventory)
        {
            int slot = FindSlot(entry);
            if (slot < 0) { Notice("Нет места. Ядро осталось в пушке."); return false; }
            Store(entry, slot);
        }
        else
        {
            if (_held != null) { Notice("Рука занята. Shift + взаимодействие — выгрузить в инвентарь."); return false; }
            Hold(entry);
        }
        Record(toInventory ? "cannon_unload_inventory" : "cannon_unload_hand", entry,
            toInventory ? "Ядро убрано в инвентарь." : "Ядро возвращено в руку.");
        return true;
    }

    private void ClearHand()
    {
        _held = null;
        _player.RemoveMeta("right_hand_body");
    }

    private void Pickup()
    {
        if (_target == null) return;
        var entry = Capture(_target);
        int slot = FindSlot(entry);
        if (slot < 0) { Notice("В инвентаре нет места."); return; }
        Store(entry, slot);
        Record("pickup", entry, $"Подобрано: {entry.Info.DisplayName}");
    }

    private void EquipWorld()
    {
        if (_target == null) return;
        var entry = Capture(_target);
        if (_held != null)
        {
            int slot = FindSlot(_held);
            if (slot < 0) { Notice("Нет места для предмета из руки."); return; }
            Store(_held, slot);
        }
        Hold(entry);
        Record("equip_world", entry, $"В руке: {entry.Info.DisplayName}");
    }

    private void EquipSlot(int index)
    {
        if (index < 0 || index >= Capacity || _slots[index].Count == 0) return;
        var slot = _slots[index];
        var entry = slot[^1];
        int oldSlot = _held == null ? -1 : FindSlot(_held, index);
        if (_held != null && oldSlot < 0) { Notice("Нет места для предмета из руки."); return; }
        slot.RemoveAt(slot.Count - 1);
        if (_held != null) Store(_held, oldSlot);
        Hold(entry);
        Record("equip_inventory", entry, $"В руке: {entry.Info.DisplayName}");
    }

    private void StowHeld()
    {
        if (_held == null) return;
        int slot = FindSlot(_held);
        if (slot < 0) { Notice("В инвентаре нет места."); return; }
        var entry = _held;
        Store(entry, slot);
        ClearHand();
        Record("stow", entry, $"Убрано: {entry.Info.DisplayName}");
    }

    private void ThrowHeld()
    {
        if (_held == null) return;
        var entry = _held;
        if (!Release(entry, true)) { Notice("Нет свободного места для броска."); return; }
        ClearHand();
        Record("throw", entry, $"Брошено: {entry.Info.DisplayName}");
    }

    private void StartDrop(int slot, int count)
    {
        if (slot < 0 || slot >= Capacity || count < 1 || count > _slots[slot].Count) return;
        _dropSlot = slot; _dropRequested = _dropRemaining = count; _dropped = 0; _dropDelay = 0;
        Changed();
    }

    private void DropNext()
    {
        var slot = _slots[_dropSlot];
        if (slot.Count == 0) { StopDrop(true); return; }
        var entry = slot[^1];
        if (!Release(entry, false)) { StopDrop(true); return; }
        slot.RemoveAt(slot.Count - 1);
        _dropped++;
        _dropRemaining--;
        _dropDelay = 0.16;
        Record("drop_inventory", entry, $"Выброшено: {_dropped} из {_dropRequested}");
        if (_dropRemaining == 0) _dropSlot = -1;
    }

    private void StopDrop(bool blocked)
    {
        _dropRemaining = 0; _dropSlot = -1;
        Notice(blocked ? $"Выброс остановлен: {_dropped} из {_dropRequested}. Остальные предметы в инвентаре." : "Выброс остановлен.");
        Changed();
    }

    private static List<CollisionShape3D> ReleaseShapes(RigidBody3D body)
    {
        var result = new List<CollisionShape3D>();
        foreach (Node child in body.GetChildren())
            if (child is CollisionShape3D shape && !shape.Disabled && shape.Shape is BoxShape3D or SphereShape3D or CapsuleShape3D or CylinderShape3D or ConvexPolygonShape3D)
                result.Add(shape);
        return result;
    }

    private bool TryReleasePose(Entry entry, Vector3 direction, out Transform3D pose)
    {
        pose = new Transform3D(entry.WorldBasis, AimCamera.GlobalPosition);
        var shapes = ReleaseShapes(entry.Body);
        if (shapes.Count == 0) return false;
        var space = AimCamera.GetWorld3D().DirectSpaceState;
        var ignorePlayer = new Godot.Collections.Array<Rid> { entry.Body.GetRid(), _player.GetRid() };
        var includePlayer = new Godot.Collections.Array<Rid> { entry.Body.GetRid() };
        Vector3 motion = direction * Mathf.Max(0.8f, ReleaseDistance);
        float safe = 1f;
        foreach (var shape in shapes)
        {
            var query = new PhysicsShapeQueryParameters3D
            {
                Shape = shape.Shape, Transform = pose * shape.Transform, CollisionMask = uint.MaxValue,
                CollideWithAreas = false, Exclude = ignorePlayer, Margin = 0.015f
            };
            if (space.IntersectShape(query, 1).Count != 0) return false;
            query.Motion = motion;
            float[] travel = space.CastMotion(query);
            if (travel.Length < 2) return false;
            safe = Mathf.Min(safe, travel[0]);
        }
        if (safe < 0.45f) return false;
        pose.Origin += motion * (safe < 1f ? safe - 0.025f : 1f);
        foreach (var shape in shapes)
        {
            var query = new PhysicsShapeQueryParameters3D
            {
                Shape = shape.Shape, Transform = pose * shape.Transform, CollisionMask = uint.MaxValue,
                CollideWithAreas = false, Exclude = includePlayer, Margin = 0.015f
            };
            if (space.IntersectShape(query, 1).Count != 0) return false;
        }
        return true;
    }

    private bool Release(Entry entry, bool thrown)
    {
        var root = GetTree().CurrentScene as Node3D;
        if (root == null) return false;
        var cameraBasis = AimCamera.GlobalTransform.Basis;
        Vector3 aim = -cameraBasis.Z.Normalized();
        var flat = new Vector3(aim.X, 0, aim.Z);
        flat = flat.LengthSquared() > 0.001f ? flat.Normalized() : Vector3.Forward;
        Vector3 releaseDir = thrown ? aim : (flat + cameraBasis.X.Normalized() * ((_dropped % 3 - 1) * 0.30f)).Normalized();
        if (!TryReleasePose(entry, releaseDir, out var pose) &&
            !(thrown && TryReleasePose(entry, flat, out pose))) return false;

        RestoreWorldBody(entry, root, pose);
        var body = entry.Body;
        body.LinearVelocity = _player.LinearVelocity;
        if (thrown)
        {
            body.ApplyCentralImpulse((aim * ThrowSpeed + Vector3.Up * 1.35f) * body.Mass);
            body.AngularVelocity = cameraBasis.X.Normalized() * 5f;
        }
        else body.LinearVelocity += releaseDir * 1.65f + Vector3.Up * 0.2f;
        return true;
    }

    internal static void RestoreWorldBody(Entry entry, Node root, Transform3D pose)
    {
        var body = entry.Body;
        body.Reparent(root, false);
        body.TopLevel = entry.TopLevel;
        body.GlobalTransform = pose;
        body.ResetPhysicsInterpolation();
        body.Visible = true;
        body.CollisionLayer = entry.Layer;
        body.CollisionMask = entry.Mask;
        body.DisableMode = entry.DisableMode;
        body.ProcessMode = entry.ProcessMode;
        body.Freeze = false;
        body.Sleeping = false;
    }

    private void BuildUi()
    {
        var canvas = new CanvasLayer { Name = "ItemsUi", Layer = 10 };
        AddChild(canvas);
        var bottom = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        canvas.AddChild(bottom);
        bottom.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        bottom.OffsetTop = -84;
        _hud = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        _hud.AddThemeConstantOverride("outline_size", 6);
        bottom.AddChild(_hud);

        _menu = new CenterContainer { Name = "InventoryMenu", Visible = false };
        canvas.AddChild(_menu);
        _menu.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _grid = new InventoryGrid
        {
            Name = "ItemGrid", SelectOnly = true, CustomMinimumSize = new Vector2(480, 555),
            InventoryTheme = GD.Load<Theme>("res://godot_inventory_ui/inventory_theme.tres")
        };
        _menu.AddChild(_grid);
        _grid.SlotSelected += index => { _selected = index; _quantity.Value = 1; RefreshControls(); };
        var row = new HBoxContainer();
        _grid.AddFooter(row);
        _equip = new Button { Text = "Взять в руку" };
        _quantity = new SpinBox { MinValue = 1, MaxValue = 1, Step = 1, Value = 1, CustomMinimumSize = new Vector2(68, 0) };
        _drop = new Button { Text = "Выбросить" };
        _stow = new Button { Text = "Убрать из руки" };
        row.AddChild(_equip);
        row.AddChild(_quantity);
        row.AddChild(_drop);
        row.AddChild(_stow);
        _inventoryStatus = new Label { ClipText = true };
        _grid.AddFooter(_inventoryStatus);
        _equip.Pressed += () => QueueCommand(Command.EquipSlot, _selected);
        _drop.Pressed += () => { _quantity.Apply(); QueueCommand(Command.DropSlot, _selected, (int)_quantity.Value); };
        _stow.Pressed += () => QueueCommand(Command.Stow);
    }

    public void SetInventoryOpen(bool open)
    {
        if (_menu == null || open == IsOpen) return;
        if (open) _oldMouseMode = Input.MouseMode;
        _menu.Visible = open;
        _player.SetMeta(MenuMeta, open);
        Input.MouseMode = open ? Input.MouseModeEnum.Visible : _oldMouseMode;
        if (!open && _dropRemaining > 0) StopDrop(false);
        Changed();
    }

    private void RefreshInventory()
    {
        for (int i = 0; i < Capacity; i++)
        {
            var slot = _slots[i];
            var item = slot.Count > 0 ? slot[0].Info : null;
            var current = _grid.GetSlot(i);
            if (current.Item != item || current.Quantity != slot.Count) _grid.SetSlot(i, item, slot.Count);
        }
        RefreshControls();
        _inventoryDirty = false;
    }

    private void RefreshControls()
    {
        int count = _selected < 0 ? 0 : _slots[_selected].Count;
        bool busy = _dropRemaining > 0;
        _quantity.MaxValue = Math.Max(count, 1);
        _quantity.Editable = count > 0 && !busy;
        _drop.Disabled = _equip.Disabled = count == 0 || busy;
        _stow.Disabled = _held == null || busy;
    }

    private void RefreshHud()
    {
        _hud.Visible = !IsOpen && AimCamera.Current;
        string hand = _held == null ? "Рука пуста" : $"В руке: {_held.Info.DisplayName} · {KeyHint(ThrowAction)} — бросить";
        string target = _target == null ? "" : $"{TextMeta(_target, "item_name", _target.Name.ToString())} · {KeyHint(PickupAction)} — в инвентарь · {KeyHint(EquipAction)} — в руку";
        _hud.Text = $"{(_noticeTime > 0 ? _message : target)}\n{hand} · {KeyHint(InventoryAction)} — инвентарь";
        _inventoryStatus.Text = _noticeTime > 0 ? _message : hand;
    }

    private void Changed() { _dirty = true; _inventoryDirty = true; }
    private void Notice(string message) { _message = message; _noticeTime = 2.6; _dirty = true; }
    private void Record(string action, Entry item, string message)
    {
        _lastAction = action; _lastItem = item.Info.Id; _lastInstance = item.Instance; _serial++;
        Notice(message);
        Changed();
    }

    private void Publish()
    {
        if (!IsInstanceValid(WorldActionsNode))
        {
            var scene = GetTree().CurrentScene;
            WorldActionsNode = scene?.GetNodeOrNull<Node>("WorldActions") ?? scene?.FindChild("WorldActions", true, false);
            if (WorldActionsNode == null) return;
            _dirty = true;
        }
        if (!_dirty) return;
        var slots = new Godot.Collections.Array<GDict>();
        int total = 0;
        for (int i = 0; i < Capacity; i++)
        {
            var slot = _slots[i];
            if (slot.Count == 0) continue;
            total += slot.Count;
            slots.Add(new GDict { ["index"] = i, ["id"] = slot[0].Info.Id, ["name"] = slot[0].Info.DisplayName, ["count"] = slot.Count });
        }
        WorldActionsNode.SetMeta("InvetoryOpenClose", IsOpen);
        WorldActionsNode.SetMeta("item_interaction", new GDict
        {
            ["open"] = IsOpen, ["target_id"] = _target == null ? "" : TextMeta(_target, "item_id"),
            ["target_instance_id"] = _target == null ? 0L : (long)_target.GetInstanceId(),
            ["held_id"] = _held?.Info.Id ?? "", ["held_instance_id"] = _held?.Instance ?? 0L,
            ["occupied_slots"] = slots.Count, ["total_count"] = total, ["slots"] = slots,
            ["last_action"] = _lastAction, ["action_serial"] = _serial, ["last_item_id"] = _lastItem,
            ["last_instance_id"] = _lastInstance, ["batch_dropped"] = _dropped, ["batch_requested"] = _dropRequested,
            ["message"] = _message
        });
        _dirty = false;
    }

    public override void _ExitTree()
    {
        if (IsOpen) Input.MouseMode = _oldMouseMode;
        if (IsInstanceValid(_player))
        {
            _player.RemoveMeta(MenuMeta);
            _player.RemoveMeta("right_hand_body");
        }
        if (IsInstanceValid(WorldActionsNode))
        {
            WorldActionsNode.SetMeta("InvetoryOpenClose", false);
            WorldActionsNode.RemoveMeta("item_interaction");
        }
    }
}
