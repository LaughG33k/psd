# Godot 4.5 C# — UI инвентаря 5×5

Готовый минимальный компонент инвентаря для 3D-проекта на Godot 4.5. UI строится кодом, поэтому отдельная сцена не обязательна.

## Файлы

- `InventoryItem.cs` — описание предмета: `Id`, название, `Icon`, максимальный размер стака.
- `InventorySlotData.cs` — данные слота: предмет и количество.
- `InventoryGrid.cs` — визуальная сетка 5×5 и API хранения предметов.
- `InventoryDemo.cs` — пример подключения к `Node3D`.
- `inventory_theme.tres` — тёмная тема для панели и слотов.

## Подключение

1. Создайте проект Godot 4.5 с поддержкой .NET.
2. Добавьте C#-файлы в папку проекта.
3. Добавьте `InventoryDemo.cs` на любой `Node3D` (например, на корневой узел игровой сцены).
4. При необходимости назначьте `.tres` в инспекторе на поле `InventoryDemo.InventoryTheme`.
5. Для предметов укажите `Icon` — любую текстуру из проекта. Для демо перетащите potion.svg в PotionIcon. Без картинки отображаются название и количество. Соберите проект .NET перед настройкой инспектора. Для кликов нужен видимый курсор.

## API `InventoryGrid`

```csharp
bool AddItem(InventoryItem item, int quantity = 1); // Если места нет, ничего не добавляет
InventoryItem GetItemById(string id); // null, если отсутствует
InventorySlotData TakeById(string id, int quantity); // Забрать ровно указанное количество или вернуть null без изменений
InventorySlotData GetSlot(int index);
InventorySlotData GetSlot(int column, int row);
int GetQuantityById(string itemId);
int RemoveById(string itemId, int quantity, int preferredSlot = -1); // Возвращает фактически удалённое число
bool SwapSlots(int firstIndex, int secondIndex);
bool SetSlot(int index, InventoryItem item, int quantity);
void ClearSlot(int index);
```

Индексы идут слева направо, сверху вниз: `0..24`.

## Клик по UI

- ЛКМ по слоту выбирает его.
- ЛКМ по другому слоту меняет выбранные слоты местами.
- ПКМ по заполненному слоту удаляет одну единицу предмета.

## Важно

UI и логика разделены: `InventoryGrid` хранит данные и обновляет отображение. Сигнал `InventoryChanged` вызывается после добавления, удаления, обмена или очистки слота. Код подготовлен статически; запуск и сборка выполняются в редакторе Godot.
