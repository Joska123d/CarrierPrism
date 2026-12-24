"""Exact iPhone and iPad Wi-Fi + Cellular identities. Keep variants separate.

Identifiers, memory variants, boards and shared IPSW prefixes were checked
against AppleDB device and iPadOS records. The signed packages still need a
matching Apple BuildManifest, board and build at download time.
"""
import re
from types import MappingProxyType

# Also defines the existing, deterministic order of reference iPhones.
PHONE_BOARDS = MappingProxyType(dict((
    ('iPhone18,1','V53AP'), ('iPhone17,2','D94AP'), ('iPhone16,1','D83AP'),
    ('iPhone17,1','D93AP'), ('iPhone14,2','D63AP'), ('iPhone19,3','V64AP'),
    ('iPhone18,2','V54AP'), ('iPhone15,2','D73AP'), ('iPhone16,2','D84AP'),
    ('iPhone13,1','D52gAP'), ('iPhone13,2','D53gAP'), ('iPhone13,3','D53pAP'),
    ('iPhone13,4','D54pAP'), ('iPhone14,3','D64AP'), ('iPhone14,4','D16AP'),
    ('iPhone14,5','D17AP'), ('iPhone14,6','D49AP'), ('iPhone14,7','D27AP'),
    ('iPhone14,8','D28AP'), ('iPhone15,3','D74AP'), ('iPhone15,4','D37AP'),
    ('iPhone15,5','D38AP'), ('iPhone17,3','D47AP'), ('iPhone17,4','D48AP'),
    ('iPhone17,5','V59AP'), ('iPhone18,3','V57AP'), ('iPhone18,4','D23AP'),
    ('iPhone18,5','V159AP'), ('iPhone19,2','V63AP'), ('iPhone19,4','V68AP'),
    ('iPhone19,7','V64sAP'),
)))


# ProductType -> board, display name, shared Apple restore filename prefixes.
# An archive naming its ProductTypes directly must list the selected product.
TABLETS = {
    "iPad19,2":  ("J511AP", "iPad mini (A20 Pro)"),
    "iPad17,4":  ("J821AP", "iPad Pro 13″ (M5)"),
    "iPad17,2":  ("J818AP", "iPad Pro 11″ (M5)"),
    "iPad16,11": ("J738AP", "iPad Air 13″ (M4)"),
    "iPad16,9":  ("J708AP", "iPad Air 11″ (M4)"),
    "iPad16,6":  ("J721AP", "iPad Pro 13″ (M4)", "iPad_Pro_M4"),
    "iPad16,4":  ("J718AP", "iPad Pro 11″ (M4)", "iPad_Pro_M4"),
    "iPad16,2":  ("J411AP", "iPad mini (A17 Pro)"),
    "iPad15,8":  ("J482AP", "iPad (A16)"),
    "iPad15,6":  ("J638AP", "iPad Air 13″ (M3)"),
    "iPad15,4":  ("J608AP", "iPad Air 11″ (M3)"),
    "iPad14,11": ("J538AP", "iPad Air 13″ (M2)", "iPad_Air_M2"),
    "iPad14,9":  ("J508AP", "iPad Air 11″ (M2)", "iPad_Air_M2"),
    "iPad14,6":  ("J621AP", "iPad Pro 12,9″ (M2)"),
    "iPad14,4":  ("J618AP", "iPad Pro 11″ (M2)"),
    "iPad14,2":  ("J311AP", "iPad mini 6", "iPad_Fall_2021"),
    "iPad13,19": ("J272AP", "iPad 10", "iPad_Fall_2022"),
    "iPad13,17": ("J408AP", "iPad Air 5", "iPad_Spring_2022"),
    "iPad13,11": ("J523xAP", "iPad Pro 12,9″ (M1) · 1–2 ТБ", "iPad_Pro_Spring_2021"),
    "iPad13,10": ("J523AP", "iPad Pro 12,9″ (M1) · до 512 ГБ", "iPad_Pro_Spring_2021"),
    "iPad13,7":  ("J518xAP", "iPad Pro 11″ (M1) · 1–2 ТБ", "iPad_Pro_Spring_2021"),
    "iPad13,6":  ("J518AP", "iPad Pro 11″ (M1) · до 512 ГБ", "iPad_Pro_Spring_2021"),
    "iPad13,2":  ("J308AP", "iPad Air 4", "iPad_Fall_2020"),
    "iPad12,2":  ("J182AP", "iPad 9", "iPad_10.2_2021"),
    "iPad11,7":  ("J172aAP", "iPad 8", "iPad_10.2_2020"),
    "iPad11,4":  ("J218AP", "iPad Air 3", "iPad_Spring_2019"),
    "iPad11,2":  ("J211AP", "iPad mini 5", "iPad_Spring_2019"),
    "iPad8,12":  ("J421AP", "iPad Pro 12,9″ (2020)", "iPad_Pro_A12X_A12Z"),
    "iPad8,10":  ("J418AP", "iPad Pro 11″ (2020)", "iPad_Pro_A12X_A12Z"),
    "iPad8,8":   ("J321xAP", "iPad Pro 12,9″ (2018) · 1 ТБ", "iPad_Pro_A12X", "iPad_Pro_A12X_A12Z"),
    "iPad8,7":   ("J321AP", "iPad Pro 12,9″ (2018) · до 512 ГБ", "iPad_Pro_A12X", "iPad_Pro_A12X_A12Z"),
    "iPad8,4":   ("J318xAP", "iPad Pro 11″ (2018) · 1 ТБ", "iPad_Pro_A12X", "iPad_Pro_A12X_A12Z"),
    "iPad8,3":   ("J318AP", "iPad Pro 11″ (2018) · до 512 ГБ", "iPad_Pro_A12X", "iPad_Pro_A12X_A12Z"),
    "iPad7,12":  ("J172AP", "iPad 7", "iPad_10.2"),
}


def catalog_models():
    # The portable catalog is user data. Never take a device identity from
    # it. Retain the previous model order in the menu via the display list.
    from device_art import MODELS
    products = dict.fromkeys((*MODELS, *PHONE_BOARDS))
    return [(p, PHONE_BOARDS[p]) for p in products if p in PHONE_BOARDS] + [
        (key, row[0]) for key, row in TABLETS.items()
    ]


def supported_product(value):
    return isinstance(value, str) and (
        value in TABLETS or bool(re.fullmatch(r"iPhone[0-9]{1,3},[0-9]{1,3}", value)))


def tablet_archive(prefix, device):
    if device not in TABLETS:
        return False
    if prefix in TABLETS[device][2:]:
        return True
    return (re.fullmatch(r"iPad[0-9]+,[0-9]+(?:,iPad[0-9]+,[0-9]+)*", prefix) is not None
            and device in re.findall(r"iPad[0-9]+,[0-9]+", prefix))
