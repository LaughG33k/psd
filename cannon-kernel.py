#!/usr/bin/env python3
"""Apply the Godot cannon inventory integration to psd main at ff9c6cf."""
from pathlib import Path
import sys


def replace(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f'Ожидался один исходный блок: {old.splitlines()[0]!r}')
    return text.replace(old, new, 1)


def between(text, start, end, new):
    if text.count(start) != 1 or text.count(end) != 1:
        raise ValueError(f'Не найдены однозначные границы: {start!r} / {end!r}')
    a = text.index(start)
    b = text.index(end, a + len(start))
    return text[:a] + new + text[b:]


def items(text):
    text = replace(text, '    private sealed class Entry', '    internal sealed class Entry')
    before = '    private void Pickup()'
    text = replace(text, before, '''    internal bool CanInteractWithCannon => IsInsideTree() &&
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

'''+before)
    text = replace(text, '        _held = entry;\n    }\n', '''        _held = entry;
        _player.SetMeta("right_hand_body", entry.Body);
    }

    private void ClearHand()
    {
        _held = null;
        _player.RemoveMeta("right_hand_body");
    }
''')
    text = replace(text, 'if (_held != null && !Alive(_held)) { _held = null; Changed(); }', 'if (_held != null && !Alive(_held)) { ClearHand(); Changed(); }')
    text = replace(text, '        _held = null;\n        Record("stow"', '        ClearHand();\n        Record("stow"')
    text = replace(text, '        _held = null;\n        Record("throw"', '        ClearHand();\n        Record("throw"')
    text = replace(text, '        if (IsInstanceValid(_player)) _player.RemoveMeta(MenuMeta);', '''        if (IsInstanceValid(_player))
        {
            _player.RemoveMeta(MenuMeta);
            _player.RemoveMeta("right_hand_body");
        }''')
    start = '        var body = entry.Body;\n        body.Reparent(root, false);'
    end = '        body.LinearVelocity = _player.LinearVelocity;'
    a = text.index(start)
    b = text.index(end, a)
    restore = text[a:b]
    text = text[:a] + '        RestoreWorldBody(entry, root, pose);\n        var body = entry.Body;\n' + text[b:]
    anchor = '    private void BuildUi()'
    return replace(text, anchor, '''    internal static void RestoreWorldBody(Entry entry, Node root, Transform3D pose)
    {
'''+restore+'''    }

'''+anchor)


def cannon(text):
    text = between(text, '    [ExportGroup("Player & Hand Settings")]', '    [ExportGroup("Cannon Settings")]', '')
    text = replace(text, '    public bool IsLoaded { get; private set; } = false;\n    public string LoadedAmmoId { get; private set; } = string.Empty;', '''    public bool IsLoaded => _loaded != null && IsInstanceValid(_loaded.Body) && !_loaded.Body.IsQueuedForDeletion();
    public string LoadedAmmoId => IsLoaded ? _loaded.Info.Id : string.Empty;''')
    text = between(text, '    private RigidBody3D _loadedProjectile', '    public override void _Ready()', '    private PlayerItemInteraction.Entry _loaded;\n\n')
    text = replace(text, '        InteractionZone.BodyEntered += OnBodyEntered;', '''        if (!InputMap.HasAction(LoadAction)) InputMap.AddAction(LoadAction);
        if (InputMap.ActionGetEvents(LoadAction).Count == 0)
            InputMap.ActionAddEvent(LoadAction, new InputEventKey { PhysicalKeycode = Key.F });
        InteractionZone.BodyEntered += OnBodyEntered;''')
    text = replace(text, '        Node3D localPlayer = GetLocalPlayerInZone();', '''        if (@event.IsEcho()) return;
        Node3D localPlayer = GetLocalPlayerInZone();''')
    text = replace(text, '''            if (!IsLoaded) TryLoadCannon(localPlayer);
            else UnloadCannon(localPlayer);''', '''            var items = localPlayer.GetNodeOrNull<PlayerItemInteraction>("PlayerItemInteraction");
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
            return;''')
    text = between(text, '    private bool TryLoadCannon(', '    private bool Fire()', '')
    text = between(text, '        if (!IsLoaded || _loadedProjectile', '        projectile.ApplyCentralImpulse(forwardDir * LaunchImpulse);', '''        var scene = GetTree().CurrentScene;
        if (!IsLoaded || !IsInstanceValid(MuzzlePoint) || scene == null) return false;

        RigidBody3D projectile = _loaded.Body;
        Vector3 forwardDir = -MuzzlePoint.GlobalTransform.Basis.Z.Normalized();
        var pose = new Transform3D(_loaded.WorldBasis, MuzzlePoint.GlobalPosition);
        AddCollisionExceptionWith(projectile);
        PlayerItemInteraction.RestoreWorldBody(_loaded, scene, pose);
        projectile.LinearVelocity = Vector3.Zero;
        projectile.AngularVelocity = Vector3.Zero;

''')
    text = replace(text, '        ClearLoadedState();', '        _loaded = null;')
    text = between(text, '    private void ClearLoadedState()', '    private async void RestoreCollisionLater(', '')
    return between(text, '    private RigidBody3D FindProjectileInPlayer(', '\n}', '')


def kernel(text):
    text = replace(text, '[node name="kernel" type="RigidBody3D"]', '''[node name="kernel" type="RigidBody3D"]
metadata/item_id = "kernel"
metadata/item_name = "Ядро"
metadata/item_max_stack = 10''')
    text = replace(text, 'radius = 0.939372', 'radius = 0.18')
    text = replace(text, '[sub_resource type="SphereMesh" id="SphereMesh_fgeg2"]', '''[sub_resource type="SphereMesh" id="SphereMesh_fgeg2"]
radius = 0.18
height = 0.36''')
    return replace(text, 'transform = Transform3D(1.8, 0, 0, 0, 1.8, 0, 0, 0, 1.8, 0, 0, 0)\n', '')


def main():
    if len(sys.argv) != 2 or sys.argv[1] not in ('--check', '--apply'):
        print('Запуск из корня проекта: python3 /путь/к/cannon-kernel.py --check или --apply')
        return 2
    updates = {
        'code/playerItemInteraction/PlayerItemInteraction.cs': items,
        'code/barrel/CannonController.cs': cannon,
        'prefabs/kernel.tscn': kernel,
    }
    if not Path('project.godot').is_file():
        print('Запусти скрипт из папки с project.godot.', file=sys.stderr)
        return 1
    prepared = {}
    for name, transform in updates.items():
        try:
            path = Path(name)
            original = path.read_bytes()
            text = original.decode('utf-8')
            newline = '\r\n' if '\r\n' in text else '\n'
            result = transform(text.replace('\r\n', '\n'))
            prepared[path] = (original, result.replace('\n', newline).encode('utf-8'))
        except (OSError, ValueError) as exc:
            print(f'{name}: {exc}. Ничего не изменено.', file=sys.stderr)
            return 1
    if sys.argv[1] == '--check':
        print('Все три исходных файла подходят. Изменений нет.')
        return 0
    written = []
    try:
        for path, (original, updated) in prepared.items():
            written.append((path, original))
            path.write_bytes(updated)
    except OSError as exc:
        print(f'Ошибка записи: {exc}', file=sys.stderr)
        for path, original in reversed(written):
            try:
                path.write_bytes(original)
            except OSError as restore_error:
                print(f'Не восстановлен {path}: {restore_error}', file=sys.stderr)
        return 1
    print('Обновлены: ' + ', '.join(map(str, prepared)))
    return 0


if __name__ == '__main__':
    sys.exit(main())
