using Godot;

[GlobalClass]
public partial class InventoryItem : Resource
{
    [Export(PropertyHint.MultilineText)]
    public string Description { get; set; } = "";

    [Export] public string Id { get; set; } = "item";
    [Export] public string DisplayName { get; set; } = "Item";
    [Export] public Texture2D Icon { get; set; }
    [Export(PropertyHint.Range, "1,999,1")] public int MaxStack { get; set; } = 99;

    public InventoryItem() { }

    public InventoryItem(string id, string displayName, Texture2D icon = null, int maxStack = 99)
    {
        Id = id;
        DisplayName = displayName;
        Icon = icon;
        MaxStack = Mathf.Max(1, maxStack);
    }
}
