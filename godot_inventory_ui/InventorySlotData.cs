using Godot;

[GlobalClass]
public partial class InventorySlotData : Resource
{
    [Export] public InventoryItem Item { get; set; }
    [Export(PropertyHint.Range, "0,999,1")] public int Quantity { get; set; }

    public bool IsEmpty => Item == null || Quantity <= 0;

    public InventorySlotData() { }

    public InventorySlotData(InventoryItem item, int quantity)
    {
        Item = item;
        Quantity = Mathf.Max(0, quantity);
    }

    public InventorySlotData DuplicateSlot()
    {
        return new InventorySlotData(Item, Quantity);
    }
}
