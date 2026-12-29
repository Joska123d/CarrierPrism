"""Verify the frozen transport in a fresh interpreter, without site packages or USB."""
import os
import sys


def verify():
    if not (__debug__ and sys.flags.isolated and sys.flags.no_site and sys.dont_write_bytecode):
        raise RuntimeError("Run in a new interpreter with -I -S -B")
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    engine = os.path.join(root, "artifacts", "portable", "CarrierEngine")
    archive = os.path.join(engine, "Adapter.zip")
    sys.path[:] = [engine, os.path.join(engine, "base_library.zip"), archive]
    sys.prefix = sys.exec_prefix = sys._MEIPASS = engine
    sys._carrier_home = os.path.join(root, "tmp", "unused-native-imports")
    sys._pyinstaller_pyz = archive + "?41"
    sys.frozen = True
    # Mirror adapter_start without calling the device service or its IPC loop.
    with os.add_dll_directory(engine):
        import pyiboot01_bootstrap  # noqa: F401
        import importlib
        import json

        def check(name):
            module = importlib.import_module(name)
            path = os.path.abspath(module.__file__)
            if os.path.commonpath((engine, path)) != engine:
                raise RuntimeError("Import outside packaged runtime: " + name)
            return module

        for name in ("pymobiledevice3.lockdown", "pymobiledevice3.services.os_trace",
                     "pymobiledevice3.services.installation_proxy",
                     "pymobiledevice3.services.diagnostics", "cs_service"):
            check(name)
        # Some mypyc hook messages use unqualified module names. Test all
        # actual extensions in their original package namespace instead.
        with open(os.path.join(root, "artifacts", "portable", "engine.json"), "rb") as f:
            files = json.load(f)
        native = [key.split(".", 1)[0].replace("/", ".") for key in files
                  if key.startswith("chardet/") and key.endswith(".pyd")]
        assert native and len(set(native)) == len(native)
        for name in native:
            check(name)
        detector = check("chardet")
        for text, encoding in (("Загрузка пакета, профиль сохранён в папке 1234", "utf-8"),
                               ("CarrierPrism test\n", "ascii"), ("亚洲繁體", "utf-16")):
            result = detector.detect(text.encode(encoding))["encoding"]
            assert result and result.lower().replace("-", "").startswith(encoding.replace("-", ""))
        print("PASS packaged transport imports, encodings and", len(native), "extensions")


if __name__ == "__main__":
    verify()
