using Godot;
using System;
using System.Collections.Generic;

public partial class InventoryGrid : Control
{
    [Signal] public delegate void InventoryChangedEventHandler();
    [Signal] public delegate void SlotSelectedEventHandler(int index);

    [Export] public int Columns { get; set; } = 5;
    [Export] public int Rows { get; set; } = 5;
    [Export] public Vector2 SlotSize { get; set; } = new Vector2(74, 74);
    [Export] public Theme InventoryTheme { get; set; }
    public bool SelectOnly { get; set; }

    private readonly List<InventorySlotData> _slots = new();
    private readonly List<Button> _slotButtons = new();
    private GridContainer _grid;
    private Label _capacityLabel;
    private Label _selectedLabel;
    private int _selectedIndex = -1;

    public int Capacity => Columns * Rows;
    public IReadOnlyList<InventorySlotData> Slots => _slots;

    public override void _Ready()
    {
        BuildUi();
        RefreshUi();
    }

    private void BuildUi()
    {
        var panel = new PanelContainer { Name = "InventoryPanel", CustomMinimumSize = new Vector2(440, 520) };
        if (InventoryTheme != null) panel.Theme = InventoryTheme;
        AddChild(panel);
        if (SelectOnly) panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 18);
        margin.AddThemeConstantOverride("margin_top", 16);
        margin.AddThemeConstantOverride("margin_right", 18);
        margin.AddThemeConstantOverride("margin_bottom", 16);
        panel.AddChild(margin);

        var root = new VBoxContainer { Theme = InventoryTheme };
        root.AddThemeConstantOverride("separation", 10);
        margin.AddChild(root);

        var header = new HBoxContainer();
        root.AddChild(header);
        var title = new Label { Text = "INVENTORY", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        title.AddThemeFontSizeOverride("font_size", 24);
        title.AddThemeColorOverride("font_color", new Color("#d9edff"));
        header.AddChild(title);
        _capacityLabel = new Label { HorizontalAlignment = HorizontalAlignment.Right };
        header.AddChild(_capacityLabel);

        var separator = new HSeparator();
        root.AddChild(separator);

        _grid = new GridContainer { Columns = Columns, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        _grid.AddThemeConstantOverride("h_separation", 8);
        _grid.AddThemeConstantOverride("v_separation", 8);
        root.AddChild(_grid);

        for (int i = 0; i < Capacity; i++)
        {
            var index = i;
            var button = new Button { CustomMinimumSize = SlotSize, Text = "—" };
            button.AddThemeFontSizeOverride("font_size", 20);
            button.Pressed += () => OnSlotPressed(index, false);
            button.GuiInput += eventObject =>
            {
                if (eventObject is InputEventMouseButton mouse && mouse.Pressed && mouse.ButtonIndex == MouseButton.Right)
                    OnSlotPressed(index, true);
            };
            _grid.AddChild(button);
            _slotButtons.Add(button);
            _slots.Add(new InventorySlotData());
        }

        _selectedLabel = new Label { Text = "Выберите слот" };
        _selectedLabel.AddThemeColorOverride("font_color", new Color("#87a9c7"));
        root.AddChild(_selectedLabel);
    }

    public void AddFooter(Control control) => _selectedLabel.GetParent().AddChild(control);

    private void OnSlotPressed(int index, bool removeOne)
    {
        if (SelectOnly)
        {
            if (!removeOne)
            {
                _selectedIndex = index;
                RefreshUi();
                EmitSignal(SignalName.SlotSelected, index);
            }
            return;
        }
        if (removeOne)
        {
            var slot = GetSlot(index);
            if (!slot.IsEmpty) RemoveById(slot.Item.Id, 1, index);
            return;
        }

        if (_selectedIndex < 0)
        {
            _selectedIndex = index;
            EmitSignal(SignalName.SlotSelected, index);
        }
        else if (_selectedIndex == index)
        {
            _selectedIndex = -1;
        }
        else
        {
            SwapSlots(_selectedIndex, index);
            _selectedIndex = -1;
        }
        RefreshUi();
    }

    public InventorySlotData GetSlot(int index)
    {
        if (index < 0 || index >= _slots.Count) return null;
        return _slots[index];
    }

    public InventorySlotData GetSlot(int column, int row) => column < 0 || column >= Columns || row < 0 || row >= Rows ? null : GetSlot(row * Columns + column);

    public InventoryItem GetItemById(string id) => _slots.Find(s => !s.IsEmpty && s.Item.Id == id)?.Item;

    public InventorySlotData TakeById(string id, int quantity)
    {
        var item = GetItemById(id);
        if (item == null || quantity <= 0 || GetQuantityById(id) < quantity) return null;
        var result = new InventorySlotData(item, quantity);
        RemoveById(id, quantity);
        return result;
    }

    public int GetQuantityById(string itemId)
    {
        int total = 0;
        foreach (var slot in _slots)
            if (!slot.IsEmpty && slot.Item.Id == itemId) total += slot.Quantity;
        return total;
    }

    public bool AddItem(InventoryItem item, int quantity = 1)
    {
        if (item == null || quantity <= 0) return false;
        if (string.IsNullOrWhiteSpace(item.Id) || item.MaxStack < 1) return false;
        long free = 0;
        foreach (var s in _slots)
        {
            if (s.IsEmpty) free += item.MaxStack;
            else if (s.Item.Id == item.Id)
            {
                if (s.Item.MaxStack != item.MaxStack) return false;
                free += item.MaxStack - s.Quantity;
            }
        }
        if (free < quantity) return false;
        int remaining = quantity;

        foreach (var slot in _slots)
        {
            if (!slot.IsEmpty && slot.Item.Id == item.Id && slot.Quantity < item.MaxStack)
            {
                int moved = Mathf.Min(remaining, item.MaxStack - slot.Quantity);
                slot.Quantity += moved;
                remaining -= moved;
                if (remaining == 0) { RefreshUi(); EmitSignal(SignalName.InventoryChanged); return true; }
            }
        }

        foreach (var slot in _slots)
        {
            if (slot.IsEmpty)
            {
                int moved = Mathf.Min(remaining, item.MaxStack);
                slot.Item = item;
                slot.Quantity = moved;
                remaining -= moved;
                if (remaining == 0) { RefreshUi(); EmitSignal(SignalName.InventoryChanged); return true; }
            }
        }

        RefreshUi();
        EmitSignal(SignalName.InventoryChanged);
        return remaining == 0;
    }

    public int RemoveById(string itemId, int quantity, int preferredSlot = -1)
    {
        if (string.IsNullOrEmpty(itemId) || quantity <= 0) return 0;
        int toRemove = quantity;
        if (preferredSlot >= 0 && preferredSlot < _slots.Count) RemoveFromSlot(_slots[preferredSlot], itemId, ref toRemove);
        foreach (var slot in _slots)
        {
            if (toRemove <= 0) break;
            RemoveFromSlot(slot, itemId, ref toRemove);
        }
        int removed = quantity - toRemove;
        if (removed > 0) { RefreshUi(); EmitSignal(SignalName.InventoryChanged); }
        return removed;
    }

    private static void RemoveFromSlot(InventorySlotData slot, string itemId, ref int amount)
    {
        if (slot.IsEmpty || slot.Item.Id != itemId) return;
        int removed = Mathf.Min(amount, slot.Quantity);
        slot.Quantity -= removed;
        amount -= removed;
        if (slot.Quantity <= 0) { slot.Item = null; slot.Quantity = 0; }
    }

    public bool SwapSlots(int firstIndex, int secondIndex)
    {
        if (firstIndex < 0 || secondIndex < 0 || firstIndex >= _slots.Count || secondIndex >= _slots.Count) return false;
        (_slots[firstIndex], _slots[secondIndex]) = (_slots[secondIndex], _slots[firstIndex]);
        RefreshUi();
        EmitSignal(SignalName.InventoryChanged);
        return true;
    }

    public bool SetSlot(int index, InventoryItem item, int quantity)
    {
        if (index < 0 || index >= _slots.Count || quantity < 0) return false;
        _slots[index].Item = quantity > 0 ? item : null;
        _slots[index].Quantity = item == null ? 0 : Mathf.Min(quantity, item.MaxStack);
        RefreshUi();
        EmitSignal(SignalName.InventoryChanged);
        return true;
    }

    public void ClearSlot(int index) => SetSlot(index, null, 0);

    private void RefreshUi()
    {
        if (_slotButtons.Count == 0) return;
        int used = 0;
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            var button = _slotButtons[i];
            button.Text = "";
            if (button.GetChildCount() == 0)
            {
                var image = new TextureRect { Position = new Vector2(4, 3), Size = new Vector2(SlotSize.X - 8, SlotSize.Y - 25), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore };
                button.AddChild(image);
                var caption = new Label { ClipText = true, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
                caption.AddThemeFontSizeOverride("font_size", 12);
                button.AddChild(caption);
                var count = new Label { Position = new Vector2(0, 2), Size = new Vector2(SlotSize.X - 5, 18), HorizontalAlignment = HorizontalAlignment.Right, MouseFilter = MouseFilterEnum.Ignore };
                count.AddThemeFontSizeOverride("font_size", 13);
                count.AddThemeConstantOverride("outline_size", 5);
                button.AddChild(count);
            }
            var icon = button.GetChild<TextureRect>(0);
            icon.Texture = slot.IsEmpty ? null : slot.Item.Icon;
            var name = button.GetChild<Label>(1);
            name.Position = new Vector2(3, icon.Texture == null ? SlotSize.Y / 2 - 9 : SlotSize.Y - 21);
            name.Size = new Vector2(SlotSize.X - 6, 18);
            name.Text = slot.IsEmpty ? "" : slot.Item.DisplayName;
            button.GetChild<Label>(2).Text = slot.IsEmpty ? "" : $"×{slot.Quantity}";
            button.TooltipText = string.Empty;
            if (!slot.IsEmpty)
            {
                var info = slot.Item;
                string details = string.IsNullOrWhiteSpace(info.Description)
                    ? "" : "\n" + info.Description.Trim();
                button.TooltipText = $"{info.DisplayName}{details}\n\n" +
                    $"В слоте: {slot.Quantity} / {info.MaxStack}\n" +
                    $"Всего в инвентаре: {GetQuantityById(info.Id)}";
            }
            button.Modulate = i == _selectedIndex ? new Color("#72c7ff") : Colors.White;
            if (!slot.IsEmpty) used++;
        }
        if (_capacityLabel != null) _capacityLabel.Text = $"{used} / {Capacity}";
        if (_selectedLabel != null) _selectedLabel.Text = SelectOnly
            ? (_selectedIndex < 0 ? "Выберите предмет мышью" : $"Выбран слот {_selectedIndex + 1}")
            : (_selectedIndex < 0 ? "ЛКМ: выбрать и поменять местами  •  ПКМ: убрать 1" : $"Выбран слот {_selectedIndex + 1} — выберите второй слот");
    }
}
