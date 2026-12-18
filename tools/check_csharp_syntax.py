"""Синтаксический разбор C#; не компиляция и не исполнение тестов Unity."""
import json
from pathlib import Path

root = Path(__file__).resolve().parents[1]
try:
    import tree_sitter_c_sharp
    from tree_sitter import Language, Parser
except ImportError:
    report = {"syntax_check": "not_run_dependencies_unavailable", "compilation": "not_run", "unity_tests": "not_run"}
    (root / "SYNTAX_CHECK.json").write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n")
    print(json.dumps(report, ensure_ascii=False, indent=2))
    raise SystemExit(2)
parser = Parser(Language(tree_sitter_c_sharp.language()))
errors = []
sources = sorted(root.rglob("*.cs"))
for path in sources:
    tree = parser.parse(path.read_bytes())
    if tree.root_node.has_error:
        nodes = [tree.root_node]
        while nodes:
            node = nodes.pop()
            if node.type == "ERROR" or node.is_missing:
                errors.append({"file": str(path.relative_to(root)), "line": node.start_point.row + 1, "kind": node.type})
            nodes.extend(node.children)
report = {"source_files": len(sources), "syntax_errors": errors, "compilation": "not_run", "unity_tests": "not_run"}
(root / "SYNTAX_CHECK.json").write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n")
print(json.dumps(report, ensure_ascii=False, indent=2))
raise SystemExit(bool(errors))
