"""Проверка структуры комплекта. Не заменяет C#-компилятор или Unity Test Runner."""
from pathlib import Path
import json
import re

root = Path(__file__).resolve().parents[1]
assemblies = {}
for path in root.rglob("*.asmdef"):
    data = json.loads(path.read_text())
    assert data["name"] not in assemblies, "Повтор имени assembly"
    assemblies[data["name"]] = data
for name, data in assemblies.items():
    for reference in data.get("references", []):
        assert reference in assemblies or reference == "Unity.ugui", f"Отсутствует assembly {reference}"
catalog = json.loads((root / "Assets/_LastShelter/Resources/items.json").read_text())["items"]
assert len({x["id"] for x in catalog}) == len(catalog)
assert all(x["maxStack"] > 0 and x["weightGrams"] >= 0 for x in catalog)
gameplay = json.loads((root / "Assets/_LastShelter/Resources/gameplay.json").read_text())
item_ids = {x["id"] for x in catalog}
for recipe in gameplay["recipes"]:
    assert recipe["resultId"] in item_ids
for definition in gameplay["recipes"] + gameplay["buildings"]:
    assert all(cost["itemId"] in item_ids and cost["count"] > 0 for cost in definition["costs"])
sources = list(root.rglob("*.cs"))
tests = 0
for path in sources:
    text = path.read_text()
    assert "NotImplementedException" not in text, str(path)
    tests += text.count("[Test]")
    # Убираем комментарии и строки перед ограниченной проверкой парных скобок.
    clean = re.sub(r'//[^\n]*|/\*.*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'', '', text, flags=re.S)
    stack = []
    for char in clean:
        if char in "({[": stack.append(char)
        elif char in ")}]":
            assert stack and stack.pop() == {")": "(", "}": "{", "]": "["}[char], str(path)
    assert not stack, str(path)
assert tests == 89, tests
inventory_source = (root / "Assets/_LastShelter/Scripts/Core/Inventory.cs").read_text()
assert inventory_source.count("public int schemaVersion = 8;") == 2
assert "state.schemaVersion != 8" in inventory_source
for action in ["StartRaid", "RaidCheckpoint", "Evacuate", "AbortRaid", "UpgradeBuilding", "SetDoor"]:
    assert action in inventory_source
report = {
    "source_files": len(sources), "assemblies": len(assemblies),
    "item_definitions": len(catalog), "editmode_tests_provided": tests,
    "json_and_assembly_references": "passed", "delimiter_check": "passed",
    "external_assembly_required": "Unity.ugui (com.unity.ugui); availability_not_verified",
    "unity_compilation": "not_run_unity_unavailable",
    "editmode_execution": "not_run_unity_unavailable",
    "android_and_visual_validation": "not_run_unity_unavailable",
}
(root / "SOURCE_CHECK.json").write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n")
print(json.dumps(report, ensure_ascii=False, indent=2))
