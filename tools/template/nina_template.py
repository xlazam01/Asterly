"""Helpers for building a NINA Advanced Sequencer template from the owner's own template.

NINA writes sequences with Json.NET using $id / $ref so that one object (for example a FilterInfo shared by a
SwitchFilter and a TakeExposure) is written once and referred to afterwards. When items are cloned or added, the ids
must be unique and every $ref must point at an earlier $id; `renumber` makes that so. Everything here works on plain
dicts and lists loaded with `json.load`, keeping the property order of the file.
"""

from __future__ import annotations

import copy
import json
from pathlib import Path
from typing import Any, Iterator

Node = dict[str, Any]


def load(path: str | Path) -> Node:
    with open(path, encoding="utf-8") as handle:
        return json.load(handle)


def dump(root: Node, path: str | Path) -> None:
    # NINA's own files use two-space indentation and no trailing newline.
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(root, handle, indent=2, ensure_ascii=False)


def short_type(node: Node) -> str:
    """The class name of a node without namespace and assembly: 'TakeExposure'."""
    return node["$type"].split(",")[0].rsplit(".", 1)[-1]


def walk(value: Any) -> Iterator[Node]:
    """Every dict in the tree, depth first, in document order."""
    if isinstance(value, dict):
        yield value
        for child in value.values():
            yield from walk(child)
    elif isinstance(value, list):
        for child in value:
            yield from walk(child)


def renumber(root: Node) -> Node:
    """Give every $id a fresh number in document order and point each $ref at the new number of its target."""
    # One pass in document order. A clone brings its own copy of every $id it defines, so the same old id can be defined
    # more than once; a $ref then means the latest definition before it, which is the clone's own copy inside the clone.
    current: dict[str, str] = {}
    counter = 0
    for node in walk(root):
        if "$id" in node:
            counter += 1
            current[node["$id"]] = str(counter)
            node["$id"] = str(counter)
        elif "$ref" in node:
            if node["$ref"] not in current:
                raise ValueError(f"$ref {node['$ref']} points at no earlier $id")
            node["$ref"] = current[node["$ref"]]
    return root


def check(root: Node) -> list[str]:
    """Problems a NINA load would trip over: duplicate ids, forward or dangling references."""
    problems: list[str] = []
    seen: set[str] = set()
    for node in walk(root):
        if "$id" in node:
            if node["$id"] in seen:
                problems.append(f"duplicate $id {node['$id']}")
            seen.add(node["$id"])
        if "$ref" in node and node["$ref"] not in seen:
            problems.append(f"$ref {node['$ref']} is not defined before it is used")
    return problems


def clone(node: Node) -> Node:
    """A deep copy. Ids are made unique later by `renumber`, so clones may carry the old ones."""
    return copy.deepcopy(node)


def find_all(root: Node, type_name: str) -> list[Node]:
    return [node for node in walk(root) if "$type" in node and short_type(node) == type_name]


def find_first(root: Node, type_name: str, where=lambda node: True) -> Node:
    for node in find_all(root, type_name):
        if where(node):
            return node
    raise KeyError(f"the template has no {type_name}")


def items_of(container: Node) -> list[Node]:
    return container["Items"]["$values"]


def conditions_of(container: Node) -> list[Node]:
    return container["Conditions"]["$values"]


def triggers_of(container: Node) -> list[Node]:
    return container["Triggers"]["$values"]


def expand_refs(root: Node) -> Node:
    """Replaces every reference except Parent by a copy of its object, so a group can move or go without losing what others share with it."""
    definitions = {node["$id"]: node for node in reversed(list(walk(root))) if "$id" in node}
    for node in list(walk(root)):
        for key, value in list(node.items()):
            if key != "Parent" and isinstance(value, dict) and set(value) == {"$ref"}:
                node[key] = clone(definitions[value["$ref"]])
    return root


def share_providers(root: Node) -> None:
    """Write each date-time provider (TimeProvider, DuskProvider, ...) once and refer to it afterwards.

    NINA gives back its own singleton for a provider, so Json.NET sees one object under two ids if a file defines it twice,
    and refuses: the item that holds the second definition loads as an empty UnknownSequenceItem (seen when NINA loaded a
    file with several Wait For Time items). NINA itself writes the first provider in full and a $ref for every later one.
    Call after `renumber`, then `renumber` again to close the gaps.
    """
    first: dict[str, str] = {}
    for node in list(walk(root)):
        for key, value in list(node.items()):
            if isinstance(value, dict) and "$type" in value and "DateTimeProvider." in value["$type"] and "$id" in value:
                kind = value["$type"]
                if kind in first:
                    node[key] = {"$ref": first[kind]}
                else:
                    first[kind] = value["$id"]


def clear_parent_refs(root: Node) -> None:
    """Forget every Parent reference. Cloned and moved items still point at their old container, which may come later in the
    document (or be gone); `set_parent_refs` writes the right ones after `renumber`."""
    for node in walk(root):
        if isinstance(node.get("Parent"), dict) and "$ref" in node["Parent"]:
            node["Parent"] = None


def set_parent_refs(root: Node) -> None:
    """Point every item's Parent at the container that holds it, as NINA writes them.

    Items carry "Parent": {"$ref": <id of the container>}; the container's own id must already exist, so call this after
    `renumber`, then `renumber` again is not needed because only $ref values are added here.
    """
    for container in walk(root):
        for key in ("Items", "Conditions", "Triggers"):
            collection = container.get(key)
            if isinstance(collection, dict) and "$values" in collection and "$id" in container:
                for item in collection["$values"]:
                    if isinstance(item, dict) and "Parent" in item:
                        item["Parent"] = {"$ref": container["$id"]}


if __name__ == "__main__":
    import sys

    source = load(sys.argv[1])
    problems = check(source)
    print("problems in the source:", problems or "none")
