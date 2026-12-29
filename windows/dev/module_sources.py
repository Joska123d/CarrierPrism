"""Bind each application module in the freezer inventory to its source.

Source.sha256 pins bytes for a pristine source build. This separate check
prevents an old analysis file from assigning a valid file to the wrong name.
No runtime modules, device services or third-party hooks are imported here.
"""
from pathlib import Path


def source_names(engine: Path) -> dict[str, Path]:
    engine = engine.resolve(strict=True)
    names = {}
    folded = set()
    for path in sorted(engine.rglob("*.py")):
        if path.resolve(strict=True) != path or path.is_symlink():
            raise ValueError(f"Redirected engine source: {path.name}")
        root = engine if path.parent == engine else engine / "lib"
        parts = path.relative_to(root).with_suffix("").parts
        parts = parts[:-1] if parts[-1] == "__init__" else parts
        name = ".".join(parts)
        if not name or not all(p.isidentifier() for p in parts) or name.casefold() in folded:
            raise ValueError(f"Invalid or duplicate local module: {name}")
        names[name] = path
        folded.add(name.casefold())
    if names.get("adapter_start") != engine / "adapter_start.py":
        raise ValueError("Missing adapter entry point")
    return names


def check_sources(engine: Path, data: dict) -> set[str]:
    engine = engine.resolve(strict=True)
    expected = source_names(engine)
    roots = {n.partition(".")[0].casefold() for n in expected}
    seen = set()
    for section, kind in (("pure", "PYMODULE"), ("scripts", "PYSOURCE")):
        for name, file, actual_kind in data[section]:
            source = None if file == "-" else Path(file)
            local_name = name.partition(".")[0].casefold() in roots
            # A local source recorded as e.g. a standard library module must
            # also fail. Follow the same path resolution as the packer.
            real = source.resolve(strict=True) if source else None
            if not local_name and not (real and real.is_relative_to(engine)):
                continue
            if (name in seen or name not in expected or actual_kind != kind or
                    (name == "adapter_start") != (section == "scripts") or
                    source != expected[name] or real != expected[name]):
                raise ValueError(f"Unexpected module origin for {name} in {section}")
            seen.add(name)
    if missing := expected.keys() - seen:
        raise ValueError("Missing local modules: " + ", ".join(sorted(missing)))
    return {name for name, path in expected.items() if path.parent != engine}
