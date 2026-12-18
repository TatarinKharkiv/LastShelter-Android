using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace LastShelter
{
    // Проверочная сцена системы 1: ресурсы существуют в контейнерах мира с момента создания.
    // При повторном запуске новые ресурсы не выдаются.
    public sealed class InventoryDemo : MonoBehaviour
    {
        [Serializable] private sealed class CatalogFile { public List<ItemDefinition> items; }
        private InventoryEngine engine;
        private ItemCatalog catalog;
        private InventoryState view;
        private Task pending;
        private string message = "";
        private string selected = "wood";
        private string nearby = "";
        private bool inventoryOpen;
        private bool shuttingDown;
        private float nextSnapshot;
        private Transform player;
        private CharacterController controller;
        private readonly Dictionary<string, Vector3> lootPositions = new Dictionary<string, Vector3>();
        private Vector2 scroll;
        private Vector2 movement;
        private int joystickFinger = -1;
        private Vector2 joystickOrigin;
        private Camera worldCamera;
        private Vector3 cameraOffset = new Vector3(-11, 14, -11);
        private GameplayCatalog gameplay;
        private double sessionSeconds;
        private float nextCheckpoint;
        private bool buildMode;
        private string buildType = "foundation";
        private int gridX;
        private int gridZ;
        private int buildRotation;
        private GameObject ghost;
        private Material ghostMaterial;
        private readonly Dictionary<string, GameObject> nodeVisuals = new Dictionary<string, GameObject>();
        private readonly Dictionary<string, GameObject> buildingVisuals = new Dictionary<string, GameObject>();
        private Material buildingMaterial;
        private Material stoneBuildingMaterial, reinforcedBuildingMaterial;
        private Material baseAccentMaterial;
        private StorageVisual storageVisual;
        private bool checkpointRequested;
        private float nextCombatTick;
        private readonly Dictionary<string, GameObject> enemyVisuals = new Dictionary<string, GameObject>();
        private Material enemyMaterial;
        private Light sun;
        private bool respawnRequested;
        private bool operationWasSimulation;
        private bool raidWasActive;
        private AudioSource effects;
        private AudioClip hitSound, successSound;
        private int previousHealth = 100;
        private int previousEnemies;
        private WorldFeedback feedback;
        private StatusHud statusHud;
        private long backpackGrams;
        private ActionHud actionHud;
        private readonly HashSet<int> uiFingers = new HashSet<int>();

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 30;
            try
            {
                var asset = Resources.Load<TextAsset>("items");
                if (asset == null) throw new InvalidOperationException("Не найден каталог items.json.");
                catalog = new ItemCatalog(JsonUtility.FromJson<CatalogFile>(asset.text).items);
                gameplay = JsonUtility.FromJson<GameplayCatalog>(Resources.Load<TextAsset>("gameplay").text);
                gameplay.Validate(catalog);
                var store = new FileInventoryStore(Path.Combine(Application.persistentDataPath, "Worlds", "demo-world"), new CompressedJsonCodec());
                try { engine = new InventoryEngine(CreateInitial(), catalog, store, gameplay); }
                catch { store.Dispose(); throw; }
                view = engine.CaptureState();
                message = string.IsNullOrEmpty(store.RecoveryMessage) ? "Мир загружен. Соберите ресурсы у ящиков." : store.RecoveryMessage;
                nextSnapshot = Time.unscaledTime + 60;
                nextCheckpoint = Time.unscaledTime + 30;
                sessionSeconds = view.survival.activeSeconds;
                raidWasActive = view.survival.raid.active;
                BuildEnvironment();
                RefreshWorldVisuals();
                backpackGrams = new InventoryRules(catalog).Weight(view.containers.Single(c => c.id == "player"));
                previousHealth = view.survival.combat.health; previousEnemies = view.survival.combat.enemies.Count;
            }
            catch (Exception ex) { message = "Не удалось открыть мир: " + ex.Message; Debug.LogException(ex); }
        }

        private InventoryState CreateInitial()
        {
            var state = new InventoryState { worldId = "demo-world" };
            state.containers.Add(new ContainerState { id = "player", slotLimit = 12, weightLimitGrams = 15000 });
            state.containers.Add(new ContainerState { id = "storage", slotLimit = 40, weightLimitGrams = 100000 });
            AddLoot(state, "forest-crate", "wood", 20);
            AddLoot(state, "quarry-crate", "stone", 20);
            AddLoot(state, "ruins-crate", "scrap", 10);
            var supplies = new ContainerState { id = "supplies-crate", slotLimit = 4, weightLimitGrams = 20000 };
            supplies.stacks.Add(new ItemStack { instanceId = "initial-water", itemId = "water", count = 5 });
            supplies.stacks.Add(new ItemStack { instanceId = "initial-bandage", itemId = "bandage", count = 5 });
            state.containers.Add(supplies);
            return state;
        }
        private static void AddLoot(InventoryState state, string id, string item, int count)
        {
            state.containers.Add(new ContainerState { id = id, slotLimit = 4, weightLimitGrams = 30000,
                stacks = new List<ItemStack> { new ItemStack { instanceId = "initial-" + item, itemId = item, count = count } } });
        }

        private void Update()
        {
            if (pending != null && pending.IsCompleted)
            {
                if (pending.IsFaulted) { message = "Операция не подтверждена: " + pending.Exception.GetBaseException().Message; Debug.LogException(pending.Exception); }
                else
                {
                    var before = view;
                    view = engine.CaptureState(); RefreshWorldVisuals();
                    ShowWorldChanges(before, view);
                    backpackGrams = new InventoryRules(catalog).Weight(view.containers.Single(c => c.id == "player"));
                    if (effects != null)
                    {
                        if (view.survival.combat.health < previousHealth || view.survival.combat.enemies.Count < previousEnemies) effects.PlayOneShot(hitSound, .35f);
                        else if (!operationWasSimulation) effects.PlayOneShot(successSound, .12f);
                    }
                    previousHealth = view.survival.combat.health; previousEnemies = view.survival.combat.enemies.Count;
                    if (!operationWasSimulation) message = "Сохранено на устройстве · ревизия " + view.revision;
                    if (respawnRequested || (raidWasActive && !view.survival.raid.active))
                    {
                        controller.enabled = false; player.position = new Vector3(view.survival.playerX, view.survival.playerY, view.survival.playerZ); controller.enabled = true;
                    }
                }
                pending = null;
                respawnRequested = false;
                operationWasSimulation = false;
                raidWasActive = view.survival.raid.active;
            }
            if (engine == null || shuttingDown) return;
            if (Application.isFocused) sessionSeconds += Time.unscaledDeltaTime;
            if (pending == null && player != null && (checkpointRequested || Time.unscaledTime >= nextCheckpoint))
            {
                checkpointRequested = false;
                SubmitWorld(InventoryAction.Checkpoint);
                nextCheckpoint = Time.unscaledTime + 30;
            }
            if (Time.unscaledTime >= nextSnapshot && pending == null)
            { QueueSnapshot(); nextSnapshot = Time.unscaledTime + 60; }
            if (pending == null && player != null && Application.isFocused && Time.unscaledTime >= nextCombatTick)
            {
                SubmitWorld(InventoryAction.CombatTick);
                nextCombatTick = Time.unscaledTime + (view.survival.combat.enemies.Count > 0 ? .2f : 1f);
            }
            if (player == null) return;
            foreach (var touch in Input.touches)
            {
                if (touch.phase == TouchPhase.Began && actionHud != null && actionHud.Contains(touch.position)) uiFingers.Add(touch.fingerId);
                if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled) uiFingers.Remove(touch.fingerId);
            }
            if (Input.touchCount == 0) uiFingers.Clear();
            movement = Vector2.zero;
            if (!inventoryOpen)
            {
                movement = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
                foreach (var touch in Input.touches)
                {
                    if (uiFingers.Contains(touch.fingerId)) continue;
                    if (touch.phase == TouchPhase.Began && touch.position.x < Screen.width * .3f && touch.position.y < Screen.height * .35f && joystickFinger < 0)
                    { joystickFinger = touch.fingerId; joystickOrigin = touch.position; }
                    if (touch.fingerId != joystickFinger) continue;
                    if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled) joystickFinger = -1;
                    else movement = Vector2.ClampMagnitude((touch.position - joystickOrigin) / (Screen.height * .12f), 1);
                }
                if (Input.touchCount == 0) joystickFinger = -1;
            }
            else joystickFinger = -1;
            if (view.survival.combat.health == 0) movement = Vector2.zero;
            var forward = Vector3.ProjectOnPlane(worldCamera.transform.forward, Vector3.up).normalized;
            var right = Vector3.ProjectOnPlane(worldCamera.transform.right, Vector3.up).normalized;
            Vector3 motion = Vector3.ClampMagnitude(forward * movement.y + right * movement.x, 1);
            controller.Move((motion * 4f + Vector3.down * 3f) * Time.deltaTime);
            if (motion.sqrMagnitude > .01f) player.rotation = Quaternion.Slerp(player.rotation, Quaternion.LookRotation(motion), Time.deltaTime * 12);
            nearby = lootPositions.Where(p => Vector3.Distance(player.position, p.Value) < 2.8f)
                .Where(p => !nodeVisuals.ContainsKey(p.Key) || nodeVisuals[p.Key].activeSelf)
                .OrderBy(p => Vector3.Distance(player.position, p.Value)).Select(p => p.Key).FirstOrDefault() ?? "";
            if (buildMode) UpdateGhost();
            if (sun != null)
            {
                bool night = sessionSeconds % 1200 >= 840;
                sun.intensity = night ? .25f : 1.25f;
            }
            if (!inventoryOpen && !buildMode && pending == null && Input.GetKeyDown(KeyCode.Space)) SubmitWorld(InventoryAction.Attack);
            if (!inventoryOpen && !buildMode && pending == null && Input.GetKeyDown(KeyCode.E))
            {
                var door = NearestDoor(); if (door != null) SetDoor(door);
            }
            if (!inventoryOpen && !buildMode && pending == null)
                for (int slot = 0; slot < 4; slot++)
                    if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + slot))) UseQuickSlot(slot);
        }
        private void LateUpdate()
        {
            if (worldCamera == null || player == null) return;
            worldCamera.transform.position = Vector3.Lerp(worldCamera.transform.position, player.position + cameraOffset, 1 - Mathf.Exp(-6 * Time.deltaTime));
            worldCamera.transform.rotation = Quaternion.LookRotation(-cameraOffset);
            if (statusHud != null && view != null)
                statusHud.Present(view.survival.combat.health, backpackGrams, view.containers.Single(c => c.id == "player").weightLimitGrams, message);
            if (actionHud != null && view != null) actionHud.Present(view, catalog, pending != null, inventoryOpen, buildMode, sessionSeconds);
        }
        private void ShowWorldChanges(InventoryState before, InventoryState after)
        {
            if (feedback == null || before == null) return;
            bool durable = after.revision > before.revision;
            if (after.survival.combat.health < before.survival.combat.health)
                feedback.Emit(player.position, new Color(1, .25f, .16f), .9f);
            foreach (var enemy in before.survival.combat.enemies)
            {
                var next = after.survival.combat.enemies.FirstOrDefault(e => e.id == enemy.id);
                if ((next == null && !respawnRequested && after.survival.raid.active == before.survival.raid.active) || (next != null && next.health < enemy.health))
                    feedback.Emit(new Vector3(enemy.x, 0, enemy.z), new Color(1, .35f, .15f), .7f);
            }
            foreach (var building in after.survival.buildings)
            {
                var old = before.survival.buildings.FirstOrDefault(b => b.id == building.id);
                if (durable && (old == null || old.level < building.level || old.health < building.health))
                    feedback.Emit(new Vector3(building.gridX * 2, 0, building.gridZ * 2), new Color(.35f, 1, .65f), 1.5f);
                else if (old != null && old.health > building.health)
                    feedback.Emit(new Vector3(building.gridX * 2, 0, building.gridZ * 2), new Color(1, .6f, .25f));
            }
            if (durable && after.survival.storageLevel > before.survival.storageLevel)
                feedback.Emit(Vector3.one, new Color(.35f, 1, .65f), 1.4f);
        }
        private void Submit(InventoryAction action, string from, string to = "", string item = "", int count = 0)
        {
            if (engine == null || pending != null || shuttingDown) return;
            var c = new InventoryCommand { operationId = Guid.NewGuid().ToString("N"), action = action,
                sourceId = from, targetId = to, itemId = item, count = count,
                expectedSourceVersion = view.containers.Single(x => x.id == from).version,
                expectedTargetVersion = string.IsNullOrEmpty(to) ? -1 : view.containers.Single(x => x.id == to).version };
            message = "Сохранение…";
            var e = engine;
            pending = Task.Run(() => e.Execute(c));
        }
        private void QueueSnapshot()
        {
            if (engine == null || pending != null || shuttingDown) return;
            var e = engine;
            pending = Task.Run(() => e.SaveSnapshot());
        }

        private void OnGUI()
        {
            float scale = Mathf.Min(Screen.width / 960f, Screen.height / 540f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float width = Screen.width / scale, height = Screen.height / scale;
            GUI.skin.label.fontSize = 17; GUI.skin.button.fontSize = 17;
            if (statusHud == null)
            {
                GUI.Box(new Rect(16, 16, width - 32, 76), "");
                GUI.Label(new Rect(30, 23, width - 60, 28), "ПОСЛЕДНЕЕ УБЕЖИЩЕ · добыча, крафт и строительство");
                GUI.Label(new Rect(30, 53, width - 60, 34), message);
            }
            if (engine == null || view == null) return;
            GUI.enabled = pending == null;
            var combat = view.survival.combat;
            DrawMinimap(width);
            GUI.Label(new Rect(20, 96, width - 240, 30), "Здоровье " + combat.health + "/100 · день " + (1 + (int)(sessionSeconds / 1200)) +
                " · " + (combat.hordeActive ? "ОРДА: волна " + combat.wave + "/3 · враги " + combat.enemies.Count : "Побед: " + combat.victories));
            if (!inventoryOpen && !buildMode)
            {
                if (actionHud == null && GUI.Button(new Rect(width - 195, height - 264, 175, 52), combat.health == 0 ? "Возродиться" : "Атака / Space"))
                    SubmitWorld(combat.health == 0 ? InventoryAction.Respawn : InventoryAction.Attack);
                if (actionHud == null && GUI.Button(new Rect(width - 195, height - 328, 175, 52), "Бинт +35 HP")) SubmitWorld(InventoryAction.Heal);
                if (GUI.Button(new Rect(20, 138, 195, 42), "Испытание орды")) SubmitWorld(InventoryAction.StartHorde);
                if ((combat.pendingRewards > 0 || (!view.survival.raid.active && view.survival.raid.pendingCargo > 0)) && GUI.Button(new Rect(225, 138, 195, 42), "Забрать награду")) SubmitWorld(InventoryAction.ClaimReward);
                if (combat.health == 0) GUI.Label(new Rect(20, 190, 500, 40), "Нокдаун: до возрождения " + Math.Max(0, (int)Math.Ceiling(combat.downUntil - sessionSeconds)) + " с");
                var raid = view.survival.raid;
                if (!raid.active)
                {
                    if (GUI.Button(new Rect(20, 188, 195, 42), "Рейд: склад груза")) SubmitWorld(InventoryAction.StartRaid);
                }
                else
                {
                    GUI.Label(new Rect(20, 235, width - 250, 42), "РЕЙД · осталось " + Math.Max(0, (int)(raid.deadline - sessionSeconds)) + " с · " + (raid.checkpoint ? "Вернитесь к зелёному кругу" : "Груз: жёлтый маркер (23, −12)"));
                    if (GUI.Button(new Rect(20, 188, 155, 42), raid.checkpoint ? "Эвакуация" : "Забрать груз")) SubmitWorld(raid.checkpoint ? InventoryAction.Evacuate : InventoryAction.RaidCheckpoint);
                    if (GUI.Button(new Rect(180, 188, 155, 42), "Вернуться домой")) SubmitWorld(InventoryAction.AbortRaid);
                }
            }
            if (actionHud == null && GUI.Button(new Rect(width - 195, height - 72, 175, 52), inventoryOpen ? "Закрыть" : "Рюкзак")) ToggleInventory();
            if (buildMode) { DrawBuildingUI(width, height); GUI.enabled = true; return; }
            if (!inventoryOpen)
            {
                if (actionHud == null) DrawQuickSlots(width, height);
                var nearbyDoor = NearestDoor();
                GUI.enabled = pending == null && combat.health > 0 && !view.survival.raid.active;
                if (nearbyDoor != null && !view.survival.raid.active && GUI.Button(new Rect(225, 235, 195, 42), nearbyDoor.isOpen ? "Закрыть дверь / E" : "Открыть дверь / E")) SetDoor(nearbyDoor);
                GUI.enabled = pending == null;
                GUI.Label(new Rect(20, 278, width - 250, 48), PlayerHudRules.Objective(view.survival.hud));
                GUI.Box(new Rect(45, height - 185, 100, 100), "ДВИЖЕНИЕ");
                GUI.Box(new Rect(83 + movement.x * 32, height - 147 - movement.y * 32, 24, 24), "●");
                GUI.Label(new Rect(20, height - 78, width - 230, 65), "WASD / левый стик касанием · подойдите к ящику\nРюкзак → склад доступен только рядом с убежищем");
                if (!string.IsNullOrEmpty(nearby) && nearby != "storage" && GUI.Button(new Rect(width - 195, height - 136, 175, 52), nodeVisuals.ContainsKey(nearby) ? "Добыть" : "Собрать"))
                {
                    if (nodeVisuals.ContainsKey(nearby)) SubmitWorld(InventoryAction.Harvest, entity: nearby);
                    else Submit(InventoryAction.TransferAll, nearby, "player");
                }
                if (nearby == "storage" && GUI.Button(new Rect(width - 195, height - 136, 175, 52), "Склад")) inventoryOpen = true;
                if (GUI.Button(new Rect(width - 195, height - 200, 175, 52), "Строить"))
                {
                    buildMode = true; gridX = Mathf.RoundToInt(player.position.x / 2);
                    gridZ = Mathf.RoundToInt((player.position.z - 3) / 2); UpdateGhost();
                }
                var node = view.survival.nodes.FirstOrDefault(n => n.id == nearby);
                if (node != null) GUI.Label(new Rect(20, 327, width - 250, 50), "Ресурс: " + catalog.Get(node.itemId).displayName + " · осталось " + node.remaining + "/" + node.capacity);
            }
            else
            {
                float panelWidth = Mathf.Min(760, width - 40);
                GUILayout.BeginArea(new Rect(20, 108, panelWidth, height - 200), GUI.skin.box);
                scroll = GUILayout.BeginScrollView(scroll);
                GUILayout.Label("БАЗА · " + view.survival.buildings.Count + "/" + gameplay.buildingLimit + " построек · повреждено: " +
                    view.survival.buildings.Count(b => b.health < BaseBuildingRules.MaxHealth(b, gameplay)));
                foreach (var building in view.survival.buildings.OrderBy(b => b.gridZ).ThenBy(b => b.gridX).ThenBy(b => b.definitionId))
                    if (GUILayout.Button(BuildingLabel(building), GUILayout.Height(42)))
                    { gridX = building.gridX; gridZ = building.gridZ; buildType = building.definitionId; buildRotation = building.rotation; inventoryOpen = false; buildMode = true; UpdateGhost(); }
                var rules = new InventoryRules(catalog);
                foreach (string id in new[] { "player", "storage" })
                {
                    var container = view.containers.Single(x => x.id == id);
                    GUILayout.Label((id == "player" ? "РЮКЗАК" : "ОБЩИЙ СКЛАД") + " · " + container.stacks.Count + "/" + container.slotLimit + " слотов · " + rules.Weight(container) / 1000f + " кг");
                    foreach (var stack in container.stacks)
                        if (GUILayout.Button(catalog.Get(stack.itemId).displayName + " × " + stack.count +
                            ((stack.itemId == "axe" || stack.itemId == "pickaxe") ? " · прочность " + stack.durability + "%" : "") +
                            (selected == stack.itemId ? " ◀" : ""), GUILayout.Height(38))) selected = stack.itemId;
                }
                GUILayout.BeginHorizontal();
                GUI.enabled = pending == null && nearby == "storage";
                if (GUILayout.Button("Сложить всё", GUILayout.Height(44))) Submit(InventoryAction.TransferAll, "player", "storage");
                if (GUILayout.Button("Забрать всё", GUILayout.Height(44))) Submit(InventoryAction.TransferAll, "storage", "player");
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("В склад: 1", GUILayout.Height(44))) Submit(InventoryAction.Transfer, "player", "storage", selected, 1);
                if (GUILayout.Button("Из склада: 1", GUILayout.Height(44))) Submit(InventoryAction.Transfer, "storage", "player", selected, 1);
                GUILayout.EndHorizontal();
                GUI.enabled = pending == null;
                DrawWorkshopUI();
                GUILayout.Label("БЫСТРЫЕ СЛОТЫ · выберите предмет выше и назначьте; клавиши 1–4");
                GUILayout.BeginHorizontal();
                for (int slot = 0; slot < 4; slot++)
                {
                    GUI.enabled = pending == null && PlayerHudRules.Supported(selected);
                    if (GUILayout.Button("В слот " + (slot + 1), GUILayout.Height(42))) AssignQuickSlot(slot, selected);
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                GUI.enabled = pending == null;
                for (int slot = 0; slot < 4; slot++)
                    if (GUILayout.Button("Очистить " + (slot + 1), GUILayout.Height(38))) AssignQuickSlot(slot, "");
                GUILayout.EndHorizontal();
                if (GUILayout.Button("Сортировать рюкзак", GUILayout.Height(42))) Submit(InventoryAction.Sort, "player");
                GUI.enabled = pending == null && (selected == "water" || selected == "bandage");
                if (GUILayout.Button("Проверка расходования: использовать 1", GUILayout.Height(42))) Submit(InventoryAction.Consume, "player", item: selected, count: 1);
                GUI.enabled = pending == null;
                if (GUILayout.Button("Записать резервный снимок", GUILayout.Height(42))) QueueSnapshot();
                GUILayout.Label("КРАФТ · мгновенное изготовление; склад используется в радиусе 8 м");
                foreach (var recipe in gameplay.recipes)
                    if (GUILayout.Button(recipe.displayName + " · " + Costs(recipe.costs), GUILayout.Height(42)))
                        SubmitWorld(InventoryAction.Craft, recipe.id);
                GUILayout.Label("Выбрано: " + catalog.Get(selected).displayName + " · склад: " + (nearby == "storage" ? "рядом" : "подойдите к дому"));
                GUILayout.EndScrollView(); GUILayout.EndArea();
            }
            GUI.enabled = true;
        }

        private void DrawQuickSlots(float width, float height)
        {
            var backpack = view.containers.Single(c => c.id == "player");
            for (int slot = 0; slot < 4; slot++)
            {
                string item = view.survival.hud.quickSlots[slot];
                int count = PlayerHudRules.Count(backpack, item);
                GUI.enabled = pending == null && count > 0 && view.survival.combat.health > 0;
                string label = (slot + 1) + " · " + (item == "" ? "Пусто" : catalog.Get(item).displayName + "\n× " + count);
                if (item == "axe" || item == "pickaxe")
                    label += " · " + backpack.stacks.Where(s => s.itemId == item).Select(s => s.durability).DefaultIfEmpty(0).Max() + "%";
                if (GUI.Button(new Rect(width / 2 - 202 + slot * 102, height - 151, 98, 65), label)) UseQuickSlot(slot);
            }
            GUI.enabled = pending == null;
        }
        private void UseQuickSlot(int slot)
        {
            if (engine == null || pending != null || shuttingDown || player == null) return;
            try
            {
                var command = PlayerHudRules.Use(view, slot, WorldCommand(InventoryAction.Checkpoint));
                operationWasSimulation = false;
                var e = engine; message = "Сохранение…";
                pending = Task.Run(() => e.Execute(command));
            }
            catch (InvalidOperationException ex) { message = ex.Message; }
        }
        private void ToggleInventory()
        {
            if (pending != null || shuttingDown || view == null) return;
            inventoryOpen = !inventoryOpen; buildMode = false; joystickFinger = -1; movement = Vector2.zero;
            if (ghost != null) ghost.SetActive(false);
        }
        private void AssignQuickSlot(int slot, string item)
        {
            if (engine == null || pending != null || shuttingDown || player == null) return;
            var command = WorldCommand(InventoryAction.AssignQuickSlot);
            command.count = slot; command.itemId = item;
            operationWasSimulation = false;
            var e = engine; message = "Сохранение…";
            pending = Task.Run(() => e.Execute(command));
        }
        private void OnApplicationPause(bool pause) { if (pause) { ResetTouch(); RequestCheckpoint(); } }
        private void OnApplicationFocus(bool focus) { if (!focus) { ResetTouch(); RequestCheckpoint(); } }
        private void ResetTouch() { uiFingers.Clear(); joystickFinger = -1; movement = Vector2.zero; }
        private void RequestCheckpoint()
        {
            checkpointRequested = true;
            if (pending == null && player != null && engine != null && !shuttingDown)
            { checkpointRequested = false; SubmitWorld(InventoryAction.Checkpoint); }
        }
        private void OnDestroy()
        {
            shuttingDown = true;
            if (engine == null) return;
            // Не блокируем главный поток: уже поставленная в очередь запись завершится до закрытия store.
            var e = engine;
            InventoryCommand checkpoint = player != null ? WorldCommand(InventoryAction.Checkpoint) : null;
            Action close = () => { try { if (checkpoint != null) { e.Execute(checkpoint); e.SaveSnapshot(); } } finally { e.Dispose(); } };
            if (pending != null) pending.ContinueWith(_ => close()); else Task.Run(close);
            engine = null;
        }

        private Material Material(Color color)
        {
            // Запасные варианты на случай, если URP Lit вырезан из сборки (см. DemoSceneBuilder).
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
            return new Material(shader) { color = color };
        }
        private GameObject Shape(PrimitiveType type, string name, Vector3 position, Vector3 size, Material material, bool solid = true)
        {
            var obj = GameObject.CreatePrimitive(type); obj.name = name; obj.transform.position = position;
            obj.transform.localScale = size; obj.GetComponent<Renderer>().sharedMaterial = material;
            if (!solid) Destroy(obj.GetComponent<Collider>());
            return obj;
        }
        private void BuildEnvironment()
        {
            var earth = Material(new Color(.20f, .24f, .20f)); var wood = Material(new Color(.29f, .21f, .14f));
            enemyMaterial = Material(new Color(.45f, .16f, .15f));
            buildingMaterial = wood;
            stoneBuildingMaterial = Material(new Color(.48f, .49f, .46f));
            reinforcedBuildingMaterial = Material(new Color(.28f, .35f, .39f));
            baseAccentMaterial = Material(new Color(.76f, .68f, .36f));
            var leaves = Material(new Color(.12f, .22f, .16f)); var stone = Material(new Color(.36f, .38f, .36f));
            var rust = Material(new Color(.43f, .24f, .13f)); var clothes = Material(new Color(.31f, .39f, .40f));
            Shape(PrimitiveType.Cube, "Ground", new Vector3(0, -.5f, 0), new Vector3(64, 1, 64), earth);
            Shape(PrimitiveType.Cube, "Depot yard", new Vector3(22, .02f, -16), new Vector3(12, .04f, 16), stone);
            var marker = Material(new Color(.3f, .8f, .42f));
            Shape(PrimitiveType.Cylinder, "Extraction marker", new Vector3(18, .08f, -20), new Vector3(4, .04f, 4), marker, false);
            Shape(PrimitiveType.Cube, "Raid cargo", new Vector3(23, .6f, -12), new Vector3(1.2f, 1.2f, 1.2f), Material(new Color(.9f, .68f, .18f)), false);
            for (int i = 0; i < 5; i++)
            {
                Shape(PrimitiveType.Cube, "Depot column", new Vector3(28, 1.7f, -22 + i * 3), new Vector3(.4f, 3.4f, .4f), rust);
                Shape(PrimitiveType.Cube, "Depot beam", new Vector3(26, 3.3f, -22 + i * 3), new Vector3(4, .25f, .35f), rust, false);
            }
            Shape(PrimitiveType.Cube, "Dirt road", new Vector3(11, .025f, -8), new Vector3(4, .05f, 18), wood, false);
            foreach (float side in new[] { -30f, 30f })
            {
                Shape(PrimitiveType.Cube, "World border", new Vector3(side, 1, 0), new Vector3(1, 2, 61), stone);
                Shape(PrimitiveType.Cube, "World border", new Vector3(0, 1, side), new Vector3(61, 2, 1), stone);
            }
            Shape(PrimitiveType.Cube, "Shelter floor", new Vector3(0, .05f, 0), new Vector3(8, .1f, 7), wood);
            Shape(PrimitiveType.Cube, "Back wall", new Vector3(0, 1.4f, 3.5f), new Vector3(8, 2.8f, .25f), wood);
            Shape(PrimitiveType.Cube, "Side wall", new Vector3(4, 1.4f, 0), new Vector3(.25f, 2.8f, 7), wood);
            storageVisual = StorageVisual.Create(wood, reinforcedBuildingMaterial, baseAccentMaterial);
            storageVisual.Apply(view.survival.storageLevel);
            lootPositions["storage"] = new Vector3(1, 0, 1);
            AddCrate("forest-crate", new Vector3(-9, 0, 3), wood);
            AddCrate("quarry-crate", new Vector3(8, 0, -7), stone);
            AddCrate("ruins-crate", new Vector3(-7, 0, -10), rust);
            AddCrate("supplies-crate", new Vector3(0, 0, -5), rust);
            var random = new System.Random(712);
            for (int i = 0; i < 38; i++)
            {
                var p = new Vector3((float)random.NextDouble() * 48 - 24, 0, (float)random.NextDouble() * 48 - 24);
                if (p.magnitude < 22 || (p.x > 14 && p.z < -6)) continue;
                Shape(PrimitiveType.Cylinder, "Tree trunk", p + Vector3.up * 1.2f, new Vector3(.38f, 1.2f, .38f), wood);
                Shape(PrimitiveType.Sphere, "Tree crown", p + Vector3.up * 3, new Vector3(2.5f, 3, 2.5f), leaves, false);
            }
            foreach (var node in view.survival.nodes)
            {
                var root = new GameObject(node.id);
                var p = new Vector3(node.x, 0, node.z); root.transform.position = p;
                if (node.itemId == "wood")
                {
                    Shape(PrimitiveType.Cylinder, "Trunk", p + Vector3.up * 1.2f, new Vector3(.4f, 1.2f, .4f), wood).transform.SetParent(root.transform, true);
                    Shape(PrimitiveType.Sphere, "Crown", p + Vector3.up * 3, new Vector3(2.5f, 3, 2.5f), leaves, false).transform.SetParent(root.transform, true);
                }
                else Shape(PrimitiveType.Cube, "Stone", p + Vector3.up * .55f, new Vector3(1.4f, 1.1f, 1.3f), stone).transform.SetParent(root.transform, true);
                nodeVisuals[node.id] = root; lootPositions[node.id] = p;
            }
            for (int i = 0; i < 4; i++)
                Shape(PrimitiveType.Cube, "Ruined wall", new Vector3(-10 + i * 2, .8f, -13), new Vector3(1.8f, 1.6f, .5f), stone);
            var actor = new GameObject("Survivor"); player = actor.transform;
            player.position = new Vector3(view.survival.playerX, view.survival.playerY, view.survival.playerZ);
            player.rotation = Quaternion.Euler(0, view.survival.playerYaw, 0);
            controller = actor.AddComponent<CharacterController>(); controller.height = 1.8f; controller.radius = .32f; controller.center = Vector3.up * .9f;
            ProceduralActor.Create(actor, clothes, wood, false, 1);
            foreach (Camera c in FindObjectsByType<Camera>(FindObjectsSortMode.None)) c.gameObject.SetActive(false);
            worldCamera = new GameObject("Isometric Camera").AddComponent<Camera>(); worldCamera.tag = "MainCamera";
            worldCamera.orthographic = true; worldCamera.orthographicSize = 10; worldCamera.farClipPlane = 100;
            worldCamera.backgroundColor = new Color(.18f, .22f, .24f); worldCamera.transform.position = player.position + cameraOffset;
            worldCamera.transform.rotation = Quaternion.LookRotation(-cameraOffset); worldCamera.gameObject.AddComponent<AudioListener>();
            var light = new GameObject("Evening Sun").AddComponent<Light>(); light.type = LightType.Directional;
            sun = light;
            light.transform.rotation = Quaternion.Euler(48, -35, 0); light.color = new Color(1, .84f, .65f); light.intensity = 1.25f;
            light.shadows = LightShadows.Soft;
            RenderSettings.ambientLight = new Color(.42f, .48f, .52f); RenderSettings.fog = true;
            RenderSettings.fogColor = worldCamera.backgroundColor; RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogStartDistance = 35; RenderSettings.fogEndDistance = 75;
            ghostMaterial = Material(new Color(.2f, 1, .3f, .4f));
            if (ghostMaterial.HasProperty("_Surface"))
            {
                ghostMaterial.SetFloat("_Surface", 1); ghostMaterial.SetFloat("_ZWrite", 0);
                ghostMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                ghostMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                ghostMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); ghostMaterial.renderQueue = 3000;
            }
            ghost = Shape(PrimitiveType.Cube, "Building preview", Vector3.zero, Vector3.one, ghostMaterial, false);
            ghost.SetActive(false);
            effects = gameObject.AddComponent<AudioSource>(); effects.playOnAwake = false;
            hitSound = CreateTone("Impact", 95, .11f); successSound = CreateTone("Confirm", 520, .07f);
            feedback = WorldFeedback.Create(transform);
            statusHud = StatusHud.Create(transform);
            actionHud = ActionHud.Create(transform,
                () => { if (!inventoryOpen && !buildMode) SubmitWorld(view.survival.combat.health == 0 ? InventoryAction.Respawn : InventoryAction.Attack); },
                () => { if (!inventoryOpen && !buildMode) SubmitWorld(InventoryAction.Heal); }, ToggleInventory,
                slot => { if (!inventoryOpen && !buildMode) UseQuickSlot(slot); });
            actionHud.Present(view, catalog, pending != null, inventoryOpen, buildMode, sessionSeconds);
        }
        private static AudioClip CreateTone(string name, float frequency, float duration)
        {
            const int sampleRate = 22050; int count = Mathf.CeilToInt(duration * sampleRate); var data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)sampleRate;
                data[i] = Mathf.Sin(t * frequency * Mathf.PI * 2) * Mathf.Pow(1 - i / (float)count, 2) * .4f;
            }
            var clip = AudioClip.Create(name, count, 1, sampleRate, false); clip.SetData(data, 0); return clip;
        }
        private void DrawMinimap(float width)
        {
            Rect map = new Rect(width - 178, 96, 154, 154); GUI.Box(map, "КАРТА");
            Color previous = GUI.color;
            Action<float, float, Color, float> dot = (x, z, color, size) =>
            {
                GUI.color = color;
                GUI.DrawTexture(new Rect(map.x + 77 + x * 2 - size / 2, map.y + 80 - z * 2 - size / 2, size, size), Texture2D.whiteTexture);
            };
            dot(0, 0, new Color(.6f, .45f, .25f), 13);
            foreach (var b in view.survival.buildings) dot(b.gridX * 2, b.gridZ * 2,
                b.definitionId == "workbench" ? new Color(.9f, .7f, .25f) : b.definitionId == "door" && b.isOpen ? Color.green :
                b.health < BaseBuildingRules.MaxHealth(b, gameplay) / 2 ? new Color(1, .45f, .15f) : Color.gray, 4);
            foreach (var e in view.survival.combat.enemies) dot(e.x, e.z, Color.red, 4);
            if (view.survival.raid.active) { dot(23, -12, Color.yellow, 6); dot(18, -20, Color.green, 6); }
            dot(player.position.x, player.position.z, Color.cyan, 6); GUI.color = previous;
        }
        private void AddCrate(string id, Vector3 position, Material material)
        { Shape(PrimitiveType.Cube, id, position + Vector3.up * .5f, Vector3.one, material); lootPositions[id] = position; }

        private InventoryCommand WorldCommand(InventoryAction action, string definition = "", string entity = "")
        {
            var position = player.position;
            return new InventoryCommand
            {
                operationId = Guid.NewGuid().ToString("N"), action = action, sourceId = "player",
                definitionId = definition, entityId = entity, gridX = gridX, gridZ = gridZ, rotation = buildRotation,
                activeSeconds = sessionSeconds, playerX = position.x, playerY = position.y, playerZ = position.z,
                playerYaw = player.eulerAngles.y
            };
        }
        private void SubmitWorld(InventoryAction action, string definition = "", string entity = "")
        {
            if (engine == null || pending != null || shuttingDown || player == null) return;
            var command = WorldCommand(action, definition, entity);
            respawnRequested = action == InventoryAction.Respawn || action == InventoryAction.StartRaid || action == InventoryAction.Evacuate || action == InventoryAction.AbortRaid;
            operationWasSimulation = action == InventoryAction.CombatTick;
            var e = engine; if (!operationWasSimulation) message = "Сохранение…";
            pending = Task.Run(() => e.Execute(command));
        }
        private string Costs(List<ResourceCost> costs) => string.Join(", ", costs.Select(c => catalog.Get(c.itemId).displayName + " " + c.count));
        private void DrawWorkshopUI()
        {
            bool available = pending == null && view.survival.combat.health > 0 && !view.survival.raid.active;
            GUILayout.Label("СКЛАД · уровень " + view.survival.storageLevel + "/3 · +20 слотов и +50 кг за улучшение");
            if (view.survival.storageLevel < 3)
            {
                var costs = WorkshopRules.StorageCosts(view.survival.storageLevel);
                GUI.enabled = available && Vector2.Distance(new Vector2(player.position.x, player.position.z), Vector2.one) <= 3 && MaterialError(costs) == "";
                if (GUILayout.Button("Улучшить склад · " + Costs(costs), GUILayout.Height(44)))
                {
                    var c = WorldCommand(InventoryAction.UpgradeStorage); c.count = view.survival.storageLevel;
                    QueueWorkshop(c);
                }
            }
            var bench = view.survival.buildings.Where(b => b.definitionId == "workbench" && b.health > 0 &&
                Vector2.Distance(new Vector2(player.position.x, player.position.z), new Vector2(b.gridX * 2, b.gridZ * 2)) <= 3).OrderBy(b => b.id).FirstOrDefault();
            var tool = view.containers.Single(c => c.id == "player").stacks.Where(s => s.itemId == selected &&
                (s.itemId == "axe" || s.itemId == "pickaxe") && s.durability < 100).OrderBy(s => s.durability).ThenBy(s => s.instanceId).FirstOrDefault();
            GUILayout.Label("ВЕРСТАК · выберите повреждённый инструмент в рюкзаке; подойдите на 3 м");
            if (tool != null)
            {
                var costs = WorkshopRules.ToolCosts(tool);
                GUI.enabled = available && bench != null && MaterialError(costs) == "";
                if (GUILayout.Button("Ремонт до 100% · " + Costs(costs), GUILayout.Height(44)))
                {
                    var c = WorldCommand(InventoryAction.RepairTool, entity: bench.id); c.targetId = tool.instanceId; c.count = tool.durability;
                    QueueWorkshop(c);
                }
            }
            GUI.enabled = pending == null;
        }
        private void QueueWorkshop(InventoryCommand c)
        {
            if (pending != null || engine == null || shuttingDown) return;
            var e = engine; operationWasSimulation = false; message = "Сохранение…";
            pending = Task.Run(() => e.Execute(c));
        }
        private string BuildingLabel(BuildingState building) => gameplay.Building(building.definitionId).displayName + " (" + building.gridX + ", " + building.gridZ +
            ") · ур. " + building.level + " " + BaseBuildingRules.LevelName(building.level) + " · " + building.health + "/" + BaseBuildingRules.MaxHealth(building, gameplay) + " HP" +
            (building.definitionId == "door" ? (building.isOpen ? " · открыта" : " · закрыта") : "");
        private BuildingState NearestDoor() => view.survival.buildings.Where(b => b.definitionId == "door" && b.health > 0 &&
            Vector2.Distance(new Vector2(player.position.x, player.position.z), new Vector2(b.gridX * 2, b.gridZ * 2)) <= 3)
            .OrderBy(b => Vector2.Distance(new Vector2(player.position.x, player.position.z), new Vector2(b.gridX * 2, b.gridZ * 2))).ThenBy(b => b.id).FirstOrDefault();
        private void SetDoor(BuildingState door)
        {
            if (pending != null || engine == null || shuttingDown) return;
            var command = WorldCommand(InventoryAction.SetDoor, door.isOpen ? "open" : "closed", door.id);
            command.count = door.isOpen ? 0 : 1;
            var e = engine; operationWasSimulation = false; message = "Сохранение…";
            pending = Task.Run(() => e.Execute(command));
        }
        private string MaterialError(List<ResourceCost> costs)
        {
            bool storageNear = Vector2.Distance(new Vector2(player.position.x, player.position.z), Vector2.one) <= 8;
            foreach (var cost in costs)
            {
                long available = view.containers.Where(c => c.id == "player" || (storageNear && c.id == "storage"))
                    .SelectMany(c => c.stacks).Where(s => s.itemId == cost.itemId).Sum(s => (long)s.count);
                if (available < cost.count) return "Не хватает: " + catalog.Get(cost.itemId).displayName + " " + (cost.count - available);
            }
            return "";
        }
        private void UpgradeBuilding(BuildingState building)
        {
            if (pending != null || engine == null || shuttingDown) return;
            var command = WorldCommand(InventoryAction.UpgradeBuilding, entity: building.id);
            command.count = building.level;
            var e = engine; operationWasSimulation = false; message = "Сохранение…";
            pending = Task.Run(() => e.Execute(command));
        }
        private SurvivalState PreviewWorld()
        {
            var w = view.survival.Copy(); w.playerX = player.position.x; w.playerZ = player.position.z;
            return w;
        }
        private string BuildError()
        {
            if (view.survival.combat.health == 0) return "Строительство недоступно в нокдауне";
            if (view.survival.raid.active) return "Завершите рейд перед строительством";
            string error = SurvivalRules.PlacementError(PreviewWorld(), gameplay, buildType, gridX, gridZ, buildRotation);
            if (error != "") return error;
            return MaterialError(gameplay.Building(buildType).costs);
        }
        private void UpdateGhost()
        {
            if (ghost == null) return;
            // Перетаскивание в центральной области; нижняя часть остаётся управлению и кнопкам.
            Vector2 pointer = Input.mousePosition;
            bool drag = Input.touchCount == 0 && Input.GetMouseButton(0) && (actionHud == null || !actionHud.Contains(pointer));
            foreach (var touch in Input.touches)
                if (touch.phase != TouchPhase.Ended && touch.phase != TouchPhase.Canceled && !uiFingers.Contains(touch.fingerId) &&
                    (actionHud == null || !actionHud.Contains(touch.position)) && touch.fingerId != joystickFinger && touch.position.y > Screen.height * .42f && touch.position.y < Screen.height * .78f)
                { pointer = touch.position; drag = true; break; }
            if (drag && pointer.y > Screen.height * .42f && pointer.y < Screen.height * .78f && pointer.x < Screen.width * .78f)
            {
                var plane = new Plane(Vector3.up, Vector3.zero);
                Ray ray = worldCamera.ScreenPointToRay(pointer);
                if (plane.Raycast(ray, out float distance))
                { var p = ray.GetPoint(distance); gridX = Mathf.RoundToInt(p.x / 2); gridZ = Mathf.RoundToInt(p.z / 2); }
            }
            ghost.SetActive(buildMode && !view.survival.buildings.Any(b => b.gridX == gridX && b.gridZ == gridZ && b.definitionId == buildType));
            ghost.transform.position = new Vector3(gridX * 2, buildType == "workbench" ? .5f : buildType != "foundation" ? 1.3f : .08f, gridZ * 2);
            ghost.transform.localScale = buildType == "workbench" ? new Vector3(1.4f, 1, 1.2f) : buildType != "foundation" ? new Vector3(1.9f, 2.4f, .2f) : new Vector3(1.9f, .16f, 1.9f);
            ghost.transform.rotation = Quaternion.Euler(0, buildRotation * 90, 0);
            ghostMaterial.color = BuildError() == "" ? new Color(.2f, 1, .3f, .4f) : new Color(1, .2f, .2f, .4f);
        }
        private void DrawBuildingUI(float width, float height)
        {
            GUI.Box(new Rect(20, 105, width - 230, 92), "");
            GUI.Label(new Rect(30, 110, width - 250, 40), gameplay.Building(buildType).displayName + " · " + Costs(gameplay.Building(buildType).costs));
            string error = BuildError();
            bool hasBuilding = view.survival.buildings.Any(b => b.gridX == gridX && b.gridZ == gridZ && b.definitionId == buildType);
            GUI.Label(new Rect(30, 150, width - 250, 35), hasBuilding ? "Выбрана постройка · улучшение, ремонт и разбор до 4 м" : error == "" ? "Можно поставить · перетащите призрак в центре экрана" : error);
            GUI.enabled = pending == null;
            if (GUI.Button(new Rect(width - 195, height - 136, 175, 52), "Поворот 90°")) buildRotation = 1 - buildRotation;
            if (GUI.Button(new Rect(width - 195, height - 200, 175, 52), buildType == "foundation" ? "Выбрать стену" : buildType == "wall" ? "Выбрать дверь" : buildType == "door" ? "Выбрать верстак" : "Выбрать фундамент"))
                buildType = buildType == "foundation" ? "wall" : buildType == "wall" ? "door" : buildType == "door" ? "workbench" : "foundation";
            GUI.enabled = pending == null && error == "";
            if (GUI.Button(new Rect(width - 195, height - 264, 175, 52), "Поставить")) SubmitWorld(InventoryAction.Build, buildType);
            GUI.enabled = pending == null;
            if (GUI.Button(new Rect(20, height - 70, 90, 48), "X −")) gridX--;
            if (GUI.Button(new Rect(115, height - 70, 90, 48), "X +")) gridX++;
            if (GUI.Button(new Rect(210, height - 70, 90, 48), "Z −")) gridZ--;
            if (GUI.Button(new Rect(305, height - 70, 90, 48), "Z +")) gridZ++;
            var chosen = view.survival.buildings.FirstOrDefault(b => b.gridX == gridX && b.gridZ == gridZ && b.definitionId == buildType);
            bool canManage = pending == null && chosen != null && view.survival.combat.health > 0 && !view.survival.raid.active &&
                Vector2.Distance(new Vector2(player.position.x, player.position.z), new Vector2(gridX * 2, gridZ * 2)) <= 4;
            if (chosen != null)
            {
                GUI.Label(new Rect(20, 202, width - 230, 30), BuildingLabel(chosen));
                var repairCosts = BaseBuildingRules.RepairCosts(chosen, gameplay);
                GUI.Label(new Rect(20, 234, width - 230, 30), repairCosts.Count == 0 ? "Ремонт не требуется" : "Ремонт: " + Costs(repairCosts));
                if (chosen.level < BaseBuildingRules.MaxLevel)
                {
                    var upgradeCosts = BaseBuildingRules.UpgradeCosts(chosen);
                    string missing = MaterialError(upgradeCosts);
                    GUI.Label(new Rect(20, 266, width - 230, 32), "Улучшение: " + Costs(upgradeCosts));
                    GUI.Label(new Rect(20, 300, width - 230, 32), missing == "" ? "Материалы доступны · управление до 4 м; склад до 8 м" : missing);
                    GUI.enabled = canManage && chosen.health > 0 && missing == "";
                    if (GUI.Button(new Rect(width - 195, height - 328, 175, 52), "Улучшить → ур. " + (chosen.level + 1))) UpgradeBuilding(chosen);
                }
                else GUI.Label(new Rect(20, 266, width - 230, 32), "Максимальный уровень");
                GUI.enabled = canManage && chosen.definitionId == "door" &&
                    Vector2.Distance(new Vector2(player.position.x, player.position.z), new Vector2(gridX * 2, gridZ * 2)) <= 3;
                if (chosen.definitionId == "door" && GUI.Button(new Rect(width - 195, height - 392, 175, 52), chosen.isOpen ? "Закрыть дверь" : "Открыть дверь")) SetDoor(chosen);
            }
            GUI.enabled = canManage;
            if (GUI.Button(new Rect(20, height - 130, 175, 48), "Разобрать: 50%")) SubmitWorld(InventoryAction.Dismantle, entity: chosen.id);
            GUI.enabled = canManage && BaseBuildingRules.RepairCosts(chosen, gameplay).Count > 0 && MaterialError(BaseBuildingRules.RepairCosts(chosen, gameplay)) == "";
            if (GUI.Button(new Rect(205, height - 130, 175, 48), "Ремонт")) SubmitWorld(InventoryAction.Repair, entity: chosen.id);
            GUI.enabled = true;
        }
        private void RefreshWorldVisuals()
        {
            if (view == null) return;
            if (feedback != null) feedback.SetRaid(view.survival.raid.active, view.survival.raid.checkpoint);
            if (storageVisual != null) storageVisual.Apply(view.survival.storageLevel);
            var enemyIds = new HashSet<string>(view.survival.combat.enemies.Select(e => e.id));
            foreach (string id in enemyVisuals.Keys.Where(id => !enemyIds.Contains(id)).ToArray())
            { Destroy(enemyVisuals[id]); enemyVisuals.Remove(id); }
            foreach (var enemy in view.survival.combat.enemies)
            {
                if (!enemyVisuals.TryGetValue(enemy.id, out var visual))
                {
                    visual = new GameObject("Infected " + enemy.kind);
                    visual.transform.position = new Vector3(enemy.x, 0, enemy.z);
                    ProceduralActor.Create(visual, enemyMaterial, buildingMaterial, true, enemy.kind == 2 ? 1.3f : 1);
                    enemyVisuals[enemy.id] = visual;
                }
                visual.GetComponent<ProceduralActor>().SetTarget(new Vector3(enemy.x, 0, enemy.z), enemy.health, enemy.kind == 2 ? 180 : enemy.kind == 1 ? 45 : 60);
            }
            foreach (var n in view.survival.nodes)
                if (nodeVisuals.TryGetValue(n.id, out var obj)) obj.SetActive(n.remaining > 0);
            var ids = new HashSet<string>(view.survival.buildings.Select(b => b.id));
            foreach (string id in buildingVisuals.Keys.Where(id => !ids.Contains(id)).ToArray())
            { Destroy(buildingVisuals[id]); buildingVisuals.Remove(id); }
            foreach (var b in view.survival.buildings)
            {
                if (buildingVisuals.TryGetValue(b.id, out var existing))
                {
                    existing.GetComponent<BaseVisual>().Apply(b, BaseBuildingRules.MaxHealth(b, gameplay), buildMode && b.gridX == gridX && b.gridZ == gridZ && b.definitionId == buildType);
                    continue;
                }
                var visual = BaseVisual.Create(b, buildingMaterial, stoneBuildingMaterial, reinforcedBuildingMaterial, baseAccentMaterial);
                visual.Apply(b, BaseBuildingRules.MaxHealth(b, gameplay), false, true);
                buildingVisuals[b.id] = visual.gameObject;
            }
        }
    }
}
