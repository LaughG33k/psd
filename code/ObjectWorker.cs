using Godot;
using System.Globalization;

public partial class ObjectWorker: Node3D {

    [Export] public RigidBody3D Player;
    [Export] public Node3D WrldActions;


    private IdWithObj currentObjectFromPool;

    private ObjectSpawner _spawner;
    private ObjectPool _objPool;
    private WorldActionDispatcher _actionDispatcher;

    public override void _Ready()
    {

        _actionDispatcher = new WorldActionDispatcher(this, "DeactivetedObj");
        _actionDispatcher.RegisterAction("spawn", OnSpawnCommand);

        _spawner = new ObjectSpawner(this ){
            Player = (Node3D)Player,
            isActive = false
        };

        _objPool = new ObjectPool(this, "/Users/user/psfd/prefabs");

        _objPool.CreateObj("cube", 50);
        _objPool.CreateObj("kernel", 100);
    }

    public override void _UnhandledInput(InputEvent @event){
        if (@event.IsActionPressed("start_placing")){
            currentObjectFromPool = _objPool.GetObjByID("cube");

            _spawner.TargetObject = currentObjectFromPool.Obj;
            _spawner.isActive = true;


        }

        if (@event.IsActionPressed("place_object")){
            _objPool.RemoveFromInactive(currentObjectFromPool.id);
            currentObjectFromPool = new IdWithObj{};
        }
    }
    public override void _PhysicsProcess(double delta)
	{
		_spawner.ProcessSpawner();
	}

    public override void _Process(double data) {
    //    _actionDispatcher.Process();
    }

    private void OnSpawnCommand(string[] payloads)
    {
        // Ожидаем: payloads[0] = ID объекта, payloads[1] = "x,y,z"
        if (payloads.Length < 2) return;

        string itemId = payloads[0];
        string[] coords = payloads[1].Split(',');

        if (coords.Length == 3 &&
            float.TryParse(coords[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(coords[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
            float.TryParse(coords[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
        {
            Vector3 spawnPos = new Vector3(x, y, z);
            GD.Print($"Спавним {itemId} в точке {spawnPos}");
            // RigidBody3D cannonballBody = _objPool.GetObjByID(itemId);
            // ObjectSpawner.SpawnPhysicalObject(cannonballBody, spawnPos);
        }
    }
}
