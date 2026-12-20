"""Resolve the subset of Project Interface v2 used by MaaUma (no native dependencies)."""

from copy import deepcopy


def resolve_task(interface, task, values):
    # MaaFramework applies an array of pipeline patches sequentially. Keep the
    # layers separate so node-specific rules (e.g. replacing next) stay native.
    result = []

    def append(obj):
        if obj:
            result.append(deepcopy(obj))

    append(task.get("pipeline_override"))
    visited, stack = set(), set()

    def apply(name):
        if name in stack:
            raise ValueError(f"任务选项循环引用：{name}")
        if name in visited:
            return
        stack.add(name)
        option = interface["option"][name]
        if option.get("type") == "input":
            field, = option["inputs"]
            value = values.get(name, field.get("default", "")).strip()
            if not value:
                raise ValueError(f"请填写{name}")
            patch = deepcopy(option["pipeline_override"])
            for node in patch.values():
                for key, text in node["attach"].items():
                    node["attach"][key] = text.replace("{" + field["name"] + "}", value)
            result.append(patch)
            stack.remove(name)
            visited.add(name)
            return
        if option.get("type", "select") not in ("switch", "select"):
            raise ValueError(f"预览版不支持选项类型：{name}")
        cases = {case["name"]: case for case in option["cases"]}
        default = cases.get(option.get("default_case")) or next(iter(cases.values()))
        case = cases.get(values.get(name), default)
        append(case.get("pipeline_override"))
        for child in case.get("option", []):
            apply(child)
        stack.remove(name)
        visited.add(name)

    for name in task.get("option", []):
        apply(name)
    return task["entry"], result
