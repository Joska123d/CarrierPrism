"""Settings, USB discovery and cache summaries for the Windows adapter."""
import asyncio
import json
from pathlib import Path
import re


def read_usb_ids():
    from pymobiledevice3.usbmux import list_devices
    from tools.read_phone_carrier_state import usb_serial
    async def probe():
        devices=await asyncio.wait_for(list_devices(),5)
        return tuple(sorted(usb_serial(d) for d in devices if d.connection_type=='USB'))
    return asyncio.run(probe())

SETTINGS_LIMIT = 2 << 20
SETTINGS_SCHEMA = 2


def migrate_settings(data):
    """Keep earlier choices and unknown fields. Never downgrade a newer schema."""
    if not isinstance(data, dict):
        raise ValueError('settings')
    version = data.get('settings_schema', 0)
    if type(version) is not int or not 0 <= version <= SETTINGS_SCHEMA:
        raise ValueError('settings_schema')
    if version == SETTINGS_SCHEMA:
        return data, False
    migrated = dict(data, settings_schema=SETTINGS_SCHEMA)
    migrated.setdefault('theme', 'system')
    return migrated, True

def settings_bytes(path):
    from storage_safety import private_bytes, private_file
    if not private_file(path):
        raise OSError('Путь настроек перенаправлен.')
    if path.stat().st_size>SETTINGS_LIMIT:
        raise ValueError('Файл настроек слишком большой.')
    return private_bytes(path, SETTINGS_LIMIT)


def decode_settings(raw):
    from storage_safety import json_object
    try:
        # Legacy Windows text editors commonly write a UTF-8 byte order mark.
        return json_object(raw.removeprefix(b'\xef\xbb\xbf'))
    except RecursionError as exc:
        raise ValueError('Не удалось разобрать структуру настроек.') from exc


def read_settings(path):
    return decode_settings(settings_bytes(path))


def preserve_settings(path, original):
    """Keep the original bytes once for each pre-v2 migration, including any BOM."""
    from hashlib import sha256
    import os
    import tempfile
    from storage_safety import private_file
    if original is None:
        return
    version = decode_settings(original).get('settings_schema', 0)
    if type(version) is not int or not 0 <= version <= SETTINGS_SCHEMA:
        raise ValueError('settings_schema')
    if version == SETTINGS_SCHEMA:
        return
    saved = path.parent / 'Backups' / f'gui-settings-v{version}-{sha256(original).hexdigest()}.json'
    if not private_file(saved):
        raise OSError('Не удалось проверить путь резервной копии настроек.')
    try:
        existing = settings_bytes(saved)
    except FileNotFoundError:
        # Keep temporary and final names on the same volume. Never replace
        # an earlier backup, even if an external program races the save.
        saved.parent.mkdir(mode=0o700,parents=True,exist_ok=True)
        if not private_file(saved):
            raise OSError('Изменился путь резервной копии настроек.')
        fd,name = tempfile.mkstemp(prefix='.migrate-',dir=saved.parent)
        pending = Path(name)
        try:
            with os.fdopen(fd,'wb') as stream:
                stream.write(original)
                stream.flush()
                os.fsync(stream.fileno())
            if settings_bytes(pending)!=original or not private_file(saved):
                raise OSError('Не удалось проверить копию прежних настроек.')
            try:
                if os.name=='nt':
                    os.rename(pending,saved)  # On Windows rename refuses any existing destination.
                    pending=None
                else:
                    os.link(pending,saved)
            except FileExistsError:
                pass
        finally:
            if pending is not None:
                pending.unlink(missing_ok=True)
        existing = settings_bytes(saved)
    if existing!=original:
        raise OSError('Существующая резервная копия отличается. Исходные настройки сохранены.')


def write_settings(path,data,*,before_replace=None):
    from storage_safety import private_file
    from carrier_cdn.util import atomic_write_json
    if not private_file(path):
        raise OSError('Путь настроек перенаправлен.')
    # Same serializer and byte budget as the atomic writer and the reader.
    raw = json.dumps(data, ensure_ascii=False, allow_nan=False, separators=(",", ":")).encode('utf-8')
    if not isinstance(data, dict) or len(raw)>SETTINGS_LIMIT:
        raise ValueError('Файл настроек слишком большой или имеет неизвестный формат.')
    def inspect(staged):
        if settings_bytes(staged)!=raw:
            raise OSError('Подготовленные настройки изменились. Прежний файл сохранён.')
    atomic_write_json(path,data,before_replace=before_replace,inspect_staged=inspect,verify_moved=True)


def display_text(text):
    """Translate older logs for Windows. These labels never drive an action.

    Keep model names and the iPad voice-service warning intact.
    """
    return (text
        .replace("  Отменить можно на следующем шаге: не вводите INSTALL.", "")
        .replace("Отменить можно на следующем шаге: не вводите INSTALL.", "")
        .replace("Отменено; телефон не изменён.", "Операция отменена. Устройство не изменено.")
        .replace("текущий профиль SIM изменился после подтверждения UPDATE; телефон не изменён",
                 "Профиль SIM изменился после подтверждения обновления. Устройство не изменено.")
        .replace("; телефон не изменён", ". Устройство не изменено")
        .replace("SIM 1: передача пакета завершена, iPhone ответил «Complete».",
                 "SIM 1 · пакет передан. После перезагрузки проверим профиль.")
        .replace("SIM 2: передача пакета завершена, iPhone ответил «Complete».",
                 "SIM 2 · пакет передан. После перезагрузки проверим профиль.")
        .replace("Пакеты отправлены. Перезагружаю iPhone один раз...", "Пакеты переданы. Устройство перезагружается…")
        .replace("Перезагрузите iPhone вручную один раз", "Перезагрузите устройство вручную один раз")
        .replace("iPhone не принял команду перезагрузки.", "Устройство отклонило команду перезагрузки.")
        .replace("iPhone не появился для команды перезагрузки.", "Не удалось подключиться для перезагрузки.")
        .replace("iPhone не ответил", "Устройство не ответило")
        .replace("проверьте через «Профили → Обновить» (F5)", "нажмите F5 в разделе «Профили»")
        .replace("выберите «Профили → Обновить» (F5)", "нажмите F5 в разделе «Профили»"))


def confirmation_summary(transcript,view=None):
    """Hide only routine cache/preparation chatter; never hide warnings.

    The complete transcript is always available on the same confirmation page.
    Current profile labels come from the already validated UI snapshot.
    """
    lines=[]
    for raw in transcript.splitlines():
        line=raw.strip()
        if not line:
            if lines and lines[-1]:lines.append('')
            continue
        if re.fullmatch(r'Пакет .+: проверяю локальный кеш\.\.\.',line):continue
        if re.fullmatch(r'Пакет готов: .+ \(\d+ байт, [\d.,]+ с\)',line):continue
        m=re.fullmatch(r'(SIM [12]) → (.+)',line)
        if m and view:
            slot='kOne' if m[1]=='SIM 1' else 'kTwo'
            old=view.get('lines',{}).get(slot,{})
            if old.get('profile'):
                current=(old['profile']+' '+old.get('version','')).strip()
                line=f'{m[1]}: {current} → {m[2]}'
        lines.append(line)
    return '\n'.join(lines).strip()


def safe_cache_path(path):
    """Reject symlink ancestors, including redirects outside portable storage."""
    from storage_safety import local_tree
    return local_tree(path)


def cache_set_path(root, product, hardware, build, models):
    from carrier_cdn.tablets import supported_product
    from carrier_cdn.util import board_component
    root=Path(root).absolute()
    expected=dict(models).get(product)
    if (not expected or str(hardware).casefold()!=str(expected).casefold()
            or not supported_product(product)
            or not re.fullmatch(r'\d+[A-Z]\d+[a-z]?',str(build))):
        raise ValueError('Недопустимый комплект кеша')
    target=root/product/build/board_component(hardware)
    if not safe_cache_path(target) or not target.resolve().is_relative_to(root.resolve()):
        raise OSError('Небезопасный путь кеша; удаление запрещено')
    return target


def cache_inventory(cache_dir, index_dir, models):
    """Local inventory only. File presence is NOT signature validation."""
    from carrier_cdn.util import board_component
    from carrier_cdn.cache import inspect_record
    from carrier_cdn.index import load_index, entries
    from carrier_cdn.provider import DynamicProvider
    cache_dir, index_dir=Path(cache_dir),Path(index_dir)
    def safe_dir(path):
        from storage_safety import redirected
        return path.is_dir() and not redirected(path)
    def safe_file(path):
        from storage_safety import redirected
        return path.is_file() and not redirected(path)
    if not safe_cache_path(cache_dir) or not safe_cache_path(index_dir):
        raise OSError('Небезопасный путь кеша: символическая ссылка')
    rows=[]
    for product,hardware in sorted(models):
        model_dir=cache_dir/product;board=board_component(hardware)
        if not safe_dir(model_dir):continue
        for build_dir in sorted(model_dir.iterdir()):
            build=build_dir.name
            if not safe_dir(build_dir) or not re.fullmatch(r'\d+[A-Z]\d+[a-z]?',build):continue
            board_dir=build_dir/board
            if not safe_dir(board_dir):continue
            present={}; incomplete=0; size=0; outside=0; preserved=0
            for version_dir in board_dir.iterdir():
                if not safe_dir(version_dir) or not re.fullmatch(r'\d+(?:\.\d+)*',version_dir.name):continue
                for entry in version_dir.iterdir():
                    # Indicate a retained directory without enumerating its contents.
                    if re.fullmatch(r'\.previous-[0-9a-f]{32}',entry.name) and safe_dir(entry):
                        preserved+=1
                        continue
                    if not entry.name.endswith('.bundle.entry') or not safe_dir(entry):continue
                    bundle=entry.name.removesuffix('.entry')
                    identifier,amount=inspect_record(entry,product,build,board,version_dir.name)
                    size=None if size is None or amount is None else size+amount
                    if identifier:present[version_dir.name,bundle]=identifier
                    else:incomplete+=1
            if not present and not incomplete and not preserved:continue
            ios='—';total=None;matched=None;note='Индекс отсутствует'
            index=index_dir/f'{product}_{build}_{board}.json'
            if safe_file(index):
                try:
                    data=load_index(index);DynamicProvider._check_index(data,product,build,hardware)
                    expected={(str(r['version']),b):r['identifier'] for b,r in entries(data)}
                    ios=str(data['ios']);total=len(expected)
                    for key in present.keys() & expected.keys():
                        if present[key]!=expected[key]:
                            del present[key]
                            incomplete+=1
                    matched=len(present.keys() & expected.keys())
                    note='Все записи на диске' if matched==total else 'Не все записи на диске'
                    outside=len(present.keys()-expected.keys())
                    if outside:note+=' · вне каталога '+str(outside)
                except Exception:note='Ошибка локального индекса'
            if incomplete:note+=' · неполных '+str(incomplete)
            rows.append(dict(product=product,hardware=hardware,build=build,ios=ios,count=len(present),total=total,
                             matched=matched,note=note,incomplete=incomplete,outside=outside,bytes=size,preserved=preserved))
    return rows
