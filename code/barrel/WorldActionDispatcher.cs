using Godot;
using System;
using System.Collections.Generic;

public class WorldActionDispatcher
{
    private readonly Node3D _wrldActions;
    private readonly string _metaKey;
    private readonly Dictionary<string, Action<string[]>> _actionHandlers;

    public WorldActionDispatcher(Node3D wrldActions, string metaKey = "DeactivetedObj")
    {
        _wrldActions = wrldActions;
        _metaKey = metaKey;
        _actionHandlers = new Dictionary<string, Action<string[]>>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Регистрирует действие и привязывает к нему делегат (можно вызывать из внешнего класса)
    /// </summary>
    public void RegisterAction(string actionName, Action<string[]> handler)
    {
        if (!string.IsNullOrWhiteSpace(actionName) && handler != null)
        {
            _actionHandlers[actionName.Trim()] = handler;
        }
    }

    /// <summary>
    /// Удаляет обработчик действия
    /// </summary>
    public void UnregisterAction(string actionName)
    {
        if (!string.IsNullOrWhiteSpace(actionName))
        {
            _actionHandlers.Remove(actionName.Trim());
        }
    }

    /// <summary>
    /// Основной метод: читает массив строк из метадаты, извлекает действие и вызывает нужный делегат
    /// </summary>
    public void Process()
    {
        if (_wrldActions == null || !GodotObject.IsInstanceValid(_wrldActions) || !_wrldActions.HasMeta(_metaKey))
            return;

        Variant metaVar = _wrldActions.GetMeta(_metaKey);
        string[] commands = ExtractStringArray(metaVar);

        if (commands.Length == 0)
            return;

        // Очищаем массив команд в метадате сразу после считывания
        _wrldActions.SetMeta(_metaKey, new Godot.Collections.Array<string>());

        foreach (string rawCommand in commands)
        {
            if (string.IsNullOrWhiteSpace(rawCommand))
                continue;

            // Разбиваем строку формата "действие:нагрузка1:нагрузка2"
            string[] parts = rawCommand.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length == 0 || string.IsNullOrEmpty(parts[0]))
                continue;

            string actionKey = parts[0];
            string[] payloads = parts.Length > 1 ? parts[1..] : Array.Empty<string>();

            if (_actionHandlers.TryGetValue(actionKey, out Action<string[]> handler))
            {
                handler?.Invoke(payloads);
            }
            else
            {
                GD.PushWarning($"WorldActionDispatcher: Не зарегистрировано действие '{actionKey}' (строка: '{rawCommand}')");
            }
        }
    }

    private string[] ExtractStringArray(Variant metaVar)
    {
        if (metaVar.VariantType == Variant.Type.PackedStringArray)
            return metaVar.AsStringArray();

        if (metaVar.VariantType == Variant.Type.Array)
        {
            var godotArray = metaVar.AsGodotArray<string>();
            string[] result = new string[godotArray.Count];
            for (int i = 0; i < godotArray.Count; i++)
                result[i] = godotArray[i];
            return result;
        }

        if (metaVar.VariantType == Variant.Type.String)
            return new[] { metaVar.AsString() };

        return Array.Empty<string>();
    }
}
