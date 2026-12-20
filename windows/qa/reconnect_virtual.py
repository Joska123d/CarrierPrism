"""Offline integration using upstream's synthetic iPhone transport and a test catalog.
Only the mock is loaded from the original tree. Engine and IPC come from this checkout.
The isolated test cache must match the chosen model and build. No physical device is used.
"""
import argparse
import os
from pathlib import Path
import shutil
import sys
import tempfile
from unittest.mock import patch
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT / "engine"), str(ROOT / "engine/lib")]
os.environ.update(USBMUXD_SOCKET_ADDRESS="127.0.0.1:0", CARRIER_CDN_OFFLINE="1")
import carrier_app as core
from carrier_cdn import integration
import cs_operations as op
from cs_service import Request


def exercise(home, test_cache, profiles, phone, mode, target_version):
    cache = home / "cdn"
    shutil.copytree(test_cache, cache)
    with ZipFile(profiles) as catalog:
        assert len(catalog.namelist()) == 161 and not catalog.testzip()
        assert all((home / "Profiles" / f).resolve().is_relative_to(home / "Profiles") for f in catalog.namelist())
        catalog.extractall(home / "Profiles")
    settings = {k: str(home) for k in ("HOME", "USERPROFILE", "LOCALAPPDATA", "APPDATA")}
    settings.update(CARRIER_CDN_DISABLE="0", CARRIER_CDN_OFFLINE="1", CARRIER_CDN_BUNDLE_ROOT="",
                    CARRIER_CDN_INDEX_ROOT=str(cache / "indexes"), CARRIER_CDN_CACHE_ROOT=str(cache),
                    CARRIER_CDN_METADATA_ROOT=str(cache / "metadata"))
    with patch.dict(os.environ, settings), patch.object(sys, "_carrier_home", home, create=True), \
            patch.object(core, "program_root", return_value=home), \
            patch.multiple(core, POLL_INTERVAL=.035, REBOOT_DOWN_TIMEOUT=.42, VERIFY_TIMEOUT=1.25,
                           RECONNECT_TIMEOUT=1.4, AFTER_SEND_TIMEOUT=1.4, RESET_LOG_WAIT=.7, RESET_LOG_SETTLE=.03), \
            phone.attached(), patch.object(op, "read_usb_ids", return_value=(phone.udid,)):
        integration.reset_provider()
        core.bundle_settings.cache_clear()
        assert integration.provider().offline and integration.provider().index_root == cache / "indexes"
        ws = op.Workspace()
        notices = []
        single = mode in ("first", "second", "sibling", "otherVersion")
        slot = "kTwo" if mode in ("second", "otherVersion") else "kOne"
        other = "kOne" if slot == "kTwo" else "kTwo"
        sends = 1 if single else 2
        picked_names = ["MTN_cy" if mode == "split" else "MobiCom_mn", "MobiCom_mn"]
        first_host = "es.epic.com.cy" if mode == "split" and target_version != "73.0" else "Не указан"
        def call(name, **kwargs):
            def out(event):
                if event["type"] == "confirm":
                    if event["kindName"] == "INSTALL":
                        hosts = {slot: "Не указан"} if single else {"kOne": first_host, "kTwo": "Не указан"}
                        assert event["servers"] == hosts and event["targets"].keys()==hosts.keys(), event["servers"]
                    if event["kindName"] == "RESET":
                        assert not event["servers"]
                    req.reply(event["nonce"], True)
                if event["type"] == "reconnect":
                    notices.append(event["phase"])
                    if mode == "stop" and event["phase"] == "boot":
                        req.cancel()
            req = Request(1, name, ws, out)
            result = req.execute(kwargs)
            assert result["success"], (name, result.get("code"), result.get("message"))
            return result["data"]
        phone.absent_after_restart = 2
        pre = call("read")
        assert pre["ready"] and len(pre["lines"]) == 2, pre.get("warning")
        targets = [next(row for row in pre["rows"] if row["name"] == name and row["version"] == target_version)
                   for name in picked_names]
        assert all(t["eligible"] and t["state"] == "saved" for t in targets)
        choice = {slot: row["key"] for slot, row in zip(("kOne", "kTwo"), targets, strict=True)}
        if single:
            del choice[other]
            picked_names[0 if other=="kOne" else 1]="Tele2_ru" if other=="kOne" else "MegaFon_ru"
            if mode in ("sibling", "otherVersion"):
                go_down = phone._go_down
                def drift():
                    go_down()
                    sibling = next(s for s in phone.sims if s.slot==other)
                    if mode == "sibling":
                        sibling.bundle="com.apple.Vodafone_ro"
                        picked_names[1]="Vodafone_ro"
                    else:
                        sibling.version="74.9"
                phone._go_down=drift
        if mode == "timeout":
            phone.absent_after_restart = 400
        if mode == "silent":
            phone.restart_mode = "silent"
        if mode == "delayed":
            phone.restart_delay = 2
        if mode in ("higher", "partial", "alias"):
            go_down = phone._go_down
            def disagree():
                go_down()
                for sim in phone.sims:
                    if mode == "partial" and sim.slot == "kOne":
                        continue
                    sim.version = target_version + ".0" if mode == "alias" else "99.1"
            phone._go_down = disagree
        answer = call("bind", handle=pre["handle"], choices=choice)
        assert len(phone.sent_selectors) == sends and len(set(phone.sent_selectors)) == sends
        if single:
            assert phone.sent_selectors[0]==next(s.selector for s in phone.sims if s.slot==slot)
        assert not ws.handle and not ws.selection
        assert notices[0] == "down" and notices[-1] == "end"
        success = single or mode in ("normal", "delayed", "reset", "split")
        assert answer["status"] == ("reported" if success else "unconfirmed"), answer
        if not success:
            assert "Прочитать по USB" in answer["message"] and not ws.observation
        if mode in ("higher", "partial", "alias"):
            assert "Версия профиля не совпала" in answer["message"], answer
            assert ("SIM 1" in answer["message"]) == (mode != "partial")
            assert "SIM 2" in answer["message"] and target_version in answer["message"]
            assert phone.restarts == 1
        phone.absent_now = 0
        fresh = call("read")
        names = [row["profile"] for row in fresh["lines"].values()]
        assert names == (["Tele2_ru", "MegaFon_ru"] if mode == "silent" else picked_names), names
        assert fresh["handle"] and fresh["handle"] != pre["handle"]
        if mode in ("higher", "partial", "alias"):
            for row in ws.engine.snapshot["lines"]:
                binding = core.load_binding(row)
                wanted = core.BINDING_BOUND if mode == "partial" and row["slot"] == "kOne" else core.BINDING_PENDING
                assert binding and binding["status"] == wanted
        if success:
            proof=fresh["observation"]
            assert proof["token"] == answer["token"]
            if mode in ("sibling", "otherVersion"):
                assert not proof["matched"] and proof["reason"]=="companion-changed", proof
                assert "вне плана" in proof["details"] and " → " in proof["details"], proof
            else:
                assert proof["matched"], proof
                if single:
                    assert "вне плана  ·  без изменений" in proof["details"], proof
            if single:
                skipped=next(line for line in ws.engine.snapshot["lines"] if line["slot"]==other)
                assert not core.load_binding(skipped) and not core.load_baseline(skipped)
                print("PASS", mode, "companion", proof["reason"] or "unchanged", "no second receipt",flush=True)
        assert "observation" not in call("read")
        assert len(phone.sent_selectors) == sends
        if mode == "reset":
            notices.clear()
            answer = call("reset", handle=ws.handle, slots=["kOne","kTwo"])
            fresh = call("read")
            assert len(phone.sent_selectors) == 4 and phone.restarts == 2
            assert answer["status"] == "reported" and fresh["observation"]["matched"], answer
            assert [row["profile"] for row in fresh["lines"].values()] == ["Tele2_ru", "MegaFon_ru"]
        print(f"PASS {mode}: {answer['status']}, sends={len(phone.sent_selectors)}, "
              f"restarts={phone.restarts}, phases={','.join(notices)}", flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--original", type=Path, required=True)
    parser.add_argument("--cache", type=Path, required=True)
    parser.add_argument("--profiles", type=Path, default=ROOT/"artifacts/portable/profiles.zip")
    parser.add_argument("--modes", nargs="+", default=["normal","delayed","stop","timeout","silent","reset","higher","partial","alias","split","first","second","sibling","otherVersion"])
    systems = {
        # Synthetic device, board, OS, initial carrier version and target version.
        "24B156": ("iPhone18,1", "V53AP", "27.2.1", "73.0", "73.0"),
        "24C69": ("iPhone18,1", "V53AP", "27.3", "74.0", "74.0"),
        "24D5036h": ("iPhone17,2", "D94AP", "27.4", "74.5", "74.5.1"),
    }
    parser.add_argument("--build", choices=systems, default="24B156")
    args = parser.parse_args()
    product, board, os_version, native, target_version = systems[args.build]
    print("Virtual", product, board, os_version, args.build, flush=True)
    assert __debug__ and Path(core.__file__).resolve().is_relative_to(ROOT / "engine/lib")
    sys.path.append(str(args.original.resolve()))
    from legacy_fixtures.fake_phone import FakePhone, Sim
    for mode in args.modes:
        sims = [Sim("kOne", "250200000000001", "8970200000000000011", "250", "20", "com.apple.Tele2_ru", native),
                Sim("kTwo", "250020000000002", "8970020000000000022", "250", "02", "com.apple.MegaFon_ru", native)]
        phone = FakePhone(sims, product=product, hardware=board, ios=os_version, build=args.build)
        with tempfile.TemporaryDirectory(prefix="Prism-qa-") as tmp:
            exercise(Path(tmp).resolve(), args.cache, args.profiles, phone, mode, target_version)


if __name__ == "__main__":
    main()
