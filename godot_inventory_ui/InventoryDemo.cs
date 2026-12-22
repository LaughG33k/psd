using Godot;

public partial class InventoryDemo : Node3D
{
	[Export] public Theme InventoryTheme { get; set; }
	[Export] public Texture2D PotionIcon { get; set; }
	[Export] public Texture2D StoneIcon { get; set; }

	private InventoryGrid _inventory;
	private Input.MouseModeEnum _previousMouseMode;
	public bool IsInventoryOpen => _inventory?.Visible == true;

	public override void _Ready()
	{
		_inventory = new InventoryGrid
		{
			Name = "InventoryGrid",
			InventoryTheme = InventoryTheme,
			AnchorLeft = 0.5f,
			AnchorTop = 0.5f,
			AnchorRight = 0.5f,
			AnchorBottom = 0.5f,
			OffsetLeft = -220,
			OffsetTop = -260,
			OffsetRight = 220,
			OffsetBottom = 260,
			Visible = false
		};

		var canvas = new CanvasLayer { Name = "InventoryCanvas", Layer = 10 };
		AddChild(canvas);
		canvas.AddChild(_inventory);

		var potion = new InventoryItem("potion_health", "Зелье", PotionIcon, 10);
		var stone = new InventoryItem(
	"stone",
	"Камень",
	StoneIcon,
	50
)
{
	Description = "Обычный камень.\n" +
				  "Используется для строительства.\n" +
				  "Редкость: Обычный\n" +
                  "Вес: 0.5 кг"
};
		_inventory.AddItem(potion, 3);
		_inventory.AddItem(stone, 27);
	}

	public override void _Input(InputEvent @event)
	{
		if (@event is not InputEventKey key || !key.Pressed || key.Echo)
			return;

		if (key.PhysicalKeycode == Key.I || (IsInventoryOpen && key.Keycode == Key.Escape))
		{
			SetInventoryOpen(!IsInventoryOpen);
			GetViewport().SetInputAsHandled();
		}
	}

	public void SetInventoryOpen(bool open)
	{
		if (_inventory == null || IsInventoryOpen == open) return;
		if (open) _previousMouseMode = Input.MouseMode;
		_inventory.Visible = open;
		Input.MouseMode = open ? Input.MouseModeEnum.Visible : _previousMouseMode;
	}

	public override void _ExitTree()
	{
		if (IsInventoryOpen) Input.MouseMode = _previousMouseMode;
	}
}
