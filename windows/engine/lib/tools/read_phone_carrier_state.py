#!/usr/bin/env python3
"""Read paired iPhone carrier metadata without changing the phone.

Full SIM identifiers are written only to an owner-readable local JSON file.
The terminal output contains no IMSI, ICCID, UDID, or selector value.
"""

from __future__ import annotations

import argparse
import asyncio
import contextlib
import json
import os
import re
import sys
from collections import Counter
from pathlib import Path
from typing import NamedTuple


IMSI_KEY = "InternationalMobileSubscriberIdentity"
ICCID_KEY = "IntegratedCircuitCardIdentity"
ICCID_ALIAS = "IntegratedCircuitCardIdentifier"

_PRIVATE_DIGITS = re.compile(r"\d{10,}")
_PRIVATE_HEX = re.compile(r"\b[0-9A-Fa-f]{8}-?[0-9A-Fa-f]{16}\b|\b[0-9a-fA-F]{40}\b")


def scrub(text: object) -> str:
    """Hide IMSI/ICCID/UDID-like values in anything printed to the terminal."""
    value = _PRIVATE_DIGITS.sub("<private identifier>", str(text))
    return _PRIVATE_HEX.sub("<private identifier>", value)



def normalize_iccid(value: object) -> str:
    """Normalize the optional SIM-file padding nibble without inventing digits."""
    text = str(value or "").strip()
    if text[-1:].casefold() == "f" and text[:-1].isdigit():
        text = text[:-1]
    return text


def _subscriber_values(fields: dict, suffix: str = "") -> tuple[str, str, bool]:
    """Read both spellings in one reply. Never join contradictory cards."""
    identifiers = [fields.get(k + suffix) for k in (IMSI_KEY, ICCID_KEY, ICCID_ALIAS)]
    invalid = any(v is not None and not isinstance(v, str) for v in identifiers)
    imsi = identifiers[0].strip() if isinstance(identifiers[0], str) else ""
    cards = {normalize_iccid(v) for v in identifiers[1:] if isinstance(v, str) and v.strip()}
    return imsi, next(iter(cards)) if len(cards) == 1 else "", invalid or len(cards) > 1


def normalize_gid1(value: object) -> str:
    """Keep a complete hexadecimal GID1 for local operator identification.

    The interactive selector deliberately uses IMSI + ICCID and does not use
    GID1.  Some iOS/modem combinations expose a truncated nibble, an integer,
    or another private representation; that optional field must not block SIM
    discovery or installation.
    """
    if isinstance(value, bytes):
        value = value.hex()
    text = str(value or "").strip().removeprefix("0x").removeprefix("0X").upper()
    if text and not re.fullmatch(r"(?:[0-9A-F]{2}){1,8}", text):
        return ""
    return text


def home_plmn(mcc: object, mnc: object) -> str:
    """Keep the MNC width (E.212). Never try a shorter or longer prefix."""
    country = str(mcc).strip()
    network = str(mnc).strip()
    if not re.fullmatch(r"[0-9]{3}", country):
        return ""
    # Some lockdown versions return numeric RU/BY codes, e.g. 2 for 02.
    # Guessing elsewhere would also accept 002. In particular 250-20 must
    # not match the first six digits of a 250-02 subscriber starting with 0.
    if country in ("250", "257") and re.fullmatch(r"[0-9]", network):
        network = "0" + network
    return country + network if re.fullmatch(r"[0-9]{2,3}", network) else ""


def imsi_matches_plmn(imsi: object, mcc: object, mnc: object) -> bool:
    text = str(imsi or "").strip()
    prefix = home_plmn(mcc, mnc)
    return bool(prefix and re.fullmatch(r"[0-9]{14,16}", text) and text.startswith(prefix))


class NetworkAlias(NamedTuple):
    key: str
    bundle: str
    operator: str


_YOTA = NetworkAlias("25002_ID-8970111", "MegaFon_Yota_ru.bundle", "Yota")
_SBER = NetworkAlias("25020_GID1-FA3207", "Tele2_Sberbank_ru.bundle", "СберМобайл")


def virtual_network(line: dict, code: str) -> NetworkAlias | None:
    """Public SupportedSIMs rules from Apple. No inference from the active profile."""
    if line.get("conflict"):
        return None
    if code == "25002" and re.fullmatch(r"8970111[0-9]{11,15}", normalize_iccid(line.get("iccid"))):
        return _YOTA
    if code == "25020" and normalize_gid1(line.get("gid1")) == "FA3207":
        return _SBER
    return None


def network_key(line: dict) -> str:
    """Only rules that can change the operator choice belong in continuity checks."""
    code = home_plmn(line.get("mcc"), line.get("mnc"))
    alias = virtual_network(line, code)
    return alias.key if alias else code


def select_single_line_identity(candidates: list[tuple[str, str, str]],
                                mcc: object, mnc: object) -> tuple[tuple[str, str, str] | None,
                                                                  bool, str]:
    """Choose one identifier set for a single kTwo/eSIM row.

    Candidates are (source, IMSI, ICCID).  A set whose IMSI does not belong to
    the row's MCC/MNC must never become usable: if no set matches, or more than
    one identity remains, the line is conflicted and cannot be written.
    """
    if not candidates:
        return None, False, ""
    matching = [item for item in candidates if imsi_matches_plmn(item[1], mcc, mnc)]
    if not matching:
        return None, True, "plmn_mismatch"
    pairs = {(item[1], item[2]) for item in matching}
    if len(pairs) != 1:
        return None, True, "ambiguous"
    return matching[0], False, ""



def valid_serial(value: object) -> bool:
    return bool(isinstance(value, str) and re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9-]{0,95}", value)
                and value.casefold() not in {"none", "null", "unknown"})


def usb_serial(device: object) -> str:
    value = getattr(device, "serial", None)
    if not valid_serial(value):
        raise RuntimeError("Не удалось определить устройство по USB. Переподключите кабель и повторите чтение.")
    return value


_FIRMWARE_FIELDS = {
    "product": ("ProductType", r"i(?:Phone|Pad)[0-9]{1,3},[0-9]{1,3}"),
    "hardware": ("HardwareModel", r"[A-Za-z][0-9][A-Za-z0-9]{0,30}"),
    "version": ("ProductVersion", r"[0-9]{1,3}(?:\.[0-9]{1,4}){0,3}"),
    "build": ("BuildVersion", r"[0-9]{1,4}[A-Z][0-9]{1,8}[a-z]?"),
}


def device_identity(record: object, *, stable=False) -> tuple[str,...]:
    """Canonical validated USB identity. Stable owners can survive an OS update."""
    if not isinstance(record,dict) or not valid_serial(record.get("udid")):
        return ()
    result = [record["udid"]]
    for field, (_, pattern) in _FIRMWARE_FIELDS.items():
        if stable and field in ("version", "build"):
            continue
        value = record.get(field)
        if not isinstance(value, str) or not re.fullmatch(pattern, value):
            return ()
        result.append(value)
    return tuple(result)


def firmware_fields(values: object) -> dict[str, str]:
    result = {}
    for field, (key, pattern) in _FIRMWARE_FIELDS.items():
        value = values.get(key) if isinstance(values, dict) else None
        if not isinstance(value, str) or not re.fullmatch(pattern, value):
            raise RuntimeError(
                "Не удалось прочитать модель и версию системы по USB. "
                "Подключите один разблокированный iPhone или iPad и обновите данные."
            )
        result[field] = value
    return result


def profile_name(value: object) -> str:
    """Only transport the compact Apple bundle identifier to a view or log."""
    if (isinstance(value, str) and re.fullmatch(r"com\.apple\.[A-Za-z0-9_+-][A-Za-z0-9_.+-]{0,139}", value)
            and ".." not in value and not value.endswith(".") and not re.search(r"[0-9]{7,}", value)):
        return value
    return ""


def generic_profile(value: object) -> bool:
    """A real file such as com.apple.Unknown is not a carrier-specific target.

    Keep it readable in a catalog, USB response or historical receipt. Never
    assume a specific carrier from this name alone.
    """
    return isinstance(value, str) and value.removeprefix('com.apple.').casefold() in {
        'unknown', 'none', 'null', 'carrier'}


def profile_version(value: object) -> str:
    if (isinstance(value, str) and re.fullmatch(r"[0-9]{1,6}(?:\.[0-9]{1,6}){0,6}", value)
            and value.strip("0.")):
        return value
    return ""


class DeviceAbsent(RuntimeError):
    """No USB device found, distinct from a wrong or ambiguous device."""


class DifferentDevice(RuntimeError):
    """The selected device is no longer the sole device on the cable."""


class MultipleDevices(RuntimeError):
    """The caller cannot choose which device to open."""


CLOSE_TIMEOUT = 2.0


async def close_device(device) -> None:
    await close_transport(lambda: device.close())


async def close_transport(action) -> None:
    """Bound driver cleanup without replacing a transport result or caller cancellation."""
    async def close():
        with contextlib.suppress(Exception, asyncio.CancelledError):
            await action()

    pending = asyncio.create_task(close())
    try:
        # A self-cancelled driver task is independent of the operation owning it.
        await asyncio.wait((pending,), timeout=CLOSE_TIMEOUT)
    finally:
        if not pending.done():
            pending.cancel()


async def read_states() -> dict[str, object]:
    """Return device metadata and every cellular line reported over lockdown."""
    from pymobiledevice3.exceptions import GetProhibitedError, MissingValueError
    from pymobiledevice3.lockdown import create_using_usbmux
    from pymobiledevice3.usbmux import list_devices

    devices = await asyncio.wait_for(list_devices(), 12)
    usb = [device for device in devices if device.connection_type == "USB"]
    if not usb:
        raise DeviceAbsent(
            "Не найдено устройство USB. Подключите кабель, разблокируйте iPhone или iPad "
            "и подтвердите «Доверять этому компьютеру»"
        )
    if len(usb) > 1:
        raise MultipleDevices("Подключено несколько устройств по USB. Оставьте одно.")
    # During a post-restart observation do not even start pairing a different
    # device. The complete firmware and SIM identity are checked again later.
    from device_reconnect import expected_device
    expected = expected_device()
    serial = usb_serial(usb[0])
    if expected and serial != expected:
        raise DifferentDevice("Подключено другое устройство.")
    device = await asyncio.wait_for(
        create_using_usbmux(
            serial=serial,
            connection_type="USB",
            autopair=True,
            pair_timeout=25,
        ),
        35,
    )
    try:
        values = await asyncio.wait_for(device.get_value(), 10)
        common = firmware_fields(values)
        common["udid"] = serial  # Memory only. Never include in receipts or output.
        try:
            rows = await asyncio.wait_for(device.get_value(key="CarrierBundleInfoArray"), 10)
        except MissingValueError:
            rows = []
        if rows is None:
            rows = []
        if not isinstance(rows, list) or len(rows) > 2 or not all(isinstance(row, dict) for row in rows):
            raise RuntimeError(
                "Не удалось определить активные SIM. Проверьте линии на устройстве и повторите чтение."
            )

        async def identity_source(suffix: str) -> tuple[str, str, bool]:
            imsi, card, invalid = _subscriber_values(values, suffix)
            if invalid or (imsi and card):
                return imsi, card, invalid
            fetched = {IMSI_KEY: imsi, ICCID_KEY: card}
            for key in (IMSI_KEY, ICCID_KEY, ICCID_ALIAS):
                if fetched.get(key) or (key == ICCID_ALIAS and fetched.get(ICCID_KEY)):
                    continue
                try:
                    fetched[key] = await asyncio.wait_for(device.get_value(key=key + suffix), 5)
                except (MissingValueError, GetProhibitedError):
                    continue
            return _subscriber_values(fetched)

        sources: dict[str, tuple[str, str, bool]] = {}

        async def source(name: str) -> tuple[str, str, bool]:
            if name not in sources:
                sources[name] = await identity_source("" if name == "root" else "2")
            return sources[name]

        lines = []
        for index, row in enumerate(rows):
            slot = str(row.get("Slot", ""))
            # A single active line on Cellular iPads may have no Slot key.
            # Do not infer identity or map any multi-line response by position.
            if not slot and len(rows) == 1 and common["product"].startswith("iPad"):
                slot = "kOne"
            # Dual-SIM lockdown responses sometimes omit identifiers from the
            # CarrierBundleInfoArray row but still expose per-slot root keys:
            # unsuffixed ("root") and "2"-suffixed.  For old responses without
            # Slot, row order is the only mapping available.
            second = slot == "kTwo" or (not slot and index == 1)
            code = home_plmn(row.get("MCC"), row.get("MNC"))
            mcc, mnc = code[:3], code[3:]
            identifier = profile_name(row.get("CFBundleIdentifier"))
            version = profile_version(row.get("CFBundleVersion"))
            imsi, iccid, identity_conflict = _subscriber_values(row)
            identity_from = "row"
            conflict_reason = "ambiguous" if identity_conflict else ""
            if not identity_conflict and not (imsi and iccid):
                if len(rows) == 1 and second:
                    # One active line reported as kTwo (typical for eSIM-only
                    # US iPhones).  Lockdown can expose two identifier sets
                    # here: on some phones the root keys belong to this line
                    # (v5.4 behaviour, confirmed on iPhone 18 Pro Max US), on
                    # others the "2" keys do (v5.5 behaviour).  Pick the set
                    # whose IMSI belongs to this row's MCC/MNC.  If both sets
                    # match or neither does, the line is undecidable: D2 keeps
                    # it unusable rather than guessing, so no package can be
                    # prepared for the wrong SIM.
                    order = ["root", "second"]
                elif second:
                    order = ["second"]
                else:
                    order = ["root"]
                candidates = []
                for name in order:
                    cand_imsi, cand_iccid, ambiguous = await source(name)
                    if ambiguous:
                        if not cand_imsi or imsi_matches_plmn(cand_imsi, mcc, mnc):
                            identity_conflict = True
                            conflict_reason = "ambiguous"
                        continue
                    if ((imsi and cand_imsi and cand_imsi != imsi)
                            or (iccid and cand_iccid and cand_iccid != iccid)):
                        identity_conflict = True
                        continue
                    shared = (imsi and cand_imsi == imsi) or (iccid and cand_iccid == iccid)
                    if (imsi or iccid) and not shared:
                        continue
                    if cand_imsi and cand_iccid:
                        candidates.append((name, cand_imsi, cand_iccid))
                chosen, conflict, reason = select_single_line_identity(candidates, mcc, mnc)
                if chosen is not None and not conflict_reason:
                    identity_from = chosen[0]
                    imsi = imsi or chosen[1]
                    iccid = iccid or chosen[2]
                    identity_conflict = False
                elif conflict:
                    identity_conflict = True
                    conflict_reason = reason
            if not identity_conflict and imsi and iccid and not (code and identifier and version):
                identity_conflict = True
                conflict_reason = "metadata"
            if not identity_conflict and imsi and iccid and not imsi_matches_plmn(imsi, mcc, mnc):
                identity_conflict = True
                conflict_reason = "plmn_mismatch"
            gid1 = row.get("GID1")
            # A global GID can survive a SIM switch. Do not copy it when
            # the same global reply identifies another card, even on kOne.
            if not gid1 and not identity_conflict and len(rows) == 1 and (not second or identity_from == "root"):
                shared_imsi, shared_iccid, invalid = _subscriber_values(values)
                shared = (not invalid and (not shared_imsi or shared_imsi == imsi)
                          and (not shared_iccid or shared_iccid == iccid))
                try:
                    if shared:
                        gid1 = values.get("GID1") or await asyncio.wait_for(device.get_value(key="GID1"), 5)
                except (MissingValueError, GetProhibitedError):
                    gid1 = ""
            lines.append({
                **common,
                "slot": slot,
                # Slot order is not reliable evidence of eSIM on dual-eSIM devices.
                "sim_type": ("esim" if row.get("IsEmbedded") is True else
                             "physical" if row.get("IsEmbedded") is False else
                             str(row.get("SIMType") or "").lower() if str(row.get("SIMType") or "").lower() in
                             ("esim", "physical", "psim", "embedded") else ""),
                "bundle_identifier": identifier,
                "bundle_version": version,
                "mcc": mcc,
                "mnc": mnc,
                "imsi": imsi,
                "iccid": iccid,
                "gid1": normalize_gid1(gid1),
                "identity_source": identity_from,
                "conflict": identity_conflict,
                "conflict_reason": conflict_reason,
            })
        # A profile cannot represent two independently selectable cards. A
        # stale subscriber or a missing IMSI in one row must not hide a
        # duplicate ICCID. Ignore empty slots and never log the fingerprint.
        seen = Counter(line["iccid"] for line in lines if line["iccid"])
        for line in lines:
            if seen[line["iccid"]] > 1:
                line.update(imsi="", iccid="", gid1="", conflict=True, conflict_reason="duplicate")
        return {**common, "lines": lines}
    finally:
        await close_device(device)


async def read_state(slot: str | None) -> dict[str, object]:
    """Return one selected line; legacy callers may omit slot on one-line phones."""
    overview = await read_states()
    lines = overview["lines"]
    chosen = [row for row in lines if row.get("slot") == slot] if slot else lines
    if len(chosen) != 1:
        available = [str(row.get("slot", "")) for row in lines]
        raise RuntimeError(
            "select exactly one carrier line with --slot; available slots: "
            + ", ".join(available)
        )
    return chosen[0]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--slot", help="Slot value shown by the paired phone")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists():
        print(f"error: refusing to overwrite {args.output}", file=sys.stderr)
        return 2
    try:
        state = asyncio.run(read_state(args.slot))
        # Windows: no mode=0o700 (Python 3.13+ turns it into an owner-only ACL).
        if os.name == "nt":
            args.output.parent.mkdir(parents=True, exist_ok=True)
        else:
            args.output.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
        flags = os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_NOFOLLOW", 0)
        fd = os.open(args.output, flags, 0o600)
        with os.fdopen(fd, "w", encoding="utf-8") as handle:
            json.dump(state, handle, indent=2)
            handle.write("\n")
    except Exception as exc:
        message = scrub(exc)
        print(f"error: {type(exc).__name__}: {message}", file=sys.stderr)
        return 2
    print(
        "Read-only carrier state saved privately: "
        f"{state['product']} {state['version']} ({state['build']}), "
        f"{state['bundle_identifier']} {state['bundle_version']}; "
        f"IMSI={'yes' if state['imsi'] else 'no'}, "
        f"ICCID={'yes' if state['iccid'] else 'no'}, "
        f"GID1={'yes' if state['gid1'] else 'no'}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
